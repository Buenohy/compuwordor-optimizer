using System;
using System.Threading;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    [TestFixture]
    public class StressTests
    {
        [Test]
        public void Roda_o_tempo_pedido_em_todos_os_nucleos()
        {
            var r = CpuStress.Run(TimeSpan.FromMilliseconds(300)).GetAwaiter().GetResult();
            Assert.That(r.End, Is.EqualTo(StressEnd.Completed));
            Assert.That(r.Threads, Is.EqualTo(Environment.ProcessorCount));
            Assert.That(r.Loops, Is.GreaterThan(0), "as contas têm que ter rodado de verdade");
            Assert.That(r.Seconds, Is.GreaterThanOrEqualTo(0.25));
        }

        [Test]
        public void Cancelar_para_na_hora()
        {
            using var cts = new CancellationTokenSource(150);
            var r = CpuStress.Run(TimeSpan.FromSeconds(30), ct: cts.Token).GetAwaiter().GetResult();
            Assert.That(r.End, Is.EqualTo(StressEnd.Canceled));
            Assert.That(r.Seconds, Is.LessThan(5), "não pode esperar os 30 s");
        }

        [Test]
        public void Aborta_quando_a_temperatura_passa_do_limite()
        {
            float temp = 70;
            var r = CpuStress.Run(TimeSpan.FromSeconds(30), () => temp += 20, 95).GetAwaiter().GetResult();
            Assert.That(r.End, Is.EqualTo(StressEnd.TooHot));
            Assert.That(r.Reason, Does.Contain("°C"));
            Assert.That(r.MaxTemp, Is.GreaterThanOrEqualTo(95));
            Assert.That(r.Seconds, Is.LessThan(5));
        }

        [Test]
        public void Sensor_quebrado_nao_derruba_o_estresse()
        {
            var r = CpuStress.Run(TimeSpan.FromMilliseconds(200), () => throw new InvalidOperationException("sensor fora")).GetAwaiter().GetResult();
            Assert.That(r.End, Is.EqualTo(StressEnd.Completed));
            Assert.That(r.MaxTemp, Is.Null);
        }

        [Test]
        public void Progresso_chega_ao_fim()
        {
            double last = -1;
            var r = CpuStress.Run(TimeSpan.FromMilliseconds(200), progress: (f, _) => last = f).GetAwaiter().GetResult();
            Assert.That(r.End, Is.EqualTo(StressEnd.Completed));
            Assert.That(last, Is.EqualTo(1));
        }
    }
}
