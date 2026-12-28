using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.RegularExpressions;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>Um assunto da ficha do computador, com as linhas dele.</summary>
    public sealed class InfoGroup
    {
        public string Title { get; }
        public string Icon { get; }
        public List<(string Name, string Value)> Lines { get; } = new();
        public InfoGroup(string title, string icon) { Title = title; Icon = icon; }
        internal void Add(string name, string? value) { if (!string.IsNullOrWhiteSpace(value)) Lines.Add((name, value!.Trim())); }
    }

    /// <summary>Uma melhoria que depende das peças ou da BIOS, e não de um ajuste do Windows.</summary>
    public sealed class HardwareTip
    {
        public string Icon { get; internal set; } = "info";
        public string Title { get; internal set; } = "";
        public string Text { get; internal set; } = "";
        /// <summary>Botão que leva a uma tela do Windows, quando existe.</summary>
        public string? Action { get; internal set; }
        public string? Uri { get; internal set; }
    }

    public sealed class ScreenInfo
    {
        public string Name { get; internal set; } = "";
        public int Width { get; internal set; }
        public int Height { get; internal set; }
        public int Hertz { get; internal set; }
        /// <summary>A maior taxa que o monitor aceita nesta mesma resolução.</summary>
        public int MaxHertz { get; internal set; }
        public bool Main { get; internal set; }
    }

    /// <summary>O que as outras partes do app precisam saber das peças, já em números.</summary>
    public sealed class PcInfo
    {
        public string CpuName { get; internal set; } = "";
        public int Cores { get; internal set; }
        public int Threads { get; internal set; }
        public long Ram { get; internal set; }
        /// <summary>Em MHz: a velocidade em uso e, pelo código do pente, a que ele aceita.</summary>
        public int RamSpeed { get; internal set; }
        public int RamRated { get; internal set; }
        public int RamModules { get; internal set; }
        public int RamSlots { get; internal set; }
        public string RamType { get; internal set; } = "";
        public string GpuName { get; internal set; } = "";
        public long GpuMemory { get; internal set; }
        public bool HasOwnGpu { get; internal set; }
        public string Board { get; internal set; } = "";
        public string BiosVersion { get; internal set; } = "";
        public bool IsLaptop { get; internal set; }
        public bool Uefi { get; internal set; }
        /// <summary>O Windows está num SSD. Nulo quando não deu para saber.</summary>
        public bool? OnSsd { get; internal set; }
        public string DiskName { get; internal set; } = "";
        public long DiskSize { get; internal set; }
        public string NetworkName { get; internal set; } = "";
        public (bool Supported, bool On)? HardwareQueue { get; internal set; }
        public List<ScreenInfo> Screens { get; internal set; } = new();
        public List<InfoGroup> Groups { get; } = new();

        private static PcInfo? _last;
        private static readonly object Gate = new();

        /// <summary>A leitura que já foi feita nesta abertura do app, ou nulo.</summary>
        public static PcInfo? Known => _last;

        /// <summary>Lê as peças. Leva alguns segundos na primeira vez; depois devolve a mesma leitura, a não ser que peçam outra.</summary>
        public static PcInfo Read(AppServices s, bool again = false, Action<string>? step = null)
        {
            lock (Gate)
            {
                if (_last != null && !again) return _last;
                return _last = Samples.Pc?.Invoke() ?? Build(s, step ?? (_ => { }));
            }
        }

        private static PcInfo Build(AppServices s, Action<string> step)
        {
            var r = new PcInfo();
            var reg = s.Registry;
            void Try(string what, Action run)
            {
                step(what);
                try { run(); } catch (Exception ex) { Log.Warn("Ficha do PC, " + what + ": " + ex.Message); }
            }
            Try("Sistema", () => WindowsAndCase(r, s));
            Try("Processador", () => Cpu(r));
            Try("Memória", () => Memory(r));
            Try("Placa de vídeo", () => Gpu(r, reg));
            Try("Disco", () => Disk(r));
            Try("Placa-mãe e BIOS", () => BoardAndBios(r));
            Try("Monitores", () => ScreensOf(r));
            Try("Rede", () => Network(r, reg));
            Try("Energia", () => Power(r));
            r.Groups.RemoveAll(g => g.Lines.Count == 0);
            return r;
        }

        private static Dictionary<string, object?>? One(string query, string scope = @"root\cimv2") => Wmi.Query(scope, query).FirstOrDefault();

        private static InfoGroup Group(PcInfo r, string title, string icon) { var g = new InfoGroup(title, icon); r.Groups.Add(g); return g; }

        private static void WindowsAndCase(PcInfo r, AppServices s)
        {
            var g = Group(r, "Windows", "windows-logo");
            var cs = One("SELECT Manufacturer, Model, PCSystemType, PartOfDomain, Domain FROM Win32_ComputerSystem");
            var os = One("SELECT InstallDate, LastBootUpTime, OSArchitecture FROM Win32_OperatingSystem");
            var types = Wmi.Query(@"root\cimv2", "SELECT ChassisTypes FROM Win32_SystemEnclosure").Select(x => x.TryGetValue("ChassisTypes", out var v) ? v as ushort[] : null).FirstOrDefault(v => v?.Length > 0);
            r.IsLaptop = LooksLaptop(types, (int)(cs?.Num("PCSystemType") ?? 0), System.Windows.Forms.SystemInformation.PowerStatus.BatteryChargeStatus);
            g.Add("Nome do PC", Environment.MachineName);
            var model = Useful(cs?.Text("Manufacturer")) + " " + Useful(cs?.Text("Model"));
            g.Add("Tipo", (r.IsLaptop ? "Notebook" : "Computador de mesa") + (model.Trim().Length > 0 ? ", " + model.Trim() : ""));
            g.Add("Sistema", $"{s.Windows.Name} (compilação {s.Windows.FullBuild}), {(Environment.Is64BitOperatingSystem ? "64" : "32")} bits");
            if (Date(os?.Text("InstallDate")) is { } installed) g.Add("Instalado em", installed.ToString("d", Fmt.Culture));
            g.Add("Ligado há", Fmt.Duration(TimeSpan.FromMilliseconds(Uptime())));
            if (cs?.Bool("PartOfDomain") == true) g.Add("Domínio", cs.Text("Domain"));
        }

        internal static long Uptime() => Samples.Uptime?.Invoke() ?? (long)Native.GetTickCount64();

        private static DateTime? Date(string? wmi)
        {
            if (string.IsNullOrEmpty(wmi)) return null;
            try { return ManagementDateTimeConverter.ToDateTime(wmi!); } catch (ArgumentException) { return null; }
        }

        /// <summary>Fabricantes de placa-mãe avulsa deixam textos de enchimento onde iria o modelo.</summary>
        internal static string Useful(string? s)
        {
            var t = (s ?? "").Trim();
            return Regex.IsMatch(t, @"^(|to be filled.*|system (manufacturer|product name|version|serial number)|(base board )?serial number|default string|not (applicable|specified|available)|unknown|undefined|none|n/?a|oem|.*o\.e\.m.*|0+|0?123456789?|x\.x)$", RegexOptions.IgnoreCase) ? "" : t;
        }

        internal static bool LooksLaptop(ushort[]? chassis, int systemType, System.Windows.Forms.BatteryChargeStatus battery)
        {
            // Formatos com bateria: portátil, laptop, notebook, de mão, base, subnotebook, conversível, destacável e tablet.
            if (chassis?.Any(c => c is 8 or 9 or 10 or 11 or 12 or 14 or 30 or 31 or 32) == true) return true;
            if (chassis?.Any(c => c is 3 or 4 or 5 or 6 or 7 or 13 or 15 or 16 or 35 or 36) == true) return false;
            return systemType == 2 || (battery & System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) == 0 && battery != System.Windows.Forms.BatteryChargeStatus.Unknown;
        }

        private static void Cpu(PcInfo r)
        {
            var g = Group(r, "Processador", "cpu");
            var all = Wmi.Query(@"root\cimv2", "SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed, L3CacheSize, SocketDesignation, VirtualizationFirmwareEnabled FROM Win32_Processor");
            var c = all.FirstOrDefault();
            r.CpuName = CleanCpu(c?.Text("Name") ?? "");
            r.Cores = (int)all.Sum(x => x.Num("NumberOfCores") ?? 0);
            r.Threads = (int)all.Sum(x => x.Num("NumberOfLogicalProcessors") ?? 0);
            if (r.Threads == 0) r.Threads = Environment.ProcessorCount;
            g.Add("Modelo", r.CpuName + (all.Count > 1 ? $" ({all.Count} processadores)" : ""));
            if (r.Cores > 0) g.Add("Núcleos", $"{r.Cores} núcleos, {r.Threads} linhas de execução");
            if (c?.Num("MaxClockSpeed") is > 0 and var mhz) g.Add("Velocidade base", (mhz / 1000d).ToString("0.0", Fmt.Culture) + " GHz");
            if (c?.Num("L3CacheSize") is > 0 and var l3) g.Add("Cache L3", l3 / 1024 + " MB");
            g.Add("Soquete", Useful(c?.Text("SocketDesignation")));
        }

        /// <summary>"Intel(R) Ethernet Controller I226-V" sem as marcas registradas.</summary>
        private static string Plain(string name) => Regex.Replace(name, @"\((R|TM|C)\)", "", RegexOptions.IgnoreCase).Trim();

        internal static string CleanCpu(string name) =>
            Regex.Replace(Regex.Replace(Plain(name), @"\s*(\d+-Core Processor|CPU\s*@.*|Processor|with Radeon.*)\s*$", ""), @"\s+", " ").Trim();

        private static void Memory(PcInfo r)
        {
            var g = Group(r, "Memória", "memory");
            var rows = Wmi.Query(@"root\cimv2", "SELECT Capacity, Speed, ConfiguredClockSpeed, Manufacturer, PartNumber, SMBIOSMemoryType, DeviceLocator FROM Win32_PhysicalMemory");
            if (rows.Count == 0) rows = Wmi.Query(@"root\cimv2", "SELECT Capacity, Speed, Manufacturer, PartNumber, DeviceLocator FROM Win32_PhysicalMemory"); // Windows 7
            r.Ram = rows.Sum(x => x.Num("Capacity") ?? 0);
            if (r.Ram == 0) r.Ram = MemoryInfo.Read().Total;
            r.RamModules = rows.Count;
            r.RamSlots = (int)Wmi.Query(@"root\cimv2", "SELECT MemoryDevices FROM Win32_PhysicalMemoryArray").Sum(x => x.Num("MemoryDevices") ?? 0);
            r.RamType = DdrWord(rows.Select(x => x.Num("SMBIOSMemoryType")).FirstOrDefault(x => x != null));
            var speeds = rows.Select(x => (int)(x.Num("ConfiguredClockSpeed") ?? x.Num("Speed") ?? 0)).Where(x => x > 0).ToList();
            r.RamSpeed = speeds.Count > 0 ? speeds.Min() : 0;
            var rated = rows.Select(x => Rated(x.Text("PartNumber"))).ToList();
            r.RamRated = rated.Count > 0 && rated.All(x => x > 0) ? rated.Min() : 0; // vale o pente mais lento
            g.Add("Total", Fmt.Whole(r.Ram) + (r.RamType.Length > 0 ? " " + r.RamType : ""));
            if (r.RamSpeed > 0) g.Add("Velocidade", Fmt.Number(r.RamSpeed) + " MHz");
            if (r.RamModules > 0) g.Add("Pentes", (r.RamModules == 1 ? "1 pente" : r.RamModules + " pentes") + (r.RamSlots >= r.RamModules ? $", {r.RamSlots} encaixes na placa" : ""));
            foreach (var x in rows.Take(8))
                g.Add(Useful(x.Text("DeviceLocator")).Or("Pente"), Fmt.Whole(x.Num("Capacity") ?? 0) + " " + (Useful(x.Text("Manufacturer")) + " " + Useful(x.Text("PartNumber"))).Trim());
        }

        /// <summary>A geração da memória pelo código SMBIOS do pente; fora do mapa fica vazio.</summary>
        internal static string DdrWord(long? smbiosType) =>
            smbiosType switch { 24 => "DDR3", 26 => "DDR4", 27 or 28 or 29 or 30 => "LPDDR4", 34 => "DDR5", 35 => "LPDDR5", _ => "" };

        /// <summary>
        /// A velocidade que o fabricante vende costuma estar no código do pente: CMK64GX5M2B6000C30, F5-6000J3040G32G, KF432C16BB.
        /// Zero quando o código não diz.
        /// </summary>
        internal static int Rated(string part)
        {
            var p = part.Trim().ToUpperInvariant();
            // Kingston Fury: KF + geração + velocidade em centenas (KF432C16 é 3200, KF560C40 é 6000).
            if (Regex.Match(p, @"^KF[345](\d{2})[A-Z]") is { Success: true } k) { int v = int.Parse(k.Groups[1].Value) * 100; return v == 3700 ? 3733 : v == 2600 ? 2666 : v; }
            foreach (Match m in Regex.Matches(p, @"\d{4}"))
                if (int.Parse(m.Value) is var v && Speeds.Contains(v)) return v;
            return 0;
        }

        private static readonly HashSet<int> Speeds = new() { 2133, 2400, 2666, 2800, 2933, 3000, 3200, 3333, 3466, 3600, 3733, 3800, 4000, 4133, 4266, 4400, 4600, 4800, 5200, 5600, 6000, 6200, 6400, 6600, 6800, 7000, 7200, 7600, 7800, 8000, 8200, 8400 };

        private const string VideoClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

        /// <summary>
        /// As placas de vídeo de verdade (sem adaptadores básicos nem virtuais), com a VRAM corrigida
        /// pelo Registro, da dedicada para a integrada. A ficha da bancada usa a mesma lista: o que é
        /// "placa de verdade" é decidido num lugar só.
        /// </summary>
        internal static List<(Dictionary<string, object?> Row, string Name, long Bytes)> VideoCards(IRegistryStore reg) =>
            Wmi.Query(@"root\cimv2", "SELECT Name, AdapterRAM, DriverVersion, DriverDate, PNPDeviceID, CurrentRefreshRate FROM Win32_VideoController")
                .Where(x => !x.Text("PNPDeviceID").StartsWith("ROOT", StringComparison.OrdinalIgnoreCase) && !x.Text("Name").Has("Basic Display") && !x.Text("Name").Has("Básico de Vídeo"))
                .Select(x => (Row: x, Name: x.Text("Name").Trim(), Bytes: Math.Max(VideoMemory(reg, x.Text("Name")), x.Num("AdapterRAM") ?? 0)))
                .OrderByDescending(x => IsOwn(x.Name, x.Bytes)).ThenByDescending(x => x.Bytes).ToList();

        private static void Gpu(PcInfo r, IRegistryStore reg)
        {
            var g = Group(r, "Placa de vídeo", "graphics-card");
            var cards = VideoCards(reg);
            foreach (var (row, name, bytes) in cards)
            {
                bool own = IsOwn(name, bytes);
                if (r.GpuName.Length == 0) (r.GpuName, r.GpuMemory, r.HasOwnGpu) = (name, bytes, own);
                g.Add(cards.Count > 1 ? (own ? "Dedicada" : "Integrada") : "Modelo", name);
                if (own && bytes > 0) g.Add("Memória de vídeo", Fmt.Whole(bytes));
                g.Add("Driver", row.Text("DriverVersion") + (Date(row.Text("DriverDate")) is { } d ? ", de " + d.ToString("d", Fmt.Culture) : ""));
            }
            r.HardwareQueue = GpuHeat.Scheduling();
            if (r.HardwareQueue is { } q) g.Add("Agendamento por hardware", !q.Supported ? "Esta placa não tem" : q.On ? "Ligado" : "Desligado");
        }

        /// <summary>Placa própria ou vídeo dentro do processador.</summary>
        internal static bool IsOwn(string name, long bytes)
        {
            if (name.Has("GeForce") || name.Has("Quadro") || name.Has("NVIDIA") || name.Has("Arc A") || name.Has("Arc B") || name.Has("Arc Pro")) return true;
            if (Regex.IsMatch(name, @"Radeon.*\b(RX|R[579]|HD|Pro|VII)\b.*\d", RegexOptions.IgnoreCase) && !Regex.IsMatch(name, @"\b\d{3}M\b")) return bytes == 0 || bytes > 1L << 30;
            return false;
        }

        /// <summary>O WMI conta no máximo 4 GB; o tamanho de verdade está no Registro.</summary>
        internal static long VideoMemory(IRegistryStore reg, string name)
        {
            foreach (var sub in reg.SubKeys(Hive.LocalMachine, VideoClass))
            {
                if (sub.Length != 4) continue;
                var key = VideoClass + "\\" + sub;
                if (!string.Equals(reg.GetText(Hive.LocalMachine, key, "DriverDesc"), name, StringComparison.OrdinalIgnoreCase)) continue;
                switch (reg.Get(Hive.LocalMachine, key, "HardwareInformation.qwMemorySize")?.Data)
                {
                    case long v: return v;
                    case byte[] b when b.Length >= 8: return BitConverter.ToInt64(b, 0);
                }
            }
            return 0;
        }

        private static void Disk(PcInfo r)
        {
            var g = Group(r, "Armazenamento", "hard-drives");
            var disks = DiskInfo.Physical();
            foreach (var d in disks) g.Add(d.Name, $"{d.Media}, {Fmt.Bytes(d.Size)}" + (d.Health is > 0 ? ". Precisa de atenção" : ""));
            foreach (var v in DiskInfo.Volumes()) g.Add(v.Title, $"{Fmt.Bytes(v.Free)} livres de {Fmt.Bytes(v.Total)}");
            // Um disco só, ou todos do mesmo tipo: o Windows só pode estar nele.
            var main = disks.OrderByDescending(d => d.Media.Has("NVMe")).ThenByDescending(d => d.Media.Has("SSD")).FirstOrDefault();
            if (main == null) return;
            (r.DiskName, r.DiskSize) = (main.Name + ", " + main.Media, main.Size);
            r.OnSsd = disks.All(d => d.Media.Has("SSD")) ? true : disks.All(d => d.Media == "HD") ? false : SystemOnSsd();
        }

        /// <summary>Pergunta em que disco físico está a unidade do Windows. Nulo quando ele não responde.</summary>
        private static bool? SystemOnSsd()
        {
            var letter = Environment.GetFolderPath(Environment.SpecialFolder.Windows).Substring(0, 1);
            var part = Wmi.Query(@"root\Microsoft\Windows\Storage", $"SELECT DiskNumber FROM MSFT_Partition WHERE DriveLetter = '{letter}'").FirstOrDefault()?.Num("DiskNumber");
            if (part == null) return null;
            return One($"SELECT MediaType FROM MSFT_PhysicalDisk WHERE DeviceId = '{part}'", @"root\Microsoft\Windows\Storage")?.Num("MediaType") switch { 4 => true, 3 => false, _ => null };
        }

        private static void BoardAndBios(PcInfo r)
        {
            var g = Group(r, "Placa-mãe e BIOS", "circuitry");
            var b = One("SELECT Manufacturer, Product, Version FROM Win32_BaseBoard");
            var bios = One("SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate, SerialNumber FROM Win32_BIOS");
            r.Board = (Short(Useful(b?.Text("Manufacturer"))) + " " + Useful(b?.Text("Product"))).Trim();
            r.BiosVersion = bios?.Text("SMBIOSBIOSVersion") ?? "";
            g.Add("Placa-mãe", r.Board);
            g.Add("BIOS", r.BiosVersion + (Date(bios?.Text("ReleaseDate")) is { } d ? ", de " + d.ToString("d", Fmt.Culture) : ""));
            try { if (Native.GetFirmwareType(out var type)) { r.Uefi = type == 2; g.Add("Modo de inicialização", type == 2 ? "UEFI" : "BIOS antiga (Legacy)"); } }
            catch (EntryPointNotFoundException) { } // Windows 7
            g.Add("Número de série", Useful(bios?.Text("SerialNumber")));
        }

        internal static string Short(string maker) => Regex.Replace(maker, @",?\s*(Co\.?,?\s*Ltd\.?|Ltd\.?|Inc\.?|Corp(oration)?\.?|Technology|International|COMPUTER INC\.?|Computer)\b\.?", "", RegexOptions.IgnoreCase).Trim(' ', ',', '.');

        private static void ScreensOf(PcInfo r)
        {
            r.Screens = ReadScreens();
            var g = Group(r, r.Screens.Count > 1 ? "Monitores" : "Monitor", "monitor");
            foreach (var x in r.Screens) g.Add(x.Name, $"{x.Width} x {x.Height} a {x.Hertz} Hz" + (x.MaxHertz > x.Hertz + 1 ? $" (aceita {x.MaxHertz} Hz)" : ""));
        }

        internal static List<ScreenInfo> ReadScreens()
        {
            var list = new List<ScreenInfo>();
            for (uint i = 0; i < 16; i++)
            {
                var card = new Native.DISPLAY_DEVICE(); card.cb = System.Runtime.InteropServices.Marshal.SizeOf(card);
                if (!Native.EnumDisplayDevices(null, i, ref card, 0)) break;
                if ((card.StateFlags & 1) == 0) continue; // desligado
                var now = new Native.DEVMODE(); now.dmSize = (ushort)System.Runtime.InteropServices.Marshal.SizeOf(now);
                if (!Native.EnumDisplaySettings(card.DeviceName, -1, ref now)) continue;
                int max = (int)now.dmDisplayFrequency;
                var mode = new Native.DEVMODE(); mode.dmSize = now.dmSize;
                for (int n = 0; n < 4000 && Native.EnumDisplaySettings(card.DeviceName, n, ref mode); n++)
                    if (mode.dmPelsWidth == now.dmPelsWidth && mode.dmPelsHeight == now.dmPelsHeight && mode.dmBitsPerPel == now.dmBitsPerPel) max = Math.Max(max, (int)mode.dmDisplayFrequency);
                var screen = new Native.DISPLAY_DEVICE(); screen.cb = card.cb;
                var name = Native.EnumDisplayDevices(card.DeviceName, 0, ref screen, 0) ? screen.DeviceString : "";
                list.Add(new ScreenInfo
                {
                    Name = name.Length == 0 || name.Has("PnP") ? "Monitor " + (list.Count + 1) : name, Width = (int)now.dmPelsWidth, Height = (int)now.dmPelsHeight,
                    Hertz = (int)now.dmDisplayFrequency, MaxHertz = max, Main = (card.StateFlags & 4) != 0
                });
            }
            return list.OrderByDescending(x => x.Main).ToList();
        }

        private static void Network(PcInfo r, IRegistryStore reg)
        {
            var g = Group(r, "Rede", "wifi-high");
            var a = NetworkService.Primary(reg);
            if (a == null) { g.Add("Situação", "Nenhuma rede conectada"); return; }
            r.NetworkName = Plain(a.Device);
            g.Add("Placa", r.NetworkName);
            g.Add("Conexão", a.Type + (a.Speed > 0 ? ", " + Fmt.Speed(a.Speed) : ""));
            g.Add("Endereço IP", a.Ip);
            g.Add("Roteador", a.Gateway?.ToString());
            g.Add("DNS", string.Join(", ", a.Dns.Take(2)));
            var mac = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.Id.Same(a.Id))?.GetPhysicalAddress().GetAddressBytes();
            if (mac?.Length == 6) g.Add("Endereço físico (MAC)", BitConverter.ToString(mac));
        }

        private static void Power(PcInfo r)
        {
            var g = Group(r, "Energia", "battery-charging");
            var active = TweakCatalog.ActivePlan();
            g.Add("Plano de energia", TweakCatalog.PowerPlans().Where(p => p.Item1 == active).Select(p => p.Item2).FirstOrDefault());
            if (!r.IsLaptop) return;
            var p = System.Windows.Forms.SystemInformation.PowerStatus;
            g.Add("Bateria", Fmt.Percent(p.BatteryLifePercent) + (p.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online ? ", na tomada" : ", na bateria"));
            var full = One("SELECT FullChargedCapacity FROM BatteryFullChargedCapacity", @"root\wmi")?.Num("FullChargedCapacity");
            var design = One("SELECT DesignedCapacity FROM BatteryStaticData", @"root\wmi")?.Num("DesignedCapacity");
            if (full > 0 && design > 0) g.Add("Saúde da bateria", $"{Fmt.Percent(Math.Min(1, (double)full.Value / design.Value))} da capacidade de fábrica");
        }

        // ---------- o que dá para melhorar nas peças ----------

        public List<HardwareTip> Tips()
        {
            var list = new List<HardwareTip>();
            foreach (var m in Screens.Where(x => x.MaxHertz >= x.Hertz + 10))
                list.Add(new HardwareTip
                {
                    Icon = "monitor", Title = $"{(Screens.Count > 1 ? m.Name : "Seu monitor")} aceita {m.MaxHertz} Hz e está em {m.Hertz} Hz", Action = "Mudar no Windows", Uri = "ms-settings:display-advanced",
                    Text = "Com a taxa maior a imagem fica mais lisa e o atraso diminui. Escolha a taxa em Configurações avançadas de tela."
                });
            if (RamRated >= RamSpeed + 200 && RamSpeed > 0)
                list.Add(new HardwareTip
                {
                    Icon = "memory", Title = $"A memória aceita {Fmt.Number(RamRated)} MHz e está em {Fmt.Number(RamSpeed)} MHz",
                    Text = "É o que o código dos pentes indica. Para usar tudo, ligue o perfil XMP ou EXPO na BIOS. Se o PC travar depois, volte ao padrão."
                });
            if (RamModules == 1 && RamSlots >= 2 && !RamType.StartsWith("LP", StringComparison.Ordinal))
                list.Add(new HardwareTip
                {
                    Icon = "memory", Title = "A memória trabalha com um pente só",
                    Text = "Um segundo pente igual faz a memória trabalhar em dois canais e ajuda bastante em jogos, mais ainda sem placa de vídeo dedicada."
                });
            if (OnSsd == false)
                list.Add(new HardwareTip { Icon = "hard-drive", Title = "O Windows está num HD", Text = "Trocar por um SSD é o que mais acelera este PC: ele liga e abre programas várias vezes mais rápido." });
            if (Ram is > 0 and < 7L << 30)
                list.Add(new HardwareTip { Icon = "memory", Title = "Pouca memória: " + Fmt.Whole(Ram), Text = "Navegador e Windows juntos já passam disso. Com 8 GB ou mais o PC deixa de usar o disco como memória." });
            return list;
        }

        /// <summary>A ficha em texto, para copiar ou salvar.</summary>
        public string AsText()
        {
            var sb = new StringBuilder().AppendLine("Ficha do computador").AppendLine(DateTime.Now.ToString("g", Fmt.Culture)).AppendLine();
            foreach (var g in Groups)
            {
                sb.AppendLine(g.Title);
                foreach (var (name, value) in g.Lines) sb.AppendLine($"  {name}: {value}");
                sb.AppendLine();
            }
            return sb.ToString();
        }
    }
}
