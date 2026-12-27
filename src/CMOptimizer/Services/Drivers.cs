using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>Um dispositivo do PC e o driver que ele usa agora.</summary>
    public sealed class DriverDevice
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Class { get; set; } = "";
        public string Provider { get; set; } = "";
        public string Inf { get; set; } = "";
        public string VersionText { get; set; } = "";
        public DateTime? Date { get; set; }
        /// <summary>Identificador que o Windows usou para escolher este driver.</summary>
        public string Match { get; set; } = "";
        /// <summary>Todos os identificadores do dispositivo, do mais exato ao mais genérico.</summary>
        public string[] Ids { get; set; } = new string[0];
        /// <summary>Código do Gerenciador de Dispositivos; zero quando funciona.</summary>
        public int Problem { get; set; }

        internal Version? Version => DriverVersion.Parse(VersionText);
        /// <summary>Driver que vem no Windows e se atualiza com ele.</summary>
        internal bool FromWindows => Provider.Same("Microsoft");
        /// <summary>A placa de vídeo está no modo básico: falta o driver do fabricante.</summary>
        internal bool Basic => Class.Same("Display") && FromWindows && (Inf.Same("display.inf") || Inf.Same("basicdisplay.inf") || Name.Has("Basic Display") || Name.Has("Vídeo Básico"));
        internal bool Missing => Problem == 28 || Basic;
    }

    internal static class DriverVersion
    {
        /// <summary>Lê "2.1.5.15" com quatro números, para 10.1.45 e 10.1.45.0 serem iguais.</summary>
        public static Version? Parse(string? text)
        {
            var p = (text ?? "").Trim().Split('.');
            if (p.Length is < 2 or > 4) return null;
            var n = new int[4];
            for (int i = 0; i < p.Length; i++) if (!int.TryParse(p[i], NumberStyles.None, CultureInfo.InvariantCulture, out n[i])) return null;
            return new Version(n[0], n[1], n[2], n[3]);
        }

        /// <summary>A versão no fim de títulos como "Intel - net - 24.10.0.4" ou "Intel Net Driver Update (2.1.5.15)".</summary>
        public static string FromTitle(string title) => Regex.Match(title, @"(\d+(?:\.\d+){1,3})\)?\s*$").Groups[1].Value;

        /// <summary>
        /// Mais nova de verdade: número maior e data que não volta no tempo. Só o número engana quando o fabricante
        /// tem duas famílias de driver para a mesma peça. A Intel usa datas de 1968 em alguns; essas não contam.
        /// </summary>
        public static bool IsNewer(Version offer, DateTime? offerDate, Version? now, DateTime? nowDate)
        {
            if (now == null) return true;
            if (offer <= now) return false;
            return offerDate is not { Year: > 1999 } a || nowDate is not { Year: > 1999 } b || a >= b.AddDays(-2);
        }
    }

    public enum DriverState
    {
        /// <summary>Ainda não comparado.</summary>
        Waiting,
        Checking,
        /// <summary>Nada mais novo no Windows Update nem no catálogo.</summary>
        Current,
        Outdated,
        /// <summary>O catálogo da Microsoft não tem este driver: não há com o que comparar.</summary>
        Unlisted,
        /// <summary>Trocado agora há pouco por este app.</summary>
        Updated
    }

    /// <summary>A versão mais nova que a Microsoft publica para um dispositivo.</summary>
    public sealed class DriverOffer
    {
        public string Title { get; set; } = "";
        public string VersionText { get; set; } = "";
        public DateTime? Date { get; set; }
        public long Size { get; set; }
        /// <summary>Item do catálogo; vazio quando veio do Windows Update.</summary>
        public string CatalogId { get; set; } = "";
        internal UpdateItem? Update { get; set; }
        internal Version? Version => DriverVersion.Parse(VersionText);
        internal bool FromUpdate => CatalogId.Length == 0;
    }

    /// <summary>Um driver instalado e todos os dispositivos que ele atende.</summary>
    public sealed class DriverPack
    {
        public List<DriverDevice> Devices { get; } = new();
        public DriverDevice Main => Devices[0];
        public DriverState State { get; internal set; }
        public DriverOffer? Offer { get; internal set; }
        /// <summary>O que aconteceu na atualização ou na remoção feita por aqui.</summary>
        public string Result { get; internal set; } = "";
        /// <summary>A cópia de um driver que este app já tirou deste dispositivo.</summary>
        public RemovedDriver? Removed { get; internal set; }
        /// <summary>Não está ligado ao PC agora: aparece só por causa da cópia guardada.</summary>
        public bool Absent { get; internal set; }
        /// <summary>O pacote já saiu do Windows, mas a peça só larga o driver quando o PC reiniciar.</summary>
        public bool Pending { get; internal set; }
        /// <summary>Continua sem o driver do fabricante depois da remoção.</summary>
        public bool Gone => Removed != null && (Missing || Absent || Pending || Main.FromWindows);
        /// <summary>Só driver de fabricante sai. O que é arriscado tirar é recusado depois, com a explicação.</summary>
        public bool CanRemove => !Gone && Problem != 28 && RemovalPlan.IsVendor(Main.Inf);

        public string Key => Main.Problem == 28 ? Main.Id : string.Join("|", Main.Inf, Main.VersionText, Main.Provider);
        public string Title => Main.Name;
        public int Others => Devices.Count - 1;
        public DriverKind Kind => DriverKind.Of(Main.Class);
        /// <summary>O código de problema mais importante entre os dispositivos. 22 é desativado de propósito.</summary>
        public int Problem => Devices.Select(d => d.Problem).FirstOrDefault(p => p is not (0 or 22 or 45));
        public bool Missing => Devices.Any(d => d.Missing);

        public Level Level => Problem != 0 && Problem != 14 || Missing ? Level.Critical : Gone ? Level.Unknown : State switch
        {
            DriverState.Outdated => Level.Attention, DriverState.Current or DriverState.Updated => Level.Ok, _ => Level.Unknown
        };

        internal int Rank => Level == Level.Critical ? 0 : Gone ? 1 : State switch { DriverState.Outdated => 2, DriverState.Updated => 3, DriverState.Current => 5, DriverState.Unlisted => 6, _ => 4 };

        public string ProblemText => Pending ? "Reinicie o PC para concluir a remoção" : Missing ? Problem == 28 ? "Sem driver instalado" : "Usa o vídeo básico do Windows: falta o driver da placa" : Problem switch
        {
            0 => "", 10 => "O dispositivo não conseguiu iniciar", 14 => "Reinicie o PC para o dispositivo funcionar", 43 => "O dispositivo avisou que está com defeito",
            31 or 32 or 39 => "O Windows não conseguiu carregar o driver", 37 or 18 or 19 => "O driver precisa ser instalado de novo", 48 => "O Windows bloqueou este driver por segurança",
            52 => "O Windows não conseguiu conferir a assinatura do driver", _ => "O dispositivo está com um problema (código " + Problem + ")"
        };
    }

    /// <summary>Tipo de dispositivo com nome em português e ícone.</summary>
    public sealed class DriverKind
    {
        public string Name { get; }
        public string Icon { get; }
        internal int Order { get; }
        private DriverKind(int order, string name, string icon) { Order = order; Name = name; Icon = icon; }

        private static readonly DriverKind Other = new(50, "Outro dispositivo", "plug");
        private static readonly Dictionary<string, DriverKind> Map = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Display"] = new(0, "Vídeo", "graphics-card"), ["Net"] = new(1, "Rede", "wifi-high"), ["MEDIA"] = new(2, "Áudio", "speaker-high"), ["AudioEndpoint"] = new(2, "Áudio", "speaker-high"),
            ["Bluetooth"] = new(3, "Bluetooth", "broadcast"), ["SCSIAdapter"] = new(4, "Armazenamento", "hard-drives"), ["HDC"] = new(4, "Armazenamento", "hard-drives"), ["DiskDrive"] = new(4, "Armazenamento", "hard-drives"),
            ["System"] = new(5, "Sistema", "cpu"), ["Processor"] = new(5, "Sistema", "cpu"), ["Computer"] = new(5, "Sistema", "cpu"), ["USB"] = new(6, "USB", "plug"), ["USBDevice"] = new(6, "USB", "plug"),
            ["Camera"] = new(7, "Câmera", "camera"), ["Image"] = new(7, "Câmera", "camera"), ["Mouse"] = new(8, "Mouse", "mouse"), ["Keyboard"] = new(8, "Teclado", "keyboard"), ["HIDClass"] = new(8, "Entrada", "mouse"),
            ["Printer"] = new(9, "Impressora", "printer"), ["PrintQueue"] = new(9, "Impressora", "printer"), ["Monitor"] = new(10, "Monitor", "monitor"), ["Ports"] = new(11, "Portas", "plug"), ["Modem"] = new(11, "Portas", "plug"),
            ["Biometric"] = new(12, "Biometria", "user"), ["SecurityDevices"] = new(12, "Segurança", "lock"), ["SmartCardReader"] = new(12, "Segurança", "lock"), ["Battery"] = new(13, "Bateria", "battery-charging"),
            ["WPD"] = new(14, "Dispositivo portátil", "plug"), ["Firmware"] = new(15, "Firmware", "cpu"), ["Extension"] = new(40, "Componente", "package"), ["SoftwareComponent"] = new(40, "Componente", "package"),
            ["SoftwareDevice"] = new(41, "Componente", "package"), ["AudioProcessingObject"] = new(40, "Componente", "package")
        };

        public static DriverKind Of(string cls) => Map.TryGetValue(cls, out var k) ? k : Other;
    }

    /// <summary>Lê os dispositivos ligados ao PC e o driver de cada um, direto do Registro.</summary>
    internal static class DriverReader
    {
        private const string Enum = @"SYSTEM\CurrentControlSet\Enum\", Classes = @"SYSTEM\CurrentControlSet\Control\Class\";

        public static List<DriverDevice> Read(IRegistryStore reg)
        {
            if (Samples.Devices != null) return Samples.Devices();
#if PREVIA
            // Ensaio: os dispositivos de um PC comum, para consultar o catálogo de verdade.
            if (Environment.GetEnvironmentVariable("CMO_DISPOSITIVOS") is { Length: > 0 } file) return Json.Load<List<DriverDevice>>(file) ?? new List<DriverDevice>();
#endif
            var list = new List<DriverDevice>();
            foreach (var (id, problem) in Present())
                try { if (Read(reg, id, problem) is { } d) list.Add(d); }
                catch (Exception ex) { Log.Warn($"Dispositivo {id}: {ex.Message}"); }
            return list;
        }

        /// <summary>Nulo quando o dispositivo não usa driver, como volumes e botões.</summary>
        internal static DriverDevice? Read(IRegistryStore reg, string id, int problem)
        {
            var path = Enum + id;
            string Text(string name) => Label(reg.GetText(Hive.LocalMachine, path, name));
            string[] Many(string name) => (reg.Get(Hive.LocalMachine, path, name)?.Data as string[] ?? new string[0]).Where(s => s.Length > 0).ToArray();
            var ids = Many("HardwareID").Concat(Many("CompatibleIDs")).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var key = reg.GetText(Hive.LocalMachine, path, "Driver");
            if (string.IsNullOrEmpty(key) && problem != 28) return null;
            var d = new DriverDevice { Id = id, Problem = problem, Ids = ids, Class = Text("Class") };
            string Of(string name) => string.IsNullOrEmpty(key) ? "" : reg.GetText(Hive.LocalMachine, Classes + key, name)?.Trim() ?? "";
            d.Name = Text("FriendlyName").Or(Text("DeviceDesc")).Or(Of("DriverDesc")).Or("Dispositivo desconhecido");
            d.Provider = Label(Of("ProviderName"));
            d.Inf = Of("InfPath");
            d.VersionText = Of("DriverVersion");
            d.Match = Of("MatchingDeviceId");
            d.Date = Date(reg.Get(Hive.LocalMachine, Classes + key, "DriverDateData")?.Data as byte[], Of("DriverDate"));
            return d;
        }

        /// <summary>"@oem12.inf,%nome%;Intel(R) Ethernet" vira "Intel(R) Ethernet".</summary>
        internal static string Label(string? text)
        {
            var t = (text ?? "").Trim();
            return t.StartsWith("@", StringComparison.Ordinal) && t.LastIndexOf(';') is > 0 and var i ? t.Substring(i + 1).Trim() : t;
        }

        internal static DateTime? Date(byte[]? data, string text)
        {
            if (data is { Length: 8 } && BitConverter.ToInt64(data, 0) is > 0 and var ticks)
                try { return DateTime.FromFileTimeUtc(ticks).Date; } catch (ArgumentOutOfRangeException) { }
            return DateTime.TryParseExact(text, "M-d-yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        }

        private static List<(string Id, int Problem)> Present()
        {
            const uint Here = 0x100, HasProblem = 0x400; // só o que está ligado ao PC agora
            var list = new List<(string, int)>();
            for (int attempt = 0; attempt < 3; attempt++) // a lista pode crescer entre as duas chamadas
            {
                int r = Native.CM_Get_Device_ID_List_Size(out var length, null, Here);
                if (r != 0 || length < 2) { Log.Warn($"Lista de dispositivos: código {r}"); return list; }
                var buffer = new char[length];
                r = Native.CM_Get_Device_ID_List(null, buffer, length, Here);
                if (r == 26) continue; // buffer pequeno
                if (r != 0) { Log.Warn($"Lista de dispositivos: código {r}"); return list; }
                foreach (var id in new string(buffer).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries))
                    list.Add((id, Native.CM_Locate_DevNode(out var node, id, 0) == 0 && Native.CM_Get_DevNode_Status(out var status, out var problem, node, 0) == 0 && (status & HasProblem) != 0 ? (int)problem : 0));
                break;
            }
            return list;
        }

        /// <summary>Tudo que fica entre a placa-mãe e os discos internos: tirar um driver daí pode deixar o PC sem ligar.</summary>
        internal static HashSet<string> DiskPath(IEnumerable<DriverDevice> devices)
        {
            var chains = devices.Where(d => d.Class.Same("DiskDrive")).Select(d => Chain(d.Id)).ToList();
            bool Usb(List<string> chain) => chain.Any(id => id.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase) || id.StartsWith(@"USBSTOR\", StringComparison.OrdinalIgnoreCase));
            // Pendrives e discos externos não contam, a não ser que o Windows rode de um deles.
            var inside = chains.Any(c => !Usb(c)) ? chains.Where(c => !Usb(c)) : chains;
            return new HashSet<string>(inside.SelectMany(c => c), StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>O dispositivo e tudo em que ele está ligado, até a raiz.</summary>
        private static List<string> Chain(string id)
        {
            var list = new List<string> { id };
            if (Native.CM_Locate_DevNode(out var node, id, 0) != 0) return list;
            for (int i = 0; i < 40 && Native.CM_Get_Parent(out var parent, node, 0) == 0; i++, node = parent)
            {
                var name = new System.Text.StringBuilder(260);
                if (Native.CM_Get_Device_ID(parent, name, (uint)name.Capacity, 0) == 0) list.Add(name.ToString());
            }
            return list;
        }

        /// <summary>Junta os dispositivos que usam o mesmo driver.</summary>
        internal static List<DriverPack> Group(IEnumerable<DriverDevice> devices) => devices
            .GroupBy(d => d.Problem == 28 ? d.Id : d.Inf + "|" + d.VersionText + "|" + d.Provider, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var p = new DriverPack();
                // O principal: com problema, depois pelo tipo mais importante.
                p.Devices.AddRange(g.OrderBy(d => d.Problem is 0 or 22 or 45 ? 1 : 0).ThenBy(d => DriverKind.Of(d.Class).Order).ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase));
                return p;
            }).ToList();
    }
}
