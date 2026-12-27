using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    [TestFixture]
    public class DiskSurfaceTests
    {
        private const int Block = 1 << 20;

        /// <summary>Disco de mentira: blocos marcados falham ou demoram, o resto lê na hora.</summary>
        private sealed class FakeDisk : IBlockDevice
        {
            private readonly HashSet<long> _bad;
            private readonly HashSet<long> _slow;
            private readonly int _slowMs;

            public FakeDisk(long size, long[]? bad = null, long[]? slow = null, int slowMs = 25)
            {
                Size = size;
                _bad = new HashSet<long>(bad ?? Array.Empty<long>());
                _slow = new HashSet<long>(slow ?? Array.Empty<long>());
                _slowMs = slowMs;
            }

            public long Size { get; }

            public int Read(long position, byte[] buffer, int count)
            {
                long block = position / Block;
                if (_bad.Contains(block)) throw new IOException("setor ilegível de mentira");
                if (_slow.Contains(block)) Thread.Sleep(_slowMs);
                return count;
            }

            public void Dispose() { }
        }

        [Test]
        public void Varredura_completa_acha_ilegiveis_e_lentos()
        {
            using var disk = new FakeDisk(64L * Block, bad: new long[] { 10, 30 }, slow: new long[] { 5 });
            var o = new SurfaceOptions { Full = true, SlowBlockMs = 5 };
            var r = DiskSurface.Scan(disk, o);
            Assert.That(r.UnreadableCount, Is.EqualTo(2));
            Assert.That(r.SlowCount, Is.EqualTo(1));
            Assert.That(r.BytesRead, Is.EqualTo(62L * Block), "os ilegíveis não contam como lidos");
            Assert.That(r.Suspects.Single(s => !s.Unreadable).Position, Is.EqualTo(5L * Block));
            Assert.That(r.Suspects.Where(s => s.Unreadable).Select(s => s.Position), Is.EquivalentTo(new[] { 10L * Block, 30L * Block }));
            Assert.That(r.AvgMBs, Is.GreaterThan(0));
            Assert.That(r.WorstMBs, Is.GreaterThan(0));
            Assert.That(r.Curve, Is.Not.Empty);
            Assert.That(r.Canceled, Is.False);
        }

        [Test]
        public void Modo_rapido_le_comeco_fim_e_faixas_sorteadas_sempre_iguais()
        {
            var o = new SurfaceOptions { QuickStripes = 2, BlocksPerStripe = 4 };
            long size = 1024L * Block;
            var plan = DiskSurface.Plan(size, o);
            Assert.That(plan, Does.Contain(0L), "o começo entra sempre");
            Assert.That(plan, Does.Contain((1024L - 4) * Block), "o fim entra sempre");
            Assert.That(plan.Count, Is.LessThanOrEqualTo(16), "amostragem, não o disco inteiro");
            Assert.That(DiskSurface.Plan(size, o), Is.EqualTo(plan), "mesmo sorteio nas corridas de entrada e saída");

            using var disk = new FakeDisk(size);
            var r = DiskSurface.Scan(disk, o);
            Assert.That(r.BytesRead, Is.LessThan(size));
            Assert.That(r.BytesRead, Is.EqualTo((long)plan.Count * Block));
        }

        [Test]
        public void Disco_pequeno_vai_inteiro_mesmo_no_modo_rapido()
        {
            var plan = DiskSurface.Plan(8L * Block, new SurfaceOptions());
            Assert.That(plan, Is.EqualTo(Enumerable.Range(0, 8).Select(i => (long)i * Block)));
        }

        [Test]
        public void Cancelar_interrompe_e_marca()
        {
            using var disk = new FakeDisk(64L * Block, slow: Enumerable.Range(0, 64).Select(i => (long)i).ToArray(), slowMs: 10);
            using var cts = new CancellationTokenSource(40);
            var r = DiskSurface.Scan(disk, new SurfaceOptions { Full = true }, null, cts.Token);
            Assert.That(r.Canceled, Is.True);
            Assert.That(r.BytesRead, Is.LessThan(64L * Block));
        }
    }
}
