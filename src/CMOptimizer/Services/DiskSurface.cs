using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace CMOptimizer.Services
{
    /// <summary>Um disco visto como blocos que se leem por posição. Nos testes entra um disco de mentira.</summary>
    internal interface IBlockDevice : IDisposable
    {
        long Size { get; }
        /// <summary>Lê até <paramref name="count"/> bytes a partir de <paramref name="position"/> e devolve
        /// quantos conseguiu (0 = fim). Setor ilegível vira <see cref="IOException"/>.</summary>
        int Read(long position, byte[] buffer, int count);
    }

    internal sealed class SurfaceOptions
    {
        /// <summary>Falso = modo rápido: começo, fim e faixas sorteadas. Verdadeiro = disco inteiro (horas em HD grande).</summary>
        public bool Full { get; set; }
        public int BlockBytes { get; set; } = 1 << 20;
        /// <summary>Bloco que demora mais que isso conta como lento. Padrão conservador para HD;
        /// calibrar por tipo de mídia é validação registrada na arquitetura.</summary>
        public int SlowBlockMs { get; set; } = 300;
        /// <summary>Faixas sorteadas do modo rápido, além do começo e do fim.</summary>
        public int QuickStripes { get; set; } = 48;
        public int BlocksPerStripe { get; set; } = 16;
        /// <summary>Sorteio fixo: a mesma varredura nas corridas de entrada e saída lê as mesmas faixas.</summary>
        public int Seed { get; set; } = 20261227;
        public int CurvePoints { get; set; } = 100;
    }

    /// <summary>Um bloco suspeito: lento demais ou ilegível.</summary>
    internal sealed class SurfaceSpot
    {
        public long Position { get; internal set; }
        public int Ms { get; internal set; }
        public bool Unreadable { get; internal set; }
    }

    internal sealed class SurfaceResult
    {
        public long DiskSize { get; internal set; }
        public long BytesRead { get; internal set; }
        public double Seconds { get; internal set; }
        public double AvgMBs { get; internal set; }
        /// <summary>O bloco legível mais devagar, em MB/s: denuncia região doente mesmo sem erro.</summary>
        public double WorstMBs { get; internal set; }
        public int SlowCount { get; internal set; }
        public int UnreadableCount { get; internal set; }
        public bool Canceled { get; internal set; }
        /// <summary>Até 200 blocos suspeitos, na ordem do disco.</summary>
        public List<SurfaceSpot> Suspects { get; } = new List<SurfaceSpot>();
        /// <summary>Velocidade ao longo do caminho lido, resumida em até CurvePoints pontos.</summary>
        public List<double> Curve { get; } = new List<double>();
    }

    /// <summary>
    /// Varredura de superfície por leitura, sem escrever um byte: mede o tempo de cada bloco para achar
    /// setor ilegível ou lento (o disco que relê com esforço demora, mesmo quando ainda não falha).
    /// É leitura crua do disco físico, fora do cache do Windows, para medir a mídia e não a memória.
    /// </summary>
    internal static class DiskSurface
    {
        private const int Sector = 4096;
        private const int MaxSuspects = 200;

        /// <summary>Abre \\.\PhysicalDriveN para leitura. Precisa de administrador.</summary>
        public static IBlockDevice OpenPhysical(int number) => PhysicalDrive.Open(number);

        public static Task<SurfaceResult> ScanAsync(IBlockDevice disk, SurfaceOptions options,
            Action<double>? progress = null, CancellationToken ct = default) =>
            Task.Run(() => Scan(disk, options, progress, ct), CancellationToken.None);

        internal static SurfaceResult Scan(IBlockDevice disk, SurfaceOptions options,
            Action<double>? progress = null, CancellationToken ct = default)
        {
            var result = new SurfaceResult { DiskSize = disk.Size };
            var positions = Plan(disk.Size, options);
            var buffer = new byte[options.BlockBytes];
            var speeds = new List<double>(positions.Count);
            var clock = Stopwatch.StartNew();
            var block = new Stopwatch();
            for (int i = 0; i < positions.Count; i++)
            {
                if (ct.IsCancellationRequested) { result.Canceled = true; break; }
                long pos = positions[i];
                // O último pedaço encolhe até caber, sempre em múltiplo de setor (leitura crua exige).
                int count = (int)Math.Min(options.BlockBytes, disk.Size - pos);
                count -= count % Sector;
                if (count <= 0) continue;
                block.Restart();
                bool bad = false;
                int got = 0;
                try { got = disk.Read(pos, buffer, count); }
                catch (IOException) { bad = true; }
                block.Stop();
                int ms = (int)block.ElapsedMilliseconds;
                if (bad || got <= 0)
                {
                    result.UnreadableCount++;
                    Suspect(result, new SurfaceSpot { Position = pos, Ms = ms, Unreadable = true });
                    continue;
                }
                result.BytesRead += got;
                double mbs = got / (double)(1 << 20) / Math.Max(0.001, block.Elapsed.TotalSeconds);
                speeds.Add(mbs);
                if (result.WorstMBs == 0 || mbs < result.WorstMBs) result.WorstMBs = mbs;
                if (ms > options.SlowBlockMs)
                {
                    result.SlowCount++;
                    Suspect(result, new SurfaceSpot { Position = pos, Ms = ms });
                }
                progress?.Invoke((i + 1) / (double)positions.Count);
            }
            clock.Stop();
            result.Seconds = clock.Elapsed.TotalSeconds;
            result.AvgMBs = result.BytesRead / (double)(1 << 20) / Math.Max(0.001, result.Seconds);
            Summarize(speeds, result.Curve, options.CurvePoints);
            return result;
        }

        private static void Suspect(SurfaceResult r, SurfaceSpot spot)
        {
            if (r.Suspects.Count < MaxSuspects) r.Suspects.Add(spot);
        }

        /// <summary>Quais posições ler: tudo, ou começo + fim + faixas sorteadas (sempre as mesmas, pelo Seed).</summary>
        internal static List<long> Plan(long size, SurfaceOptions o)
        {
            long blocks = Math.Max(1, size / o.BlockBytes);
            var list = new List<long>();
            if (o.Full || blocks <= (long)(o.QuickStripes + 2) * o.BlocksPerStripe)
            {
                for (long b = 0; b < blocks; b++) list.Add(b * o.BlockBytes);
                return list;
            }
            var chosen = new SortedSet<long>();
            void Stripe(long startBlock)
            {
                for (int i = 0; i < o.BlocksPerStripe; i++)
                {
                    long b = startBlock + i;
                    if (b >= 0 && b < blocks) chosen.Add(b);
                }
            }
            Stripe(0);
            Stripe(blocks - o.BlocksPerStripe);
            var rnd = new Random(o.Seed);
            for (int s = 0; s < o.QuickStripes; s++)
                Stripe((long)(rnd.NextDouble() * (blocks - o.BlocksPerStripe)));
            foreach (var b in chosen) list.Add(b * o.BlockBytes);
            return list;
        }

        /// <summary>Resume a lista de velocidades em até <paramref name="points"/> pontos, pela média de cada trecho.</summary>
        private static void Summarize(List<double> speeds, List<double> curve, int points)
        {
            if (speeds.Count == 0) return;
            int per = Math.Max(1, (int)Math.Ceiling(speeds.Count / (double)points));
            for (int i = 0; i < speeds.Count; i += per)
            {
                // Soma por índice: Skip(i) reandaria a lista desde o começo a cada trecho (quadrático no disco inteiro).
                double sum = 0;
                int end = Math.Min(i + per, speeds.Count);
                for (int j = i; j < end; j++) sum += speeds[j];
                curve.Add(Math.Round(sum / (end - i), 1));
            }
        }

        /// <summary>
        /// Disco físico de verdade, lido sem o cache do Windows (FILE_FLAG_NO_BUFFERING). Esse modo exige
        /// posição, tamanho e memória alinhados ao setor, por isso a leitura passa por um bloco de memória
        /// nativa alinhado e só depois copia para o buffer de quem chamou (custo desprezível perto do disco).
        /// </summary>
        private sealed class PhysicalDrive : IBlockDevice
        {
            private readonly SafeFileHandle _handle;
            private IntPtr _memory;
            private IntPtr _aligned;
            private int _memorySize;

            public long Size { get; }

            private PhysicalDrive(SafeFileHandle handle, long size)
            {
                _handle = handle;
                Size = size;
            }

            public static PhysicalDrive Open(int number)
            {
                string path = @"\\.\PhysicalDrive" + number;
                var h = CreateFile(path, GenericRead, ShareReadWrite, IntPtr.Zero, OpenExisting, NoBuffering, IntPtr.Zero);
                if (h.IsInvalid)
                {
                    var ex = new Win32Exception(Marshal.GetLastWin32Error());
                    h.Dispose();
                    throw new IOException($"Não deu para abrir o disco físico {number} ({ex.Message.TrimEnd('.')}). A varredura precisa de administrador.", ex);
                }
                if (!DeviceIoControl(h, IoctlDiskGetLengthInfo, IntPtr.Zero, 0, out long size, sizeof(long), out _, IntPtr.Zero) || size <= 0)
                {
                    var ex = new Win32Exception(Marshal.GetLastWin32Error());
                    h.Dispose();
                    throw new IOException($"O Windows não informou o tamanho do disco físico {number}.", ex);
                }
                return new PhysicalDrive(h, size);
            }

            public int Read(long position, byte[] buffer, int count)
            {
                if (count % Sector != 0 || position % Sector != 0)
                    throw new ArgumentException("Leitura crua pede posição e tamanho em múltiplos de setor.");
                EnsureMemory(count);
                if (!SetFilePointerEx(_handle, position, out _, 0))
                    throw new IOException("Não deu para posicionar a leitura.", new Win32Exception(Marshal.GetLastWin32Error()));
                if (!ReadFile(_handle, _aligned, (uint)count, out uint got, IntPtr.Zero))
                    throw new IOException("Falha de leitura no disco.", new Win32Exception(Marshal.GetLastWin32Error()));
                Marshal.Copy(_aligned, buffer, 0, (int)got);
                return (int)got;
            }

            private void EnsureMemory(int count)
            {
                if (_memorySize >= count) return;
                if (_memory != IntPtr.Zero) Marshal.FreeHGlobal(_memory);
                _memory = Marshal.AllocHGlobal(count + Sector);
                long raw = _memory.ToInt64();
                _aligned = new IntPtr((raw + Sector - 1) / Sector * Sector);
                _memorySize = count;
            }

            public void Dispose()
            {
                _handle.Dispose();
                if (_memory != IntPtr.Zero) { Marshal.FreeHGlobal(_memory); _memory = IntPtr.Zero; }
            }

            // P/Invoke privado de propósito: o Native.cs está sendo mexido por outra frente nesta onda.
            private const uint GenericRead = 0x80000000;
            private const uint ShareReadWrite = 0x3;
            private const uint OpenExisting = 3;
            private const uint NoBuffering = 0x20000000;
            private const uint IoctlDiskGetLengthInfo = 0x0007405C;

            [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
            private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security,
                uint creation, uint flags, IntPtr template);

            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            private static extern bool ReadFile(SafeFileHandle handle, IntPtr buffer, uint count, out uint read, IntPtr overlapped);

            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            private static extern bool SetFilePointerEx(SafeFileHandle handle, long distance, out long position, uint method);

            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, IntPtr inBuffer, int inSize,
                out long outValue, int outSize, out int returned, IntPtr overlapped);
        }
    }
}
