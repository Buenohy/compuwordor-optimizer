using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    public enum StartupKind { App, Task, Service }

    public enum StartupImpact { Unknown, Low, Medium, High }

    public sealed class StartupItem
    {
        public string Id { get; internal set; } = "";
        public StartupKind Kind { get; internal set; }
        public string Name { get; internal set; } = "";
        public string Company { get; internal set; } = "";
        public string Command { get; internal set; } = "";
        public string? Exe { get; internal set; }
        public string Where { get; internal set; } = "";
        public bool Enabled { get; internal set; }
        public bool NeedsAdmin { get; internal set; }
        /// <summary>O programa que ele abriria não existe mais.</summary>
        public bool Broken { get; internal set; }
        public StartupImpact Impact { get; internal set; }

        internal Hive Hive;
        internal string ApprovedPath = "";
        internal string ValueName = "";
        internal bool IsStoreApp;
        /// <summary>No Windows 7: a chave onde o comando fica quando ligado, ou o caminho do atalho.</summary>
        internal string Origin = "";
        internal string ServiceMode = "";
    }

    /// <summary>
    /// Itens que abrem junto com o Windows. Ligar e desligar usa a mesma marca do Gerenciador de Tarefas
    /// (StartupApproved), então nada é apagado e o Windows enxerga a mesma coisa.
    /// O Windows 7 não conhece essa marca: nele, o item desligado fica guardado à parte, inteiro, até ser ligado de novo.
    /// </summary>
    public sealed class StartupService
    {
        private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string Run32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
        private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
        private const string StoreApps = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData";

        private readonly IRegistryStore _reg;
        private readonly ChangeHistory _history;
        private readonly bool _marks;
        /// <summary>Onde o Windows 7 guarda o que foi desligado: comandos no Registro e atalhos numa pasta.</summary>
        private const string Kept = @"Software\CMOptimizer\InicializacaoDesligada\";
        private static string KeptFolder(bool everyone) => Path.Combine(everyone ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "CMOptimizer") : AppPaths.Data, "inicializacao-desligada");

        public StartupService(IRegistryStore reg, ChangeHistory history, WindowsVersion? windows = null)
        {
            _reg = reg;
            _history = history;
            _marks = (windows ?? WindowsVersion.Current).Is8;
            history.CustomUndo["atalho"] = (file, on) => MoveShortcut(file, false, on == "1");
            history.CustomUndo["atalho-todos"] = (file, on) => MoveShortcut(file, true, on == "1");
            history.CustomUndo["servico"] = (name, mode) => SetServiceMode(name, mode);
            history.CustomUndo["tarefa"] = (path, on) => SetTask(path, on == "1");
        }

        // ---------- aplicativos ----------

        public List<StartupItem> Apps()
        {
            var list = new List<StartupItem>();
            ReadRun(list, Hive.CurrentUser, Run, "Run", "Só para você");
            ReadRun(list, Hive.LocalMachine, Run, "Run", "Para todos os usuários");
            ReadRun(list, Hive.LocalMachine, Run32, "Run32", "Para todos os usuários");
            ReadFolder(list, Hive.CurrentUser, Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Sua pasta Inicializar");
            ReadFolder(list, Hive.LocalMachine, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), "Pasta Inicializar de todos");
            ReadStore(list);
            ApplyImpact(list);
            return list.OrderByDescending(i => i.Enabled).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private void ReadRun(List<StartupItem> list, Hive hive, string path, string approved, string where)
        {
            ReadRun(list, hive, path, path, approved, where);
            if (!_marks) ReadRun(list, hive, Kept + approved, path, approved, where);
        }

        private void ReadRun(List<StartupItem> list, Hive hive, string source, string path, string approved, string where)
        {
            foreach (var name in _reg.ValueNames(hive, source))
            {
                var command = _reg.GetText(hive, source, name);
                if (string.IsNullOrWhiteSpace(command)) continue;
                if (list.Any(i => i.Id == $"{hive}|{path}|{name}")) continue; // o programa se registrou de novo depois de desligado
                var item = FromCommand(command!, name);
                item.Id = $"{hive}|{path}|{name}";
                item.Where = where;
                item.Hive = hive;
                item.ApprovedPath = _marks ? Approved + approved : Kept + approved;
                item.Origin = path;
                item.ValueName = name;
                item.NeedsAdmin = hive == Hive.LocalMachine;
                item.Enabled = _marks ? IsApproved(_reg.Get(hive, item.ApprovedPath, name)) : source == path;
                list.Add(item);
            }
        }

        private void ReadFolder(List<StartupItem> list, Hive hive, string folder, string where)
        {
            ReadFolder(list, hive, folder, folder, where);
            if (!_marks) ReadFolder(list, hive, KeptFolder(hive == Hive.LocalMachine), folder, where);
        }

        private void ReadFolder(List<StartupItem> list, Hive hive, string folder, string origin, string where)
        {
            if (folder.Length == 0 || !Directory.Exists(folder)) return;
            string[] files;
            try { files = Directory.GetFiles(folder); } catch { return; }
            foreach (var f in files)
            {
                var file = Path.GetFileName(f);
                if (file.Same("desktop.ini")) continue;
                var target = file.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? Shortcuts.Target(f) ?? "" : f;
                var item = FromCommand(target.Length > 0 ? "\"" + target + "\"" : "", Path.GetFileNameWithoutExtension(file));
                if (target.Length == 0) { item.Command = f; item.Broken = false; }
                item.Id = $"{hive}|pasta|{file}";
                item.Where = where;
                item.Hive = hive;
                item.ApprovedPath = Approved + "StartupFolder";
                item.Origin = Path.Combine(origin, file);
                item.ValueName = file;
                item.NeedsAdmin = hive == Hive.LocalMachine;
                item.Enabled = _marks ? IsApproved(_reg.Get(hive, item.ApprovedPath, file)) : folder == origin;
                list.Add(item);
            }
        }

        private void ReadStore(List<StartupItem> list)
        {
            foreach (var family in _reg.SubKeys(Hive.CurrentUser, StoreApps))
                foreach (var task in _reg.SubKeys(Hive.CurrentUser, StoreApps + "\\" + family))
                {
                    var path = StoreApps + "\\" + family + "\\" + task;
                    var state = _reg.GetInt(Hive.CurrentUser, path, "State");
                    if (state is null or < 0 or > 4) continue; // as outras subchaves não são de inicialização
                    list.Add(new StartupItem
                    {
                        Id = "loja|" + family + "|" + task, Kind = StartupKind.App, IsStoreApp = true,
                        Name = StoreNames.Friendly(_reg, family), Company = "", Command = family,
                        Where = "App da Microsoft Store", Hive = Hive.CurrentUser, ApprovedPath = path, ValueName = "State",
                        Enabled = state is 2 or 4
                    });
                }
        }

        private static StartupItem FromCommand(string command, string fallback)
        {
            var (exe, _) = CommandLine.Split(command);
            exe = CommandLine.FullPath(exe);
            var item = new StartupItem { Kind = StartupKind.App, Command = command, Name = fallback };
            if (exe.Length == 0) return item;
            item.Exe = exe;
            if (File.Exists(exe))
            {
                try
                {
                    var v = FileVersionInfo.GetVersionInfo(exe);
                    // rundll32, cmd e afins: o nome do Registro explica melhor que "Processo host do Windows".
                    if (!SafePath.Inside(exe, Runner.System32)) item.Name = v.FileDescription.Or(v.ProductName.Or(fallback)).Trim();
                    item.Company = (v.CompanyName ?? "").Trim();
                }
                catch { }
            }
            else item.Broken = Path.IsPathRooted(exe);
            return item;
        }

        /// <summary>Primeiro byte par = ligado, ímpar = desligado. Sem marca = ligado.</summary>
        internal static bool IsApproved(RegValue? v) => v?.Data is not byte[] b || b.Length == 0 || (b[0] & 1) == 0;

        internal static byte[] Mark(bool enabled, DateTime when)
        {
            var b = new byte[12];
            b[0] = (byte)(enabled ? 2 : 3);
            if (!enabled) BitConverter.GetBytes(when.ToFileTimeUtc()).CopyTo(b, 4);
            return b;
        }

        // ---------- ligar e desligar ----------

        public void SetEnabled(StartupItem item, bool on)
        {
            var title = (on ? "Ligado na inicialização: " : "Desligado da inicialização: ") + item.Name;
            _history.Apply("inicializacao:" + item.Id, title, tx =>
            {
                switch (item.Kind)
                {
                    case StartupKind.Service:
                        tx.Custom("servico", item.ValueName, item.ServiceMode, on ? "auto" : "demand", () => SetServiceMode(item.ValueName, on ? "auto" : "demand"));
                        break;
                    case StartupKind.Task:
                        tx.Custom("tarefa", item.ValueName, item.Enabled ? "1" : "0", on ? "1" : "0", () => SetTask(item.ValueName, on));
                        break;
                    default:
                        if (item.IsStoreApp) tx.Set(item.Hive, item.ApprovedPath, "State", RegValue.D(on ? 2 : 1));
                        else if (!_marks) SetClassic(tx, item, on);
                        else tx.Set(item.Hive, item.ApprovedPath, item.ValueName, RegValue.B(Mark(on, DateTime.UtcNow)));
                        break;
                }
            });
            item.Enabled = on;
            if (item.Kind == StartupKind.Service) item.ServiceMode = on ? "auto" : "demand";
        }

        /// <summary>Windows 7: muda o comando de chave, ou o atalho de pasta, sem perder nada.</summary>
        private static void SetClassic(ChangeTransaction tx, StartupItem item, bool on)
        {
            if (item.Id.Contains("|pasta|"))
            {
                bool everyone = item.Hive == Hive.LocalMachine;
                tx.Custom(everyone ? "atalho-todos" : "atalho", item.Origin, on ? "0" : "1", on ? "1" : "0", () => MoveShortcut(item.Origin, everyone, on));
                return;
            }
            var (from, to) = on ? (item.ApprovedPath, item.Origin) : (item.Origin, item.ApprovedPath);
            var command = tx.Registry.Get(item.Hive, from, item.ValueName) ?? throw new InvalidOperationException("Este item não está mais na inicialização. Atualize a lista.");
            tx.Set(item.Hive, to, item.ValueName, command);
            tx.Delete(item.Hive, from, item.ValueName);
        }

        private static void MoveShortcut(string file, bool everyone, bool on)
        {
            var kept = Path.Combine(KeptFolder(everyone), Path.GetFileName(file));
            var (from, to) = on ? (kept, file) : (file, kept);
            if (!File.Exists(from)) { if (File.Exists(to)) return; throw new FileNotFoundException("O atalho não existe mais: " + from); }
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            if (File.Exists(to)) File.Delete(to);
            File.Move(from, to);
        }

        // ---------- tarefas agendadas no logon ----------

        public List<StartupItem> Tasks()
        {
            if (Samples.Tasks != null) return Samples.Tasks();
            var list = new List<StartupItem>();
            var type = Type.GetTypeFromProgID("Schedule.Service") ?? throw new InvalidOperationException("O Agendador de Tarefas não respondeu.");
            dynamic service = Activator.CreateInstance(type);
            try
            {
                service.Connect();
                WalkTasks(service.GetFolder("\\"), list, 0);
            }
            catch (Exception ex) { throw new InvalidOperationException("O Agendador de Tarefas não respondeu.", ex); }
            finally { Marshal.FinalReleaseComObject(service); }
            return list.OrderByDescending(i => i.Enabled).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private static void WalkTasks(dynamic folder, List<StartupItem> list, int depth)
        {
            foreach (dynamic task in folder.GetTasks(1))
            {
                try
                {
                    dynamic def = task.Definition;
                    bool atLogon = false;
                    foreach (dynamic trigger in def.Triggers)
                    {
                        int t = (int)trigger.Type;
                        if (t is 8 or 9) { atLogon = true; break; } // ao ligar o PC ou ao entrar
                    }
                    if (!atLogon) continue;
                    string command = "";
                    foreach (dynamic action in def.Actions)
                        if ((int)action.Type == 0) { command = "\"" + ((string)action.Path).Trim('"') + "\" " + (string)(action.Arguments ?? ""); break; }
                    string path = (string)task.Path;
                    var item = command.Length > 0 ? FromCommand(command, (string)task.Name) : new StartupItem { Name = (string)task.Name };
                    if (item.Company.Length == 0) item.Company = ((string?)def.RegistrationInfo.Author ?? "").Trim();
                    if (item.Company.StartsWith("$(@", StringComparison.Ordinal)) item.Company = "Microsoft";
                    if (item.Name != (string)task.Name) item.Name += $" ({(string)task.Name})";
                    item.Kind = StartupKind.Task;
                    item.Id = "tarefa|" + path;
                    item.ValueName = path;
                    item.Where = path.LastIndexOf('\\') > 0 ? path.Substring(0, path.LastIndexOf('\\')) : "Agendador de Tarefas";
                    item.Enabled = (bool)task.Enabled;
                    item.NeedsAdmin = true;
                    list.Add(item);
                }
                catch (Exception ex) { Log.Warn("Tarefa ignorada: " + ex.Message); }
            }
            if (depth > 6) return;
            foreach (dynamic sub in folder.GetFolders(0))
            {
                string p = (string)sub.Path;
                if (p.Same(@"\Microsoft\Windows")) continue; // manutenção do próprio Windows
                WalkTasks(sub, list, depth + 1);
            }
        }

        private static void SetTask(string path, bool on)
        {
            var type = Type.GetTypeFromProgID("Schedule.Service") ?? throw new InvalidOperationException("O Agendador de Tarefas não respondeu.");
            dynamic service = Activator.CreateInstance(type);
            try
            {
                service.Connect();
                var cut = path.LastIndexOf('\\');
                dynamic folder = service.GetFolder(cut <= 0 ? "\\" : path.Substring(0, cut));
                folder.GetTask(path.Substring(cut + 1)).Enabled = on;
            }
            finally { Marshal.FinalReleaseComObject(service); }
        }

        // ---------- serviços de terceiros ----------

        public List<StartupItem> Services()
        {
            const string root = @"SYSTEM\CurrentControlSet\Services";
            var list = new List<StartupItem>();
            var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            foreach (var name in _reg.SubKeys(Hive.LocalMachine, root))
            {
                var key = root + "\\" + name;
                if (_reg.GetInt(Hive.LocalMachine, key, "Type") is not int type || (type & 0x30) == 0) continue; // só serviços comuns, sem drivers
                var start = _reg.GetInt(Hive.LocalMachine, key, "Start");
                var mark = _history.ForSource("inicializacao:servico|" + name) != null;
                if (start != 2 && !mark) continue; // automáticos, mais os que o CMOptimizer já passou para manual
                var image = _reg.GetText(Hive.LocalMachine, key, "ImagePath") ?? "";
                if (image.StartsWith(@"\??\", StringComparison.Ordinal)) image = image.Substring(4);
                var (exe, _) = CommandLine.Split(image);
                exe = CommandLine.FullPath(exe);
                if (exe.Length == 0 || SafePath.Inside(exe, win)) continue;
                var company = "";
                try { if (File.Exists(exe)) company = (FileVersionInfo.GetVersionInfo(exe).CompanyName ?? "").Trim(); } catch { }
                if (company.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase)) continue;
                var display = _reg.GetText(Hive.LocalMachine, key, "DisplayName") ?? name;
                var delayed = _reg.GetInt(Hive.LocalMachine, key, "DelayedAutostart") == 1;
                list.Add(new StartupItem
                {
                    Id = "servico|" + name, Kind = StartupKind.Service, Name = StoreNames.Indirect(display) ?? name, Company = company,
                    Command = image, Exe = exe, ValueName = name, NeedsAdmin = true, Enabled = start == 2,
                    Where = start == 2 ? delayed ? "Automático, com atraso" : "Automático" : "Manual",
                    ServiceMode = start == 2 ? delayed ? "delayed-auto" : "auto" : start == 4 ? "disabled" : "demand",
                    Broken = !File.Exists(exe)
                });
            }
            return list.OrderByDescending(i => i.Enabled).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private static void SetServiceMode(string name, string mode)
        {
            var r = Runner.Run(Path.Combine(Runner.System32, "sc.exe"), $"config \"{name}\" start= {mode}", timeoutMs: 20000).GetAwaiter().GetResult();
            if (!r.Ok) throw new InvalidOperationException($"O Windows recusou a mudança no serviço {name}: {(r.Output + r.Error).Trim()}");
        }

        // ---------- impacto medido pelo Windows ----------

        /// <summary>
        /// Lê a medição que o próprio Windows faz a cada logon (a mesma do Gerenciador de Tarefas).
        /// Só administradores conseguem abrir esses arquivos.
        /// </summary>
        private static void ApplyImpact(List<StartupItem> list)
        {
            if (!Elevation.IsAdmin) return;
            try
            {
                var dir = new DirectoryInfo(Path.Combine(Runner.System32, @"WDI\LogFiles\StartupInfo"));
                if (!dir.Exists) return;
                var sid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value ?? "";
                var file = dir.GetFiles(sid + "*_StartupInfo*.xml").Concat(dir.GetFiles("*StartupInfo*.xml"))
                    .OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
                if (file == null) return;
                var use = new Dictionary<string, (long Cpu, long Disk)>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in XDocument.Parse(File.ReadAllText(file.FullName, Encoding.Unicode).TrimStart('\uFEFF')).Descendants("Process"))
                {
                    var exe = Path.GetFileName((string?)p.Attribute("Name") ?? "");
                    long.TryParse((string?)p.Element("CpuUsage"), out var cpu);
                    long.TryParse((string?)p.Element("DiskUsage"), out var disk);
                    use.TryGetValue(exe, out var old);
                    use[exe] = (old.Cpu + cpu, old.Disk + disk);
                }
                foreach (var i in list.Where(i => i.Exe != null))
                    if (use.TryGetValue(Path.GetFileName(i.Exe), out var u)) i.Impact = Classify(u.Cpu, u.Disk);
            }
            catch (Exception ex) { Log.Warn("Impacto na inicialização: " + ex.Message); }
        }

        /// <summary>Limites do Windows: alto acima de 1 s de CPU ou 3 MB de disco; baixo até 300 ms e 300 KB.</summary>
        internal static StartupImpact Classify(long cpuMicroseconds, long diskBytes)
        {
            if (cpuMicroseconds > 1_000_000 || diskBytes > 3L * 1024 * 1024) return StartupImpact.High;
            if (cpuMicroseconds > 300_000 || diskBytes > 300L * 1024) return StartupImpact.Medium;
            return StartupImpact.Low;
        }
    }

    /// <summary>Nomes amigáveis de apps da Microsoft Store e de textos do tipo "@arquivo,-123".</summary>
    public static class StoreNames
    {
        private const string Repository = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";
        private static Dictionary<string, string>? _byFamily;

        public static string Friendly(IRegistryStore reg, string family)
        {
            _byFamily ??= Load(reg);
            if (_byFamily.TryGetValue(family, out var name)) return name;
            // Microsoft.WindowsTerminal_8wekyb3d8bbwe -> WindowsTerminal
            var n = family.Split('_')[0];
            var dot = n.LastIndexOf('.');
            return dot > 0 && dot < n.Length - 1 ? n.Substring(dot + 1) : n;
        }

        public static void Reset() => _byFamily = null;

        private static Dictionary<string, string> Load(IRegistryStore reg)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var full in reg.SubKeys(Hive.CurrentUser, Repository))
            {
                var parts = full.Split('_');
                if (parts.Length < 5) continue;
                var name = Indirect(reg.GetText(Hive.CurrentUser, Repository + "\\" + full, "DisplayName"));
                if (!string.IsNullOrWhiteSpace(name) && !name!.StartsWith("ms-resource", StringComparison.OrdinalIgnoreCase))
                    map[parts[0] + "_" + parts[parts.Length - 1]] = name;
            }
            return map;
        }

        public static string? Indirect(string? text)
        {
            if (string.IsNullOrEmpty(text) || text![0] != '@') return text;
            try
            {
                var sb = new StringBuilder(1024);
                return Native.SHLoadIndirectString(text, sb, (uint)sb.Capacity, IntPtr.Zero) == 0 ? sb.ToString() : null;
            }
            catch { return null; }
        }
    }
}
