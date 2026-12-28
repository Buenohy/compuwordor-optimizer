using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;
using Microsoft.Win32.SafeHandles;

namespace CMOptimizer.Services
{
    public enum HeatKind { Cpu, Memory, Gpu, Nvme, Ssd, Hdd }

    /// <summary>A temperatura de uma peça, em graus Celsius.</summary>
    public sealed class HeatReading
    {
        public HeatKind Kind { get; internal set; }
        /// <summary>Distingue duas peças iguais, como dois SSDs do mesmo modelo.</summary>
        public string Key { get; internal set; } = "";
        public string Name { get; internal set; } = "";
        public double? Now { get; internal set; }
        /// <summary>A mais alta desde que o app começou a ler.</summary>
        public double? Peak { get; internal set; }
        /// <summary>A partir daqui está quente; a partir de <see cref="Limit"/>, quente demais.</summary>
        public double Warn { get; internal set; }
        public double Limit { get; internal set; }
        /// <summary>Por que não há leitura, ou um detalhe dela.</summary>
        public string Note { get; internal set; } = "";

        internal static HeatReading Of(HeatKind kind, string key, string name)
        {
            // Limites usuais de cada peça; quando a própria peça informa os dela, valem os dela.
            var (warn, limit) = kind switch { HeatKind.Cpu => (85, 97), HeatKind.Memory => (70, 85), HeatKind.Gpu => (84, 95), HeatKind.Nvme => (70, 80), HeatKind.Ssd => (60, 70), _ => (50, 60) };
            return new HeatReading { Kind = kind, Key = key, Name = name, Warn = warn, Limit = limit };
        }

        public Level Level => Now is not { } t ? Level.Unknown : t >= Limit ? Level.Critical : t >= Warn ? Level.Attention : Level.Ok;
        public string Title => Kind switch { HeatKind.Cpu => "Processador (CPU)", HeatKind.Memory => "Memória (RAM)", HeatKind.Gpu => "Placa de vídeo (GPU)", HeatKind.Nvme => "SSD NVMe", HeatKind.Ssd => "SSD", _ => "HD" };
        public string Short => Kind switch { HeatKind.Cpu => "CPU", HeatKind.Memory => "RAM", HeatKind.Gpu => "GPU", HeatKind.Nvme => "NVMe", HeatKind.Ssd => "SSD", _ => "HD" };
        public string State => Level switch { Level.Critical => "Quente demais", Level.Attention => "Quente", Level.Ok => "Normal", _ => "Sem leitura" };
        internal static string Text(double t) => Math.Round(t).ToString("0", Fmt.Culture) + " °C";
        /// <summary>Sensor quebrado ou ausente costuma devolver zero ou valores absurdos.</summary>
        internal static double? Sane(double? t) => t is > 5 and < 125 ? t : null;
    }

    /// <summary>
    /// Placas de vídeo pela mesma função que o Gerenciador de Tarefas usa. Não precisa de administrador nem de programa do
    /// fabricante. Existe do Windows 10 1803 em diante.
    /// </summary>
    internal static class GpuHeat
    {
        private const int Segments = 3, Registry = 8, AdapterType = 15, PerfData = 62, PerfCaps = 63, HardwareQueue = 70;

        public static List<HeatReading> Read()
        {
            var list = new List<HeatReading>();
            Each(a => { if (One(a) is { } r) list.Add(r); });
            return list;
        }

        /// <summary>
        /// A placa que desenha aceita cuidar da própria fila (agendamento por hardware)? Existe do Windows 10 2004 em diante;
        /// nulo quando o Windows não sabe dizer.
        /// </summary>
        public static (bool Supported, bool On)? Scheduling()
        {
            (bool, bool)? found = null;
            Each(a =>
            {
                int type = Query(a.Adapter, AdapterType, 4)?[0] ?? 1;
                if ((type & 1) == 0 || (type & 4) != 0 || Query(a.Adapter, HardwareQueue, 4) is not { } caps) return;
                bool can = (caps[0] & 1) != 0, on = (caps[0] & 2) != 0;
                if (found == null || can) found = (can, on);
            });
            return found;
        }

        private static void Each(Action<Native.D3DKMT_ADAPTERINFO> look)
        {
            var e = new Native.D3DKMT_ENUMADAPTERS2();
            try { if (Native.D3DKMTEnumAdapters2(ref e) != 0 || e.Count == 0) return; }
            catch (EntryPointNotFoundException) { return; } // Windows 7
            int size = Marshal.SizeOf(typeof(Native.D3DKMT_ADAPTERINFO));
            e.Count += 4;
            e.Adapters = Marshal.AllocHGlobal(size * (int)e.Count);
            try
            {
                if (Native.D3DKMTEnumAdapters2(ref e) != 0) return;
                for (int i = 0; i < e.Count; i++)
                {
                    var a = (Native.D3DKMT_ADAPTERINFO)Marshal.PtrToStructure(e.Adapters + i * size, typeof(Native.D3DKMT_ADAPTERINFO));
                    try { look(a); }
                    finally { var c = new Native.D3DKMT_CLOSEADAPTER { Adapter = a.Adapter }; Native.D3DKMTCloseAdapter(ref c); }
                }
            }
            finally { Marshal.FreeHGlobal(e.Adapters); }
        }

        private static HeatReading? One(Native.D3DKMT_ADAPTERINFO a)
        {
            // Bits: 0 desenha, 2 é só programa (sem placa), 4 é a placa forte de um notebook com duas, 6 é tela virtual.
            int type = Query(a.Adapter, AdapterType, 4)?[0] ?? 1;
            if ((type & 1) == 0 || (type & 4) != 0 || (type & 64) != 0) return null;
            var name = Query(a.Adapter, Registry, 2080) is { } reg ? Encoding.Unicode.GetString(reg, 0, 520).Split('\0')[0].Trim() : "";
            var r = HeatReading.Of(HeatKind.Gpu, "gpu" + a.Luid.High + "-" + a.Luid.Low, name.Or("Placa de vídeo"));
            var (now, warn, max) = Parse(Query(a.Adapter, PerfData, 64), Query(a.Adapter, PerfCaps, 40));
            r.Now = now;
            if (warn != null) r.Warn = warn.Value;
            if (max != null && max > r.Warn) r.Limit = max.Value;
            if (now == null)
            {
                // Vídeo integrado quase não tem memória própria e não tem sensor.
                var own = Query(a.Adapter, Segments, 24) is { } seg ? BitConverter.ToUInt64(seg, 0) : ulong.MaxValue;
                r.Note = (type & 16) != 0 ? "Em repouso para poupar bateria. A leitura aparece quando um jogo ou programa usar esta placa."
                    : own <= 1UL << 30 ? "Fica dentro do processador: vale a temperatura dele." : "O driver desta placa não informa a temperatura.";
            }
            return r;
        }

        /// <summary>Os valores vêm em décimos de grau.</summary>
        internal static (double? Now, double? Warn, double? Max) Parse(byte[]? perf, byte[]? caps)
        {
            double? T(byte[]? b, int at) => b == null ? null : HeatReading.Sane(BitConverter.ToUInt32(b, at) / 10d);
            var warn = T(caps, 32); var max = T(caps, 28);
            return (T(perf, 56), warn is > 60 ? warn : null, max is > 70 ? max : null);
        }

        private static byte[]? Query(uint adapter, int type, int size)
        {
            var p = Marshal.AllocHGlobal(size);
            try
            {
                var data = new byte[size];
                Marshal.Copy(data, 0, p, size);
                var q = new Native.D3DKMT_QUERYADAPTERINFO { Adapter = adapter, Type = type, Data = p, Size = (uint)size };
                if (Native.D3DKMTQueryAdapterInfo(ref q) != 0) return null;
                Marshal.Copy(p, data, 0, size);
                return data;
            }
            finally { Marshal.FreeHGlobal(p); }
        }
    }

    /// <summary>SSDs e HDs. O Windows informa os NVMe a qualquer programa; os SATA pedem administrador.</summary>
    internal static class DiskHeat
    {
        private const uint QueryProperty = 0x002D1400, SmartRead = 0x0007C088;
        private const int Device = 0, SeekPenalty = 7, DeviceProtocol = 50, DeviceTemperature = 52;

        /// <summary>A chave de leitura do disco físico N: quem procura a temperatura de um disco usa esta função, nunca o literal.</summary>
        public static string Key(int disk) => "disco" + disk;

        public static List<HeatReading> Read()
        {
            var list = new List<HeatReading>();
            int gap = 0;
            for (int n = 0; n < 32 && gap < 6; n++)
            {
                using var h = Open(n, 0); // sem pedir acesso: basta para perguntar
                if (h.IsInvalid) { gap++; continue; }
                gap = 0;
                if (Ask(h, Device, 1024) is not { } d || Describe(d) is not { } info) continue;
                bool usb = info.Bus is 7 or 12 or 13;
                if (info.Bus is 9 or 14 or 15 or 16) continue; // discos virtuais
                bool spins = Ask(h, SeekPenalty, 12) is { } s && s[8] != 0;
                var r = HeatReading.Of(info.Bus == 17 ? HeatKind.Nvme : spins ? HeatKind.Hdd : HeatKind.Ssd, Key(n), info.Name.Or("Disco " + n));
                if (Ask(h, DeviceTemperature, 1024) is { } t) Fill(r, t);
                if (r.Now == null && info.Bus is 17 or 8 && Health(h) is { } log)
                {
                    r.Now = NvmeTemperature(log);
                    if (r.Now != null && r.Kind != HeatKind.Nvme) { r.Kind = HeatKind.Nvme; (r.Warn, r.Limit) = (70, 80); } // NVMe atrás de um controlador RAID
                }
                if (r.Now == null && info.Bus is 11 or 3 or 8 && Elevation.IsAdmin) r.Now = Smart(n);
                if (r.Now == null)
                {
                    if (usb) continue; // pendrive e cartão: sem sensor, só ocupariam a lista
                    r.Note = Elevation.IsAdmin ? "Este disco não informa a temperatura." : "Este disco só responde com o app aberto como administrador.";
                }
                list.Add(r);
            }
            return list;
        }

        private static SafeFileHandle Open(int n, uint access) => Native.CreateFile(@"\\.\PhysicalDrive" + n, access, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);

        private static byte[]? Ask(SafeFileHandle h, int property, int size)
        {
            var input = new byte[12];
            BitConverter.GetBytes(property).CopyTo(input, 0);
            var output = new byte[size];
            return Native.DeviceIoControl(h, QueryProperty, input, input.Length, output, size, out var n, IntPtr.Zero) && n >= 9 ? output : null;
        }

        /// <summary>Página de saúde do NVMe (SMART), pela consulta de protocolo do Windows 10.</summary>
        private static byte[]? Health(SafeFileHandle h)
        {
            var b = new byte[8 + 40 + 512];
            void Put(int at, int v) => BitConverter.GetBytes(v).CopyTo(b, at);
            Put(0, DeviceProtocol); Put(8, 3); Put(12, 2); Put(16, 2); Put(24, 40); Put(28, 512);
            var output = new byte[b.Length];
            return Native.DeviceIoControl(h, QueryProperty, b, b.Length, output, output.Length, out var n, IntPtr.Zero) && n >= 51 ? output : null;
        }

        private static double? Smart(int n)
        {
            using var h = Open(n, 0xC0000000);
            if (h.IsInvalid) return null;
            var b = new byte[33];
            BitConverter.GetBytes(512).CopyTo(b, 0);
            new byte[] { 0xD0, 1, 1, 0x4F, 0xC2, 0xA0, 0xB0 }.CopyTo(b, 4);
            b[12] = (byte)n;
            var o = new byte[16 + 512];
            return Native.DeviceIoControl(h, SmartRead, b, b.Length, o, o.Length, out var got, IntPtr.Zero) && got >= 16 + 362 ? SmartTemperature(o) : null;
        }

        // ---------- leitura das respostas ----------

        internal static (string Name, int Bus)? Describe(byte[] d)
        {
            if (d.Length < 36) return null;
            string At(int field) { int o = BitConverter.ToInt32(d, field); if (o <= 0 || o >= d.Length) return ""; int e = Array.IndexOf(d, (byte)0, o); return Encoding.ASCII.GetString(d, o, (e < 0 ? d.Length : e) - o).Trim(); }
            string vendor = At(12), product = At(16);
            // Em SATA o "fabricante" vem como "ATA"; em NVMe, como "NVMe".
            return ((vendor.Length > 0 && !vendor.Same("ATA") && !vendor.Same("NVMe") && !product.Has(vendor) ? vendor + " " : "") + product, BitConverter.ToInt32(d, 28));
        }

        /// <summary>STORAGE_TEMPERATURE_DATA_DESCRIPTOR: limites do disco e um ou mais sensores.</summary>
        internal static void Fill(HeatReading r, byte[] t)
        {
            const short None = unchecked((short)0x8000);
            int count = BitConverter.ToUInt16(t, 12);
            double? best = null;
            for (int i = 0; i < count && 24 + i * 16 + 4 <= t.Length; i++)
            {
                short v = BitConverter.ToInt16(t, 24 + i * 16 + 2);
                if (v == None || HeatReading.Sane(v) is not { } ok) continue;
                if (BitConverter.ToUInt16(t, 24 + i * 16) == 0) { best = ok; break; } // o índice zero é o valor geral
                best = Math.Max(best ?? 0, ok);
            }
            r.Now = best;
            short critical = BitConverter.ToInt16(t, 8), warning = BitConverter.ToInt16(t, 10);
            if (warning is > 45 and < 110) { r.Warn = warning; r.Limit = Math.Max(warning + 5, critical is > 45 and < 120 ? critical : 0); }
        }

        /// <summary>Bytes 1 e 2 da página de saúde: temperatura geral, em kelvin.</summary>
        internal static double? NvmeTemperature(byte[] reply)
        {
            int at = 8 + BitConverter.ToInt32(reply, 24);
            if (at < 48 || at + 3 > reply.Length) return null;
            return HeatReading.Sane(BitConverter.ToUInt16(reply, at + 1) - 273);
        }

        /// <summary>Atributos 194 e 190 do SMART: o primeiro byte do valor bruto é a temperatura.</summary>
        internal static double? SmartTemperature(byte[] reply)
        {
            double? T(int id) { for (int i = 0; i < 30; i++) { int at = 16 + 2 + i * 12; if (at + 12 <= reply.Length && reply[at] == id) return HeatReading.Sane(reply[at + 5]); } return null; }
            return T(194) ?? T(190);
        }
    }

    /// <summary>Por que o processador e a memória não aparecem.</summary>
    public enum HeatGap { None, NeedsReader, NeedsAdmin, OldWindows, Silent }

    /// <summary>Lê as temperaturas enquanto alguma tela precisa delas.</summary>
    public sealed class HeatMonitor
    {
        private readonly IRegistryStore _reg;
        private readonly WindowsVersion _windows;
        private readonly Dictionary<string, double> _peaks = new();
        private readonly object _gate = new();
        private readonly SensorProcess _sensors = new();
        private int _users;
        private bool _running;
        private List<HeatReading> _disks = new();
        private DateTime _disksAt = DateTime.MinValue, _silentSince = DateTime.MaxValue;
        private string? _cpu, _memory;
        private bool _logged, _again;

        /// <summary>Durante a instalação do leitor: se o auxiliar abrisse antes de o driver carregar, não acharia nada e não procuraria de novo.</summary>
        internal volatile bool Hold;

        public HeatMonitor(IRegistryStore reg, WindowsVersion windows) { _reg = reg; _windows = windows; }

        public List<HeatReading> Items { get; private set; } = new();
        public HeatGap Gap { get; private set; }
        public event Action? Changed;

        /// <summary>Começa a ler a cada dois segundos. Cada <see cref="Start"/> pede um <see cref="Stop"/>.</summary>
        public void Start()
        {
            lock (_gate) { _users++; if (_running) return; _running = true; }
            Task.Run(async () =>
            {
                while (true)
                {
                    try { Read(); Changed?.Invoke(); }
                    catch (Exception ex) { Log.Error("Temperaturas", ex); }
                    await Task.Delay(2000);
                    lock (_gate) if (_users == 0) { _running = false; _sensors.Rest(); return; }
                }
            });
        }

        public void Stop() { lock (_gate) _users = Math.Max(0, _users - 1); }
        public void Close() => _sensors.Stop();

        /// <summary>Uma leitura só, para o exame de saúde. Dá um tempo para o processador responder, quando ele pode.</summary>
        public async Task<List<HeatReading>> Once()
        {
            await Task.Run(Read);
            for (int i = 0; i < 12 && Gap == HeatGap.None && Items.Any(r => r.Kind == HeatKind.Cpu && r.Now == null); i++) { await Task.Delay(700); await Task.Run(Read); }
            lock (_gate) if (_users == 0) _sensors.Rest();
            return Items;
        }

        private readonly object _reading = new();
        internal void Read()
        {
            lock (_reading)
            {
                if (Samples.Heat != null) { (Items, Gap) = Samples.Heat(); return; }
                bool reader = !Hold && SensorDriver.Installed(_reg);
                Gap = !SensorDriver.Fits(_windows) ? HeatGap.OldWindows : !reader ? HeatGap.NeedsReader : !Elevation.IsAdmin ? HeatGap.NeedsAdmin : HeatGap.None;

                var gpus = GpuHeat.Read();
                // Disco muda devagar, e perguntar toda hora não deixaria um HD descansar.
                if ((DateTime.Now - _disksAt).TotalSeconds > 10) { _disks = DiskHeat.Read(); _disksAt = DateTime.Now; }

                // O processo auxiliar cobre o que o Windows não informa: processador, memória e placas de vídeo em Windows antigos.
                bool gpu = _windows.Build < 17134;
                var want = string.Join(",", new[] { Gap == HeatGap.None ? "cpu,memoria" : null, gpu ? "gpu" : null }.Where(x => x != null));
                if (want.Length > 0) _sensors.Want(want); else _sensors.Stop();
                var extra = want.Length > 0 ? _sensors.Latest : new List<HeatReading>();

                var list = new List<HeatReading>();
                var cpu = extra.Where(r => r.Kind == HeatKind.Cpu).ToList();
                list.AddRange(cpu.Count > 0 ? cpu : new List<HeatReading> { HeatReading.Of(HeatKind.Cpu, "cpu", CpuName()) });
                var memory = extra.Where(r => r.Kind == HeatKind.Memory).ToList();
                var ram = HeatReading.Of(HeatKind.Memory, "memoria", MemoryName());
                ram.Now = memory.Max(r => r.Now); // o pente mais quente
                if (memory.Count > 1) ram.Note = "Pentes: " + string.Join(", ", memory.Select(r => HeatReading.Text(r.Now!.Value))) + ".";
                else if (memory.Count == 0 && cpu.Any(r => r.Now != null)) ram.Note = "Os pentes deste PC não têm sensor de temperatura.";
                list.Add(ram);
                list.AddRange(gpus.Count > 0 ? gpus : extra.Where(r => r.Kind == HeatKind.Gpu));
                list.AddRange(_disks.Select(d => new HeatReading { Kind = d.Kind, Key = d.Key, Name = d.Name, Now = d.Now, Warn = d.Warn, Limit = d.Limit, Note = d.Note }));

                if (Gap == HeatGap.None && list[0].Now == null)
                {
                    if (_silentSince == DateTime.MaxValue) { _silentSince = DateTime.Now; _again = true; }
                    var wait = (DateTime.Now - _silentSince).TotalSeconds;
                    // O auxiliar só procura os sensores quando abre; uma segunda chance cobre um driver que demorou a carregar.
                    if (wait > 12 && _again) { _again = false; _sensors.Stop(); }
                    if (wait > 30) Gap = HeatGap.Silent;
                }
                else _silentSince = DateTime.MaxValue;
                foreach (var r in list)
                    if (r.Now is { } t) { if (!_peaks.TryGetValue(r.Key, out var p) || t > p) _peaks[r.Key] = t; r.Peak = _peaks[r.Key]; }
                Items = list;
                if (!_logged) { _logged = true; Log.Info("Temperaturas: " + string.Join("; ", list.Select(r => $"{r.Short} {r.Name}: {(r.Now is { } t ? HeatReading.Text(t) : "sem leitura")}")) + $"; leitor: {Gap}"); }
            }
        }

        private string CpuName() => _cpu ??= System.Text.RegularExpressions.Regex.Replace(_reg.GetText(Hive.LocalMachine, @"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString") ?? "", @"\s+", " ").Trim().Or("Processador");

        private string MemoryName()
        {
            if (_memory != null) return _memory;
            var sticks = Wmi.Query(@"root\cimv2", "SELECT Capacity, SMBIOSMemoryType FROM Win32_PhysicalMemory");
            long total = sticks.Sum(s => s.Num("Capacity") ?? 0);
            if (total == 0) return _memory = Fmt.Bytes(MemoryInfo.Read().Total);
            var type = sticks[0].Num("SMBIOSMemoryType") switch { 24 => " DDR3", 26 => " DDR4", 27 => " LPDDR", 28 => " LPDDR2", 29 => " LPDDR3", 30 => " LPDDR4", 34 => " DDR5", 35 => " LPDDR5", _ => "" };
            return _memory = Fmt.Bytes(total) + type + (sticks.Count > 1 ? ", " + sticks.Count + " pentes" : "");
        }

        private static int Order(HeatKind k) => k switch { HeatKind.Cpu => 0, HeatKind.Gpu => 1, HeatKind.Memory => 3, _ => 2 };

        /// <summary>"CPU 52 °C, GPU 45 °C": as peças principais, para o Início.</summary>
        internal static string Line(IEnumerable<HeatReading> items, int max = 3) =>
            string.Join(", ", items.Where(r => r.Now != null).GroupBy(r => r.Short).Select(g => g.OrderByDescending(r => r.Now).First()).OrderBy(r => Order(r.Kind)).Take(max).Select(r => r.Short + " " + HeatReading.Text(r.Now!.Value)));
    }
}
