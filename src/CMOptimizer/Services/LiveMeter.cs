using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>Uma medida ao vivo e o último minuto dela, uma leitura por segundo.</summary>
    public sealed class LiveTrack
    {
        private readonly double?[] _ring = new double?[LiveMeter.Span];
        private int _next;

        /// <summary>A última leitura. Nulo quando este PC não informa a medida.</summary>
        public double? Now { get; private set; }

        internal void Add(double? value)
        {
            lock (_ring) { Now = value; _ring[_next] = value; _next = (_next + 1) % _ring.Length; }
        }

        /// <summary>Do mais antigo para o mais novo; nulo onde não houve leitura.</summary>
        public double?[] History { get { lock (_ring) return _ring.Skip(_next).Concat(_ring.Take(_next)).ToArray(); } }

        internal void Clear() { lock (_ring) { Array.Clear(_ring, 0, _ring.Length); Now = null; } }
    }

    /// <summary>
    /// Processador, memória, placa de vídeo, disco e ping de agora. Só mede enquanto alguma tela está olhando;
    /// parado, não gasta nada.
    /// </summary>
    public sealed class LiveMeter
    {
        public const int Span = 60;
        private static readonly IPAddress[] Targets = { IPAddress.Parse("1.1.1.1"), IPAddress.Parse("8.8.8.8") };

        private readonly object _gate = new();
        private readonly CpuMeter _cpu = new();
        private Timer? _timer;
        private PerfReader? _perf;
        private int _watchers, _apart, _pingers, _busy, _pinging, _beat, _target, _missed;

        /// <summary>De 0 a 1: parte do processador em uso.</summary>
        public LiveTrack Cpu { get; } = new();
        public LiveTrack Memory { get; } = new();
        /// <summary>O motor mais ocupado da placa de vídeo, como no Gerenciador de Tarefas. Existe do Windows 10 em diante.</summary>
        public LiveTrack Gpu { get; } = new();
        /// <summary>Parte do tempo em que o disco esteve trabalhando.</summary>
        public LiveTrack Disk { get; } = new();
        /// <summary>Milissegundos até a internet e de volta.</summary>
        public LiveTrack Ping { get; } = new();
        /// <summary>Quantos testes seguidos da internet ficaram sem resposta.</summary>
        public int Silent { get; private set; }
        public MemoryInfo LastMemory { get; private set; } = new();
        /// <summary>A janela está minimizada: quem olha por ela não está vendo nada, então a leitura descansa.</summary>
        public bool WindowAsleep { get; set; }
        private bool _slept;

        /// <summary>Saiu uma leitura nova. Vem de outra linha de execução.</summary>
        public event Action? Changed;

        /// <summary>Começa a medir para uma tela. Quem chama descarta o resultado quando para de olhar.</summary>
        /// <param name="apart">Não está na janela principal: continua valendo com ela minimizada.</param>
        public IDisposable Watch(bool ping = false, bool apart = false)
        {
            lock (_gate)
            {
                if (ping) _pingers++;
                if (apart) _apart++;
                if (_watchers++ == 0)
                {
                    if (Samples.Live != null) Samples.Live(this);
                    else
                    {
                        Clear();
                        _cpu.Read();
                        _timer = new Timer(_ => Beat(), null, 250, 1000);
                    }
                }
            }
            return new Stop(() =>
            {
                lock (_gate)
                {
                    if (ping) _pingers--;
                    if (apart) _apart--;
                    if (--_watchers > 0) return;
                    _timer?.Dispose();
                    _timer = null;
                    var perf = _perf;
                    _perf = null;
                    if (perf != null) Task.Run(perf.Dispose);
                }
            });
        }

        private sealed class Stop : IDisposable
        {
            private Action? _run;
            public Stop(Action run) { _run = run; }
            public void Dispose() => Interlocked.Exchange(ref _run, null)?.Invoke();
        }

        /// <summary>Leituras de antes de uma pausa não são do último minuto.</summary>
        private void Clear()
        {
            foreach (var t in new[] { Cpu, Memory, Gpu, Disk, Ping }) t.Clear();
            Silent = 0;
        }

        private void Beat()
        {
            if (WindowAsleep && _apart == 0) { _slept = true; return; }
            if (_slept) { _slept = false; Clear(); }
            if (Interlocked.Exchange(ref _busy, 1) == 1) return; // a leitura anterior ainda não voltou
            try
            {
                LastMemory = MemoryInfo.Read();
                Cpu.Add(_cpu.Read());
                Memory.Add(LastMemory.Total > 0 ? LastMemory.UsedFraction : null);
                PerfReader? perf;
                lock (_gate) perf = _timer == null ? null : _perf ??= new PerfReader();
                var (gpu, disk) = perf?.Read() ?? (null, null);
                Gpu.Add(gpu);
                Disk.Add(disk);
                if (_pingers > 0 && _beat++ % 2 == 0) _ = Task.Run(PingOnce);
                else Ping.Add(Ping.Now);
            }
            catch (Exception ex) { Log.Error("Leitura ao vivo", ex); }
            finally { Volatile.Write(ref _busy, 0); }
            Changed?.Invoke();
        }

        /// <summary>Um eco a cada dois segundos. Se um endereço não responde três vezes seguidas, tenta o outro.</summary>
        private void PingOnce()
        {
            if (Interlocked.Exchange(ref _pinging, 1) == 1) return;
            double? ms = null;
            try
            {
                using var ping = new Ping();
                var r = ping.Send(Targets[_target], 1500);
                if (r?.Status == IPStatus.Success) ms = r.RoundtripTime;
            }
            catch (Exception ex) when (ex is PingException or InvalidOperationException) { }
            finally { Volatile.Write(ref _pinging, 0); }
            if (ms != null) _missed = Silent = 0;
            else { Silent++; if (++_missed >= 3) { _missed = 0; _target = 1 - _target; } }
            Ping.Add(ms);
        }
    }

    /// <summary>
    /// Contadores de desempenho do Windows para a placa de vídeo e o disco. Usa os nomes em inglês, que valem em
    /// qualquer idioma. Se o PC não tiver um deles, a leitura volta nula.
    /// </summary>
    internal sealed class PerfReader : IDisposable
    {
        private const uint AsDouble = 0x200, NoCap = 0x8000, MoreData = 0x800007D2;
        private IntPtr _query, _gpu, _idle;
        private bool _ready;

        public PerfReader()
        {
            try
            {
                if (PdhOpenQuery(null, IntPtr.Zero, out _query) != 0) { _query = IntPtr.Zero; return; }
                if (PdhAddEnglishCounter(_query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out _gpu) != 0) _gpu = IntPtr.Zero;
                if (PdhAddEnglishCounter(_query, @"\PhysicalDisk(_Total)\% Idle Time", IntPtr.Zero, out _idle) != 0) _idle = IntPtr.Zero;
                if (_gpu == IntPtr.Zero && _idle == IntPtr.Zero) Dispose();
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { _query = IntPtr.Zero; }
        }

        public (double? Gpu, double? Disk) Read()
        {
            lock (this)
            {
                if (_query == IntPtr.Zero || PdhCollectQueryData(_query) != 0) return (null, null);
                if (!_ready) { _ready = true; return (null, null); } // a conta é entre duas leituras
                double? gpu = _gpu == IntPtr.Zero ? null : Busiest(Values(_gpu));
                var idle = _idle == IntPtr.Zero ? new List<(string, double)>() : Values(_idle);
                return (gpu, idle.Count == 0 ? null : (1 - idle[0].Item2 / 100).Clamp(0, 1));
            }
        }

        /// <summary>
        /// Cada linha é um programa usando um motor de uma placa: "pid_812_luid_0x0_0xD2C3_phys_0_eng_0_engtype_3D".
        /// Soma os programas de cada motor e fica com o motor mais ocupado.
        /// </summary>
        internal static double? Busiest(IEnumerable<(string Name, double Value)> rows)
        {
            var engines = rows.Select(r => (At: r.Name.IndexOf("luid_", StringComparison.OrdinalIgnoreCase), r)).Where(x => x.At >= 0)
                .GroupBy(x => x.r.Name.Substring(x.At)).Select(g => g.Sum(x => x.r.Value)).ToList();
            return engines.Count == 0 ? null : (engines.Max() / 100).Clamp(0, 1);
        }

        private static List<(string, double)> Values(IntPtr counter)
        {
            var list = new List<(string, double)>();
            uint size = 0, count = 0;
            if (PdhGetFormattedCounterArray(counter, AsDouble | NoCap, ref size, ref count, IntPtr.Zero) != MoreData || size == 0) return list;
            size += 4096; // programas podem abrir entre as duas chamadas
            var p = Marshal.AllocHGlobal((int)size);
            try
            {
                if (PdhGetFormattedCounterArray(counter, AsDouble | NoCap, ref size, ref count, p) != 0) return list;
                // Nome, situação e valor: 24 bytes por linha, em 32 e em 64 bits.
                for (int i = 0; i < count; i++)
                {
                    var row = p + i * 24;
                    if (Marshal.ReadInt32(row, 8) > 1) continue; // 0 e 1 são leituras válidas
                    var v = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(row, 16));
                    if (!double.IsNaN(v)) list.Add((Marshal.PtrToStringUni(Marshal.ReadIntPtr(row)) ?? "", v));
                }
            }
            finally { Marshal.FreeHGlobal(p); }
            return list;
        }

        public void Dispose()
        {
            lock (this)
            {
                if (_query != IntPtr.Zero) PdhCloseQuery(_query);
                _query = IntPtr.Zero;
            }
        }

        [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhOpenQueryW")] private static extern uint PdhOpenQuery(string? source, IntPtr user, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhAddEnglishCounterW")] private static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr user, out IntPtr counter);
        [DllImport("pdh.dll")] private static extern uint PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW")] private static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint size, ref uint count, IntPtr items);
        [DllImport("pdh.dll")] private static extern uint PdhCloseQuery(IntPtr query);
    }
}
