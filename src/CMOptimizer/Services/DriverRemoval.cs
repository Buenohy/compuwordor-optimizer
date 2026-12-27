using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>Um driver que este app removeu, com a cópia guardada para devolver.</summary>
    public sealed class RemovedDriver
    {
        /// <summary>Nome da pasta desta cópia.</summary>
        internal string Folder { get; set; } = "";
        /// <summary>O .inf dentro do pacote, com o nome que o fabricante deu, como e2fn.inf.</summary>
        public string File { get; set; } = "";
        public string When { get; set; } = "";
        public long Size { get; set; }
        public List<DriverDevice> Devices { get; set; } = new();
        internal DriverDevice Main => Devices[0];
        internal DateTime? Date => DateTime.TryParse(When, null, System.Globalization.DateTimeStyles.RoundtripKind, out var d) ? d.ToLocalTime() : null;
        /// <summary>O mesmo driver que este dispositivo usa agora: ele já voltou, por aqui ou por outro caminho.</summary>
        internal bool Same(DriverDevice d) => d.VersionText == Main.VersionText && d.Provider.Same(Main.Provider);
    }

    /// <summary>Cópias dos drivers removidos: uma pasta para cada, com o pacote original e uma ficha.</summary>
    internal sealed class RemovedStore
    {
        private const string Sheet = "driver.json", Package = "pacote";
        /// <summary>Acima disso não fica cópia: um pacote de placa de vídeo passa de 1 GB, e dá para baixar de novo.</summary>
        internal const long MaxCopy = 500L << 20;

        private readonly string _folder;
        internal Func<string, string?> Find = Locate;
        internal Action<string> Guard = AdminFolder.Guard;

        public RemovedStore(string folder) { _folder = folder; }

        /// <summary>
        /// Onde o Windows guarda o pacote: C:\Windows\INF\oem7.inf é a cópia de trabalho de
        /// C:\Windows\System32\DriverStore\FileRepository\e2fn.inf_amd64_...\e2fn.inf, que tem todos os arquivos.
        /// </summary>
        internal static string? Locate(string inf)
        {
            var path = new StringBuilder(520);
            if (Native.SetupGetInfDriverStoreLocation(inf, IntPtr.Zero, null, path, (uint)path.Capacity, out _) && File.Exists(path.ToString())) return path.ToString();
            Log.Warn($"Pacote de {inf}: código {Fmt.Code(Marshal.GetLastWin32Error())}");
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            return Search(Path.Combine(windows, "INF", inf), Path.Combine(windows, @"System32\DriverStore\FileRepository"));
        }

        /// <summary>Se o Windows não disser, procura o pacote que tem um .inf idêntico.</summary>
        internal static string? Search(string inf, string repository)
        {
            try
            {
                if (!File.Exists(inf)) return null;
                var wanted = File.ReadAllBytes(inf);
                foreach (var folder in FileWalker.Folders(repository))
                {
                    string? same = null;
                    FileWalker.List(folder.Path, f => { if (same == null && f.Size == wanted.Length && f.Path.EndsWith(".inf", StringComparison.OrdinalIgnoreCase) && File.ReadAllBytes(f.Path).SequenceEqual(wanted)) same = f.Path; }, null);
                    if (same != null) return same;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Procurar pacote: " + ex.Message); }
            return null;
        }

        private static IEnumerable<FileEntry> Files(string source) =>
            FileWalker.Files(Path.GetDirectoryName(source)!).Where(f => !f.Path.EndsWith(".pnf", StringComparison.OrdinalIgnoreCase)); // o Windows refaz os .pnf

        /// <summary>Tamanho do pacote, ou nulo se o Windows não disser onde ele está.</summary>
        public long? SizeOf(string inf) => Find(inf) is { } source ? Files(source).Sum(f => f.Size) : null;

        /// <summary>Copia o pacote inteiro. Precisa de administrador.</summary>
        public RemovedDriver Keep(DriverPack p)
        {
            var source = Find(p.Main.Inf) ?? throw new IOException("o Windows não disse onde guarda este driver");
            var from = Path.GetDirectoryName(source)!;
            Guard(Path.GetDirectoryName(_folder)!); // quem mandasse na pasta de cima poderia trocar a de baixo
            Guard(_folder);
            var r = new RemovedDriver
            {
                Folder = DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + "-" + Path.GetFileNameWithoutExtension(source),
                File = Path.GetFileName(source), When = DateTime.UtcNow.ToString("o"), Devices = p.Devices.ToList()
            };
            var name = r.Folder;
            for (int n = 2; Directory.Exists(Path.Combine(_folder, r.Folder)); n++) r.Folder = name + "-" + n;
            var to = Path.Combine(_folder, r.Folder);
            try
            {
                foreach (var f in Files(source))
                {
                    var target = Path.Combine(to, Package, f.Path.Substring(from.Length).TrimStart('\\'));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(f.Path, target);
                    r.Size += f.Size;
                }
                Json.Save(Path.Combine(to, Sheet), r);
                return r;
            }
            catch { Drop(r); throw; }
        }

        /// <summary>As cópias guardadas, da mais nova para a mais velha.</summary>
        public List<RemovedDriver> List()
        {
            var list = new List<RemovedDriver>();
            try
            {
                if (!Directory.Exists(_folder)) return list;
                foreach (var dir in Directory.GetDirectories(_folder).OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase))
                    if (Json.Load<RemovedDriver>(Path.Combine(dir, Sheet)) is { Devices.Count: > 0 } r)
                    {
                        r.Folder = Path.GetFileName(dir);
                        if (File.Exists(PathOf(r))) list.Add(r);
                    }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Drivers removidos: " + ex.Message); }
            return list;
        }

        /// <summary>O .inf da cópia, para o Windows instalar de novo.</summary>
        public string PathOf(RemovedDriver r) => Path.Combine(_folder, r.Folder, Package, Path.GetFileName(r.File));

        public void Drop(RemovedDriver r)
        {
            var dir = Path.Combine(_folder, r.Folder);
            try { if (r.Folder.Length > 0 && Directory.Exists(dir)) Directory.Delete(dir, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Apagar cópia de driver: " + ex.Message); }
        }
    }

    /// <summary>O que acontece se um driver for removido: a base da pergunta que o app faz antes.</summary>
    public sealed class RemovalPlan
    {
        /// <summary>Por que este driver não sai por aqui; nulo quando pode sair.</summary>
        public string? Blocked { get; private set; }
        public string Text { get; private set; } = "";
        /// <summary>Uma cópia do pacote fica guardada para devolver.</summary>
        public bool Keeps { get; private set; }

        /// <param name="disks">Dispositivos no caminho até os discos deste PC.</param>
        /// <param name="size">Tamanho do pacote; nulo quando não dá para copiar.</param>
        /// <param name="point">Um ponto de restauração vai ser criado antes.</param>
        internal static RemovalPlan Of(DriverPack p, int build, ICollection<string> disks, long? size, bool point)
        {
            var plan = new RemovalPlan { Blocked = Why(p, build, disks) };
            if (plan.Blocked != null) return plan;
            plan.Keeps = size is { } s && s <= RemovedStore.MaxCopy;
            var parts = new List<string> { Effect(p) };
            var version = p.Main.VersionText.Length > 0 ? $"a versão {p.Main.VersionText}" + (p.Main.Provider.Length > 0 ? $" ({p.Main.Provider})" : "") : "este driver";
            parts.Add($"O Windows desinstala {version} e passa a usar o driver dele, se tiver um para esta peça. Depois, pode buscar outro sozinho no Windows Update.");
            if (p.Others > 0) parts.Add($"O mesmo driver atende também {Names(p.Devices.Skip(1))}.");
            if (p.Devices.All(d => d.Id.StartsWith(@"ROOT\", StringComparison.OrdinalIgnoreCase))) parts.Add("Este dispositivo é virtual, criado por um programa. O melhor caminho é desinstalar o programa, em Aplicativos.");
            var before = point ? " Antes de tudo, o app cria um ponto de restauração." : "";
            parts.Add((plan.Keeps ? $"Para voltar atrás, o app guarda uma cópia ({Fmt.Bytes(size!.Value)}): use Devolver nesta mesma linha."
                : (size == null ? "Não dá para guardar uma cópia deste driver" : $"O pacote é grande ({Fmt.Bytes(size.Value)}) e não fica cópia") + ". Para ter o driver de volta, use Atualizar ou o site do fabricante.") + before);
            plan.Text = string.Join("\n\n", parts);
            return plan;
        }

        /// <summary>Driver de fabricante, que o Windows guarda como oem7.inf. Os do próprio Windows têm outros nomes.</summary>
        internal static bool IsVendor(string inf) => Regex.IsMatch(inf, @"^oem\d{1,6}\.inf$", RegexOptions.IgnoreCase);

        private static string? Why(DriverPack p, int build, ICollection<string> disks)
        {
            if (p.Problem == 28 || p.Absent) return "Este dispositivo não tem driver instalado.";
            if (!IsVendor(p.Main.Inf)) return "Este driver faz parte do Windows, e o Windows não deixa tirar.";
            if (p.Devices.Any(d => d.Class.Same("Firmware"))) return "Isto é um firmware: ele fica gravado na peça, e remover o driver não desfaz a gravação.";
            if (p.Devices.Any(d => disks.Contains(d.Id))) return "O disco deste PC depende deste driver. Sem ele, o Windows pode não ligar mais.";
            if (build < 9200 && p.Devices.Any(d => d.Class.Same("USB") && d.Id.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase)))
                return "Neste Windows, as portas USB 3.0 só funcionam com este driver. Sem ele, o teclado e o mouse podem parar, e não daria para desfazer.";
            return null;
        }

        private static string Effect(DriverPack p)
        {
            bool Any(params string[] classes) => p.Devices.Any(d => classes.Any(c => d.Class.Same(c)));
            return Any("Display") ? "A tela vai piscar e ficar com o vídeo básico do Windows: imagem simples, sem aceleração para jogos e vídeos."
                : Any("Net") ? "Este PC pode ficar sem internet até o driver voltar."
                : Any("USB") ? "O que estiver ligado nessas portas USB pode parar, inclusive o mouse e o teclado."
                : Any("Mouse", "Keyboard", "HIDClass") ? "O mouse, o teclado ou o touchpad pode parar ou perder funções."
                : Any("Bluetooth") ? "Fones, mouse, teclado e controles Bluetooth podem parar."
                : Any("MEDIA", "AudioEndpoint", "AudioProcessingObject") ? "O som pode parar."
                : Any("Biometric") ? "A digital ou o rosto podem deixar de desbloquear o PC. Tenha a senha em mãos."
                : Any("Camera", "Image") ? "A câmera ou o scanner pode parar."
                : Any("Printer", "PrintQueue") ? "A impressora pode parar."
                : Any("Ports", "Modem") ? "O aparelho ligado nesta porta deixa de conversar com o PC."
                : Any("System", "Processor", "Computer") ? "A placa-mãe pode perder recursos, como a economia de energia."
                : "A peça pode parar de funcionar.";
        }

        private static string Names(IEnumerable<DriverDevice> devices)
        {
            var n = devices.Select(d => d.Name).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
            var shown = n.Take(3).ToList();
            int rest = devices.Count() - devices.Count(d => shown.Contains(d.Name, StringComparer.CurrentCultureIgnoreCase));
            if (rest > 0) return string.Join(", ", shown) + " e mais " + Fmt.Count(rest, "dispositivo", "dispositivos");
            return shown.Count == 1 ? shown[0] : string.Join(", ", shown.Take(shown.Count - 1)) + " e " + shown.Last();
        }
    }

    /// <summary>Tira um driver do Windows.</summary>
    internal static class DriverUninstaller
    {
        public static async Task<InstallResult> Run(string inf, List<DriverDevice> devices, int build)
        {
            if (!RemovalPlan.IsVendor(inf)) return new InstallResult { Message = "Este driver faz parte do Windows, e o Windows não deixa tirar." };
            // O pnputil passa cada dispositivo para o melhor driver que sobrar e só então apaga o pacote.
            if (build >= 14393) return Outcome((await Runner.Run(Path.Combine(Runner.System32, "pnputil.exe"), $"/delete-driver {inf} /uninstall", null, default, null, null, 10 * 60_000)).ExitCode);
            return await Task.Run(() => Older(inf, devices));
        }

        /// <summary>O pnputil do Windows 7 ao 10 1511 só apaga o pacote. Aqui, primeiro sai o dispositivo, depois o pacote, e o Windows procura as peças de novo.</summary>
        internal static InstallResult Older(string inf, List<DriverDevice> devices)
        {
            const int NoSuchDevice = unchecked((int)0xE000020B);
            bool reboot = false;
            var set = Native.SetupDiCreateDeviceInfoList(IntPtr.Zero, IntPtr.Zero);
            if (set == Native.INVALID_HANDLE) return Outcome(Marshal.GetLastWin32Error());
            try
            {
                foreach (var d in devices)
                {
                    var data = new Native.SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf(typeof(Native.SP_DEVINFO_DATA)) };
                    if (!Native.SetupDiOpenDeviceInfo(set, d.Id, IntPtr.Zero, 0, ref data))
                    {
                        if (Marshal.GetLastWin32Error() is var e && e == NoSuchDevice) continue; // já foi desligado do PC
                        return Outcome(e);
                    }
                    if (!Native.DiUninstallDevice(IntPtr.Zero, set, ref data, 0, out var restart)) return Outcome(Marshal.GetLastWin32Error());
                    reboot |= restart;
                }
            }
            finally { Native.SetupDiDestroyDeviceInfoList(set); }
            int code = Native.SetupUninstallOEMInf(inf, 1, IntPtr.Zero) ? 0 : Marshal.GetLastWin32Error();
            // Mesmo se o pacote ficou, o Windows precisa achar as peças de novo.
            if (Native.CM_Locate_DevNode(out var root, null, 0) == 0) Native.CM_Reenumerate_DevNode(root, 1);
            return code != 0 ? Outcome(code) : Outcome(reboot ? 3010 : 0);
        }

        internal static InstallResult Outcome(int code) => code switch
        {
            0 => new InstallResult { Ok = true, Message = "Removido." },
            3010 or 1641 => new InstallResult { Ok = true, Reboot = true, Message = "Removido." },
            5 => new InstallResult { Message = "Precisa de administrador." },
            2 or unchecked((int)0xE000023C) => new InstallResult { Message = "O Windows não encontrou mais este driver. Procure de novo." },
            unchecked((int)0xE000023D) => new InstallResult { Message = "O driver está em uso, e o Windows não deixou remover. Reinicie o PC e tente de novo." },
            _ => new InstallResult { Message = $"O Windows não removeu o driver (código {Fmt.Code(code)})." }
        };
    }
}
