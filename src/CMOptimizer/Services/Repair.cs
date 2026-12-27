using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    public sealed class ChangedDefault
    {
        public string Title { get; internal set; } = "";
        public string Current { get; internal set; } = "";
        public string Default { get; internal set; } = "";
    }

    /// <summary>Barra de tarefas: compara com o padrão do Windows, restaura e conserta.</summary>
    public static class TaskbarRepair
    {
        private const string Adv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        private const string Search = @"Software\Microsoft\Windows\CurrentVersion\Search";
        private const string Tray = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\TrayNotify";
        private static string Stuck => @"Software\Microsoft\Windows\CurrentVersion\Explorer\StuckRects" + (WindowsVersion.Current.Is10 ? "3" : "2");

        // Programas que substituem ou enfeitam a barra e costumam quebrar depois de uma atualização do Windows.
        private static readonly string[] Modders =
            { "ExplorerPatcher", "StartAllBack", "StartIsBack", "Start11", "TranslucentTB", "TaskbarX", "RoundedTB", "Windhawk", "7+ Taskbar Tweaker", "Open-Shell" };

        public static List<ChangedDefault> Changed(IRegistryStore reg, WindowsVersion win)
        {
            var list = new List<ChangedDefault>();
            void Check(string title, string path, string name, int def, Func<int, string> text)
            {
                var v = reg.GetInt(Hive.CurrentUser, path, name) ?? def;
                if (v != def) list.Add(new ChangedDefault { Title = title, Current = text(v), Default = text(def) });
            }
            if (win.Is11) Check("Posição dos ícones", Adv, "TaskbarAl", 1, v => v == 0 ? "Esquerda" : "Centro");
            Check("Agrupar janelas", Adv, "TaskbarGlomLevel", 0, v => v == 0 ? "Sempre" : v == 1 ? "Só com a barra cheia" : "Nunca");
            if (win.Is10) Check("Pesquisa", Search, "SearchboxTaskbarMode", 2, v => v == 0 ? "Oculta" : v == 1 ? "Só o ícone" : v == 2 ? "Caixa" : "Ícone e texto");
            if (win.Is10) Check("Visão de Tarefas", Adv, "ShowTaskViewButton", 1, v => v == 0 ? "Oculta" : "Visível");
            if (IsAutoHide()) list.Add(new ChangedDefault { Title = "Ocultar automaticamente", Current = "Ligado", Default = "Desligado" });
            if (!win.Is11 && reg.Get(Hive.CurrentUser, Stuck, "Settings")?.Data is byte[] b && b.Length > 12 && b[12] != 3)
                list.Add(new ChangedDefault { Title = "Lado da tela", Current = b[12] == 0 ? "Esquerda" : b[12] == 1 ? "Em cima" : "Direita", Default = "Embaixo" });
            return list;
        }

        public static List<string> InstalledModders(IEnumerable<InstalledApp> apps) =>
            apps.Select(a => a.Name).Where(n => Modders.Any(m => n.Has(m))).Distinct().ToList();

        /// <summary>Volta a barra ao padrão. Fica no histórico, então dá para desfazer.</summary>
        public static void Restore(ChangeHistory history, WindowsVersion win)
        {
            history.Apply("barra:padrao", "Barra de tarefas no padrão do Windows", tx =>
            {
                foreach (var n in new[] { "TaskbarAl", "TaskbarGlomLevel", "ShowTaskViewButton" }) tx.Delete(Hive.CurrentUser, Adv, n);
                tx.Delete(Hive.CurrentUser, Search, "SearchboxTaskbarMode");
                if (!win.Is11 && tx.Registry.Get(Hive.CurrentUser, Stuck, "Settings")?.Data is byte[] b && b.Length > 12 && b[12] != 3)
                {
                    var n = (byte[])b.Clone();
                    n[12] = 3;
                    tx.Set(Hive.CurrentUser, Stuck, "Settings", RegValue.B(n));
                }
            });
            SetAutoHide(false);
            Native.BroadcastSetting("TraySettings");
        }

        private static bool IsAutoHide()
        {
            try
            {
                var d = new Native.APPBARDATA { cbSize = (uint)Marshal.SizeOf(typeof(Native.APPBARDATA)) };
                return (Native.SHAppBarMessage(4, ref d).ToUInt64() & 1) != 0;
            }
            catch { return false; }
        }

        private static void SetAutoHide(bool on)
        {
            var d = new Native.APPBARDATA { cbSize = (uint)Marshal.SizeOf(typeof(Native.APPBARDATA)), hWnd = Native.FindWindow("Shell_TrayWnd", null), lParam = new IntPtr(on ? 1 : 2) };
            Native.SHAppBarMessage(10, ref d);
        }

        /// <summary>Fecha e abre o Explorador, e reabre as pastas que estavam na tela.</summary>
        public static async Task RestartExplorer(Action? whileClosed = null)
        {
            var folders = OpenFolders();
            var session = Process.GetCurrentProcess().SessionId;
            foreach (var p in Process.GetProcessesByName("explorer"))
                using (p)
                    try { if (p.SessionId == session) { p.Kill(); p.WaitForExit(4000); } } catch (Exception ex) { Log.Warn("explorer: " + ex.Message); }
            if (whileClosed != null) await Task.Run(whileClosed);
            // O Windows costuma reabrir sozinho; se não reabrir, o app abre.
            for (int i = 0; i < 15 && !Running(); i++) await Task.Delay(200);
            if (!Running()) Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"))?.Dispose();
            for (int i = 0; i < 40 && Native.FindWindow("Shell_TrayWnd", null) == IntPtr.Zero; i++) await Task.Delay(250);
            if (folders.Count > 0) await Task.Delay(1200);
            foreach (var f in folders) Runner.TryOpen("explorer.exe", "\"" + f + "\"");
            Log.Info($"Explorador reiniciado; {folders.Count} pastas reabertas");

            bool Running() => Process.GetProcessesByName("explorer").Any(p => { using (p) try { return p.SessionId == session && !p.HasExited; } catch { return false; } });
        }

        private static List<string> OpenFolders()
        {
            var list = new List<string>();
            try
            {
                var type = Type.GetTypeFromProgID("Shell.Application");
                if (type == null) return list;
                dynamic shell = Activator.CreateInstance(type);
                foreach (dynamic w in shell.Windows())
                {
                    try
                    {
                        string url = (string?)w.LocationURL ?? "";
                        if (((string)w.FullName).EndsWith("explorer.exe", StringComparison.OrdinalIgnoreCase) && url.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
                            list.Add(new Uri(url).LocalPath);
                    }
                    catch { }
                }
                Marshal.FinalReleaseComObject(shell);
            }
            catch (Exception ex) { Log.Warn("Pastas abertas: " + ex.Message); }
            return list.Distinct(StringComparer.OrdinalIgnoreCase).Take(12).ToList();
        }

        /// <summary>Apaga o cache de ícones com o Explorador fechado; o Windows recria.</summary>
        public static Task RebuildIconCache() => RestartExplorer(() =>
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var files = new List<string> { Path.Combine(local, "IconCache.db") };
            var dir = Path.Combine(local, @"Microsoft\Windows\Explorer");
            if (Directory.Exists(dir)) files.AddRange(Directory.GetFiles(dir, "iconcache*.db"));
            foreach (var f in files.Where(File.Exists))
                for (int i = 0; i < 5; i++)
                {
                    try { File.Delete(f); break; }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Thread.Sleep(200); }
                }
        });

        /// <summary>Esquece os ícones antigos da bandeja (ao lado do relógio).</summary>
        public static Task ResetTrayIcons(ChangeHistory history) => RestartExplorer(() =>
            history.Apply("barra:bandeja", "Ícones da bandeja reiniciados", tx =>
            {
                tx.Delete(Hive.CurrentUser, Tray, "IconStreams");
                tx.Delete(Hive.CurrentUser, Tray, "PastIconsStream");
                tx.DeleteKey(Hive.CurrentUser, @"Control Panel\NotifyIconSettings");
            }));

        /// <summary>
        /// Registra de novo os pacotes do Iniciar e da barra. É o conserto que a Microsoft recomenda quando
        /// eles não abrem depois de uma atualização.
        /// </summary>
        public static async Task Reregister()
        {
            const string script = @"
$pastas = 'MicrosoftWindows.Client.CBS_cw5n1h2txyewy','Microsoft.UI.Xaml.CBS_8wekyb3d8bbwe','MicrosoftWindows.Client.Core_cw5n1h2txyewy','Microsoft.Windows.StartMenuExperienceHost_cw5n1h2txyewy','ShellExperienceHost_cw5n1h2txyewy'
$ok = 0
foreach ($p in $pastas) {
  $m = Join-Path $env:WINDIR ""SystemApps\$p\appxmanifest.xml""
  if (Test-Path $m) { try { Add-AppxPackage -Register -Path $m -DisableDevelopmentMode -ForceApplicationShutdown; $ok++ } catch { [Console]::Error.WriteLine($_.Exception.Message) } }
}
$ok";
            var r = await Runner.PowerShell(script, default, 180_000);
            if (!int.TryParse(r.Output.Trim(), out var n) || n == 0) throw new InvalidOperationException("Nenhum pacote pôde ser registrado. " + r.Error.Trim().Split('\n')[0]);
            await RestartExplorer();
        }
    }

    public sealed class RepairJob
    {
        public string Id { get; internal set; } = "";
        public string Title { get; internal set; } = "";
        public string Description { get; internal set; } = "";
        public string Icon { get; internal set; } = "wrench";
        public bool NeedsAdmin { get; internal set; } = true;
        /// <summary>Texto da confirmação, ou nulo quando dá para rodar direto.</summary>
        public string? Confirm { get; internal set; }
        /// <summary>Recebe (progresso de 0 a 1 ou nulo, linha de texto) e devolve a mensagem final.</summary>
        public Func<Action<double?, string?>, CancellationToken, Task<string>> Run { get; internal set; } = (_, _) => Task.FromResult("");
    }

    /// <summary>
    /// A última corrida de uma ferramenta de reparo (SFC ou DISM), em valores que programa lê.
    /// A bancada manda isso ao GLPI; a tela continua recebendo a frase de sempre.
    /// </summary>
    public sealed class ToolRun
    {
        public string Id { get; internal set; } = "";
        public string Verdict { get; internal set; } = nameof(RepairVerdict.Unknown);
        public int ExitCode { get; internal set; }
        public double Seconds { get; internal set; }
        public string Summary { get; internal set; } = "";

        public RepairVerdict Value => Enum.TryParse<RepairVerdict>(Verdict, out var v) ? v : RepairVerdict.Unknown;
    }

    /// <summary>Consertos do Windows feitos com as ferramentas da própria Microsoft.</summary>
    public static class RepairService
    {
        private static string Tool(string n) => Path.Combine(Runner.System32, n);
        private static Encoding Oem => Encoding.GetEncoding(CultureInfo.InstalledUICulture.TextInfo.OEMCodePage);

        private static readonly object RunsGate = new();
        private static readonly Dictionary<string, ToolRun> Runs = new();

        /// <summary>O que a última corrida de "sfc" ou "dism" encontrou, ou nulo se ainda não rodou.</summary>
        public static ToolRun? LastRun(string id) { lock (RunsGate) return Runs.Find(id); }

        internal static void Remember(ToolRun run) { lock (RunsGate) Runs[run.Id] = run; }

        /// <summary>
        /// Resultado do "sfc /scannow" pela frase final, com os radicais que valem em português, inglês
        /// e espanhol. A ordem importa: "não conseguiu corrigir" também fala de corrompidos.
        /// </summary>
        internal static RepairVerdict ReadScannow(string verdictLine)
        {
            bool Any(params string[] words) => words.Any(w => verdictLine.Has(w));
            if (Any("não encontrou", "did not find", "no encontró")) return RepairVerdict.Healthy;
            if (Any("não conseguiu", "unable to", "no pudo")) return RepairVerdict.Unrepairable;
            if (Any("reparou", "repaired", "reparó")) return RepairVerdict.Repaired;
            if (Any("pendente", "pending", "pendiente")) return RepairVerdict.PendingReboot;
            if (Any("viola", "corrup", "corromp")) return RepairVerdict.Repairable;
            return RepairVerdict.Unknown;
        }

        /// <summary>
        /// Resultado do "DISM /RestoreHealth" pelo código de saída, porque a saída dele vem no idioma
        /// do Windows. Código 0 não separa "não havia dano" de "consertou": fica Repaired, que é o que
        /// importa depois de um reparo.
        /// </summary>
        internal static RepairVerdict ReadRestoreHealth(int code) => code switch
        {
            0 => RepairVerdict.Repaired,
            3010 => RepairVerdict.Repaired, // deu certo; falta reiniciar, e a frase da tela já avisa
            14098 => RepairVerdict.Unrepairable,
            _ => RepairVerdict.Unknown
        };

        public static List<RepairJob> Jobs(WindowsVersion win)
        {
            var list = All(win);
            // O DISM do Windows 7 não conserta a imagem, e a Store como é hoje só existe do 10 em diante.
            if (!win.Is8) list.RemoveAll(j => j.Id == "dism");
            if (!win.Is10) list.RemoveAll(j => j.Id == "loja");
            return list;
        }

        private static List<RepairJob> All(WindowsVersion win) => new()
        {
            new RepairJob
            {
                Id = "sfc", Title = "Arquivos do sistema", Icon = "shield-check",
                Description = "Confere os arquivos do Windows e troca os danificados (SFC). Leva de 5 a 20 minutos.",
                Run = async (report, ct) =>
                {
                    var clock = Stopwatch.StartNew();
                    // O SFC escreve em UTF-16 quando a saída é capturada.
                    var r = await Runner.Run(Tool("sfc.exe"), "/scannow", l => Percent(l, report), ct, Encoding.Unicode);
                    var result = Verdict(r.Output);
                    Remember(new ToolRun { Id = "sfc", Verdict = ReadScannow(result).ToString(), ExitCode = r.ExitCode, Seconds = clock.Elapsed.TotalSeconds, Summary = Trim(result) });
                    if (result.Length == 0) result = r.Ok ? "O Windows não informou o resultado." : $"O SFC parou com o código {r.ExitCode}.";
                    return "Verificação concluída. " + Trim(result);
                }
            },
            new RepairJob
            {
                Id = "dism", Title = "Imagem do Windows", Icon = "package",
                Description = "Baixa da Microsoft as peças que faltam para o Windows se consertar (DISM). Use se o reparo de arquivos não resolver.",
                Run = async (report, ct) =>
                {
                    var clock = Stopwatch.StartNew();
                    var r = await Runner.Run(Tool("Dism.exe"), "/Online /Cleanup-Image /RestoreHealth", l => Percent(l, report), ct, Oem);
                    var done = "Imagem do Windows em ordem." + (r.ExitCode == 3010 ? " Reinicie o PC para concluir." : "");
                    Remember(new ToolRun { Id = "dism", Verdict = ReadRestoreHealth(r.ExitCode).ToString(), ExitCode = r.ExitCode, Seconds = clock.Elapsed.TotalSeconds, Summary = r.ExitCode is 0 or 3010 ? done : "O DISM parou com o código " + r.ExitCode + "." });
                    if (r.ExitCode is not (0 or 3010)) throw new InvalidOperationException("O DISM parou com o código " + r.ExitCode + ". Confira a internet e tente de novo.");
                    return done;
                }
            },
            new RepairJob
            {
                Id = "chkdsk", Title = "Erros no disco C:", Icon = "hard-drive",
                Description = win.Is8 ? "Procura erros sem desligar o PC (CHKDSK). Se precisar corrigir, o Windows faz no próximo reinício." : "Procura erros sem mudar nada no disco (CHKDSK).",
                Run = async (report, ct) =>
                {
                    var drive = Path.GetPathRoot(Runner.System32)!.TrimEnd('\\');
                    if (!win.Is8)
                    {
                        // Sem /scan, o CHKDSK do Windows 7 só lê; com o Windows em uso, pode acusar erros que não existem.
                        var old = await Runner.Run(Tool("chkdsk.exe"), drive, l => Percent(l, report), ct, Oem);
                        return old.ExitCode == 0 ? "Nenhum erro no disco."
                            : $"O CHKDSK terminou com o código {old.ExitCode}: pode haver erros. Para corrigir, rode \"chkdsk {drive} /f\" num terminal de administrador, aceite e reinicie o PC.";
                    }
                    var r = await Runner.Run(Tool("chkdsk.exe"), drive + " /scan", l => Percent(l, report), ct, Oem);
                    return r.ExitCode switch
                    {
                        0 => "Nenhum erro no disco.",
                        1 => "Erros encontrados e corrigidos.",
                        _ => $"O CHKDSK terminou com o código {r.ExitCode}: pode haver erros que o Windows só corrige ao reiniciar. Reinicie e rode de novo; se continuar, use \"chkdsk {drive} /spotfix\" num terminal de administrador."
                    };
                }
            },
            new RepairJob
            {
                Id = "windows-update", Title = "Windows Update travado", Icon = "arrows-clockwise",
                Description = "Para os serviços, guarda a pasta de downloads antiga e começa uma nova.",
                Confirm = "O histórico de atualizações mostrado pelo Windows recomeça do zero. As atualizações já instaladas continuam no PC.",
                Run = (report, ct) => Task.Run(() => ResetWindowsUpdate(report), ct)
            },
            new RepairJob
            {
                Id = "loja", Title = "Microsoft Store não abre", Icon = "storefront", NeedsAdmin = false,
                Description = "Limpa o cache da Store e abre de novo. Seus apps e compras ficam.",
                Run = async (_, ct) => { await Runner.Run(Tool("WSReset.exe"), "", null, ct, timeoutMs: 120_000); return "Cache da Store limpo."; }
            },
            new RepairJob
            {
                Id = "audio", Title = "Sem som", Icon = "speaker-high",
                Description = "Reinicia os serviços de áudio do Windows.",
                Run = (_, ct) => Task.Run(() => { Restart("AudioEndpointBuilder", "Audiosrv"); return "Serviços de áudio reiniciados."; }, ct)
            },
            new RepairJob
            {
                Id = "impressora", Title = "Fila de impressão travada", Icon = "printer",
                Description = "Cancela os documentos presos e reinicia o serviço de impressão.",
                Confirm = "Todos os documentos que estão na fila de impressão serão cancelados.",
                Run = (_, ct) => Task.Run(() =>
                {
                    int n = 0;
                    Restart(new[] { "Spooler" }, () =>
                    {
                        var dir = Path.Combine(Runner.System32, @"spool\PRINTERS");
                        if (Directory.Exists(dir)) foreach (var f in FileWalker.Files(dir, false)) if (FileWalker.Delete(f.Path, f.Attributes)) n++;
                    });
                    return "Fila de impressão limpa" + (n > 0 ? $": {Fmt.Count(n, "arquivo removido", "arquivos removidos")}." : ".");
                }, ct)
            }
        };

        /// <summary>A frase do resultado vem logo depois da última linha de porcentagem; o resto fala do arquivo de registro.</summary>
        internal static string Verdict(string output)
        {
            var lines = output.Replace("\0", "").Split('\n', '\r').Select(l => l.Trim()).ToList();
            var at = lines.FindLastIndex(l => ParsePercent(l) != null);
            return lines.Skip(at + 1).FirstOrDefault(l => l.Length > 0) ?? "";
        }

        private static string Trim(string s) => s.Length > 220 ? s.Substring(0, 220) + "..." : s;

        private static readonly Regex PercentPattern = new(@"(\d{1,3})(?:[.,](\d))?\s*%", RegexOptions.Compiled);

        internal static double? ParsePercent(string line)
        {
            var m = PercentPattern.Match(line.Replace("\0", ""));
            if (!m.Success) return null;
            var v = int.Parse(m.Groups[1].Value) + (m.Groups[2].Success ? int.Parse(m.Groups[2].Value) / 10d : 0);
            return v is >= 0 and <= 100 ? v / 100 : null;
        }

        private static void Percent(string line, Action<double?, string?> report)
        {
            var clean = line.Replace("\0", "").Trim();
            if (clean.Length > 0) report(ParsePercent(clean), clean);
        }

        private static void Restart(params string[] services) => Restart(services, null);

        private static void Restart(string[] services, Action? between)
        {
            foreach (var n in services)
            {
                using var s = new ServiceController(n);
                foreach (var d in s.DependentServices) using (d) if (d.Status == ServiceControllerStatus.Running) { d.Stop(); d.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15)); }
                if (s.Status == ServiceControllerStatus.Running) { s.Stop(); s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15)); }
            }
            try { between?.Invoke(); }
            finally
            {
                foreach (var n in services)
                {
                    using var s = new ServiceController(n);
                    s.Refresh();
                    if (s.Status == ServiceControllerStatus.Running) continue;
                    s.Start();
                    s.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20));
                }
            }
        }

        private static string ResetWindowsUpdate(Action<double?, string?> report)
        {
            var services = new[] { "wuauserv", "bits", "cryptsvc", "msiserver" };
            var stopped = new List<string>();
            foreach (var n in services)
            {
                report(null, "Parando " + n);
                try
                {
                    using var s = new ServiceController(n);
                    if (s.Status != ServiceControllerStatus.Stopped)
                    {
                        s.Stop();
                        s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
                    }
                    if (n != "msiserver") stopped.Add(n);
                }
                catch (Exception ex) { Log.Warn(n + ": " + ex.Message); }
            }
            var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmm");
            var errors = new List<string>();
            try
            {
                foreach (var dir in new[] { Path.Combine(win, "SoftwareDistribution"), Path.Combine(win, @"System32\catroot2") })
                {
                    if (!Directory.Exists(dir)) continue;
                    report(null, "Guardando " + dir);
                    try { Directory.Move(dir, dir + ".cmo-" + stamp); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { errors.Add(Path.GetFileName(dir)); Log.Error("Renomear " + dir, ex); }
                }
            }
            finally
            {
                foreach (var n in stopped)
                    try { using var s = new ServiceController(n); s.Start(); } catch (Exception ex) { Log.Warn(n + ": " + ex.Message); }
            }
            if (errors.Count == 2) throw new InvalidOperationException("As pastas do Windows Update estão em uso. Reinicie o PC e tente de novo antes de abrir outros programas.");
            return "Windows Update reiniciado. Procure atualizações de novo.";
        }
    }

    public sealed class RestorePoint
    {
        public string Name { get; internal set; } = "";
        public DateTime Date { get; internal set; }
        public int Number { get; internal set; }
        internal int Type;
        /// <summary>O que levou o Windows a criar o ponto.</summary>
        public string Reason => Type switch { 0 => "Instalação de programa", 1 => "Remoção de programa", 10 => "Instalação de driver", 12 => "Mudança de configurações", 13 => "Operação cancelada", 18 => "Windows Update", _ => "Ponto do sistema" };
    }

    /// <summary>Pontos de restauração do Windows.</summary>
    public static class RestorePoints
    {
        /// <summary>Cria um ponto. Devolve null se deu certo ou o motivo de não ter dado.</summary>
        public static Task<string?> Create(string name) => Task.Run<string?>(() =>
        {
            const string key = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore";
            const string freq = "SystemRestorePointCreationFrequency";
            var reg = WindowsRegistry.Instance;
            RegValue? old = null;
            bool changed = false;
            try
            {
                var before = List().Select(p => p.Number).DefaultIfEmpty(0).Max();
                // O Windows ignora pedidos com menos de 24 h do último ponto; zera o intervalo só durante a criação.
                old = reg.Get(Hive.LocalMachine, key, freq);
                reg.Set(Hive.LocalMachine, key, freq, RegValue.D(0));
                changed = true;
                using var c = new ManagementClass(new ManagementScope(@"root\default"), new ManagementPath("SystemRestore"), null);
                using var p = c.GetMethodParameters("CreateRestorePoint");
                p["Description"] = name;
                p["RestorePointType"] = 12; // mudança de configurações
                p["EventType"] = 100;
                using var r = c.InvokeMethod("CreateRestorePoint", p, null);
                var code = Convert.ToUInt32(r["ReturnValue"]);
                if (code == 0x422) return "A Proteção do Sistema está desligada neste PC.";
                if (code != 0) return $"O Windows recusou (código {code}).";
                return List().Any(x => x.Number > before) ? null : "O Windows não criou o ponto. Confira se a Proteção do Sistema está ligada para o disco C:.";
            }
            catch (Exception ex)
            {
                Log.Error("Ponto de restauração", ex);
                return ex is UnauthorizedAccessException or ManagementException { ErrorCode: ManagementStatus.AccessDenied }
                    ? "Criar um ponto de restauração precisa de administrador."
                    : "O Windows não conseguiu criar o ponto de restauração.";
            }
            finally
            {
                if (changed)
                    try { if (old == null) reg.DeleteValue(Hive.LocalMachine, key, freq); else reg.Set(Hive.LocalMachine, key, freq, old); } catch { }
            }
        });

        /// <summary>
        /// Ligada ou desligada para o disco do Windows. Nulo quando não deu para saber: sem administrador, o Windows não conta.
        /// </summary>
        public static bool? IsOn(IRegistryStore reg)
        {
            if (Samples.Points != null) return true;
            if (reg.GetInt(Hive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows NT\SystemRestore", "DisableSR") == 1) return false;
            // Zero aqui é "desligada em todos os discos"; a lista de discos protegidos fica no serviço de cópias.
            return reg.GetInt(Hive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore", "RPSessionInterval") is { } v ? v != 0 : null;
        }

        /// <summary>Liga a Proteção do Sistema no disco do Windows, com espaço para alguns pontos.</summary>
        public static async Task<string?> TurnOn()
        {
            var drive = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? @"C:\";
            var r = await Runner.PowerShell($"Enable-ComputerRestore -Drive '{drive}' -ErrorAction Stop; vssadmin resize shadowstorage /for={drive.TrimEnd('\\')} /on={drive.TrimEnd('\\')} /maxsize=5% | Out-Null; exit 0", default, 60_000); // o espaço é um extra: sem ele, a proteção já está ligada
            return r.Ok ? null : Elevation.IsAdmin ? "O Windows recusou ligar a Proteção do Sistema: " + r.Error.Trim() : "Ligar a Proteção do Sistema precisa de administrador.";
        }

        /// <summary>
        /// Prepara a volta para um ponto. Os arquivos do Windows, programas e drivers voltam no próximo reinício, que quem
        /// chamou precisa pedir. Documentos não mudam. Devolve o motivo se o Windows recusar.
        /// </summary>
        public static Task<string?> Restore(int number) => Task.Run<string?>(() =>
        {
            try
            {
                using var c = new ManagementClass(new ManagementScope(@"root\default"), new ManagementPath("SystemRestore"), null);
                using var p = c.GetMethodParameters("Restore");
                p["SequenceNumber"] = number;
                using var r = c.InvokeMethod("Restore", p, null);
                var code = Convert.ToUInt32(r["ReturnValue"]);
                Log.Info($"Voltar ao ponto {number}: código {code}");
                return code == 0 ? null : "O Windows não aceitou voltar para este ponto (código " + Fmt.Code(unchecked((int)code)) + ").";
            }
            catch (Exception ex)
            {
                Log.Error("Voltar a um ponto", ex);
                return ex is UnauthorizedAccessException or ManagementException { ErrorCode: ManagementStatus.AccessDenied } ? "Voltar a um ponto precisa de administrador." : "O Windows não conseguiu voltar para este ponto.";
            }
        });

        [System.Runtime.InteropServices.DllImport("srclient.dll")] private static extern uint SRRemoveRestorePoint(uint number);

        /// <summary>Apaga um ponto de vez. Devolve o motivo se não deu.</summary>
        public static Task<string?> Delete(int number) => Task.Run<string?>(() =>
        {
            try
            {
                var code = SRRemoveRestorePoint((uint)number);
                Log.Info($"Apagar o ponto {number}: código {code}");
                return code switch { 0 => null, 5 => "Apagar um ponto precisa de administrador.", 13 => "Este ponto não existe mais.", _ => $"O Windows recusou apagar o ponto (código {code})." };
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return "Este Windows não tem a restauração do sistema."; }
        });

        public static List<RestorePoint> List() => Samples.Points?.Invoke() ?? Wmi.Query(@"root\default", "SELECT * FROM SystemRestore").Select(r =>
        {
            DateTime d = DateTime.MinValue;
            try { d = ManagementDateTimeConverter.ToDateTime(r.Text("CreationTime")); } catch { }
            return new RestorePoint { Name = r.Text("Description"), Date = d, Number = (int)(r.Num("SequenceNumber") ?? 0), Type = (int)(r.Num("RestorePointType") ?? 0) };
        }).OrderByDescending(p => p.Number).ToList();
    }
}
