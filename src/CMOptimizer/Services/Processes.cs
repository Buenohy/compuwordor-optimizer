using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    public sealed class ProcInfo
    {
        public int Pid { get; internal set; }
        public int ParentPid { get; internal set; }
        public int Session { get; internal set; }
        public string Name { get; internal set; } = "";
        public string? Path { get; internal set; }
        /// <summary>Memória particular em uso, a mesma coluna "Memória" do Gerenciador de Tarefas.</summary>
        public long Memory { get; internal set; }
        public long WorkingSet { get; internal set; }
        internal long CpuTicks;
        internal long Created;
        public double Cpu { get; internal set; }
        public bool HasWindow { get; internal set; }
    }

    public enum ProcKind { App, Background, Windows }

    /// <summary>Um programa, somando todos os processos dele.</summary>
    public sealed class ProcGroup
    {
        public string Key { get; internal set; } = "";
        public string Title { get; internal set; } = "";
        public string Company { get; internal set; } = "";
        public string? Path { get; internal set; }
        public ProcKind Kind { get; internal set; }
        public List<ProcInfo> Items { get; } = new();
        public double Cpu => Items.Sum(i => i.Cpu);
        public long Memory => Items.Sum(i => i.Memory);
        /// <summary>O que acontece se encerrar, quando o app é conhecido.</summary>
        public string? Hint { get; internal set; }
        public bool Protected { get; internal set; }
    }

    public static class ProcessService
    {
        // Encerrar qualquer um destes derruba a sessão, a segurança ou o próprio Windows.
        private static readonly HashSet<string> Critical = new(StringComparer.OrdinalIgnoreCase)
        {
            "System", "Idle", "Registry", "Memory Compression", "Secure System", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "LsaIso", "lsm",
            "svchost", "fontdrvhost", "dwm", "sihost", "taskhostw", "ctfmon", "RuntimeBroker", "SearchHost", "SearchIndexer", "StartMenuExperienceHost",
            "ShellExperienceHost", "ShellHost", "TextInputHost", "ApplicationFrameHost", "SystemSettingsBroker", "UserOOBEBroker", "backgroundTaskHost",
            "SecurityHealthService", "SecurityHealthSystray", "MsMpEng", "MpDefenderCoreService", "NisSrv", "audiodg", "spoolsv", "WmiPrvSE", "dllhost", "conhost",
            "WUDFHost", "vmmem", "vmmemWSL", "vmcompute", "vmwp", "dasHost", "TrustedInstaller", "TiWorker", "explorer", "NVDisplay.Container", "atiesrxx", "atieclxx",
            "igfxCUIService", "igfxEM", "AggregatorHost", "MoUsoCoreWorker", "SgrmBroker", "wlanext", "CompPkgSrv", "LockApp", "CrossDeviceResume", "WerFault"
        };

        // Apps comuns que ficam em segundo plano e podem ser encerrados sem prejuízo ao sistema.
        private static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
        {
            ["OneDrive"] = "A sincronização para até você abrir o OneDrive de novo.",
            ["ms-teams"] = "Você deixa de receber mensagens e chamadas do Teams.",
            ["Teams"] = "Você deixa de receber mensagens e chamadas do Teams.",
            ["Discord"] = "Você deixa de receber mensagens e chamadas do Discord.",
            ["Spotify"] = "A música para.",
            ["steam"] = "Downloads e jogos abertos pela Steam param.",
            ["steamwebhelper"] = "É parte da Steam: feche a Steam inteira.",
            ["EpicGamesLauncher"] = "Downloads da Epic param.",
            ["EpicWebHelper"] = "É parte da Epic Games.",
            ["Battle.net"] = "Downloads da Battle.net param.",
            ["EADesktop"] = "Downloads da EA param.",
            ["EABackgroundService"] = "Serviço da EA; volta quando você abre um jogo dela.",
            ["upc"] = "Downloads da Ubisoft param.",
            ["RiotClientServices"] = "Feche antes os jogos da Riot.",
            ["GalaxyClient"] = "Downloads da GOG param.",
            ["PhoneExperienceHost"] = "Vincular ao Celular deixa de avisar.",
            ["Widgets"] = "O painel de widgets reabre quando você clicar nele.",
            ["WidgetService"] = "O painel de widgets reabre quando você clicar nele.",
            ["GameBar"] = "A Game Bar reabre com Win + G.",
            ["GameBarFTServer"] = "Parte da Game Bar.",
            ["Copilot"] = "O Copilot reabre quando você chamar.",
            ["msedge"] = "Fecha todas as janelas do Edge.",
            ["chrome"] = "Fecha todas as janelas do Chrome.",
            ["Creative Cloud"] = "As atualizações da Adobe param.",
            ["CCXProcess"] = "Parte da Creative Cloud.",
            ["CCLibrary"] = "Parte da Creative Cloud.",
            ["AdobeIPCBroker"] = "Parte da Creative Cloud.",
            ["AdobeUpdateService"] = "As atualizações da Adobe param.",
            ["AdobeCollabSync"] = "Sincronização do Acrobat.",
            ["GoogleUpdater"] = "Atualizador do Google; volta sozinho.",
            ["GoogleCrashHandler"] = "Envio de erros do Google.",
            ["GoogleCrashHandler64"] = "Envio de erros do Google.",
            ["GoogleDriveFS"] = "A sincronização do Google Drive para.",
            ["Dropbox"] = "A sincronização do Dropbox para.",
            ["MicrosoftEdgeUpdate"] = "Atualizador do Edge; volta sozinho.",
            ["jusched"] = "Atualizador do Java.",
            ["iTunesHelper"] = "Detecta iPhone conectado; volta com o iTunes.",
            ["Skype"] = "Você deixa de receber mensagens do Skype.",
            ["Zoom"] = "Reuniões abertas são encerradas.",
            ["Slack"] = "Você deixa de receber mensagens do Slack.",
            ["WhatsApp"] = "Você deixa de receber mensagens no PC.",
            ["Telegram"] = "Você deixa de receber mensagens no PC.",
            ["CCleaner64"] = "O monitoramento do CCleaner para.",
            ["MSPCManager"] = "Fecha o Microsoft PC Manager.",
            ["ollama"] = "Modelos do Ollama deixam de responder.",
            ["ollama app"] = "Modelos do Ollama deixam de responder.",
            ["Docker Desktop"] = "Os contêineres param.",
            ["XboxPcApp"] = "Downloads do app Xbox continuam pela Store.",
            ["Cortana"] = "A Cortana reabre quando você chamar."
        };

        public static bool IsCritical(string name) => Critical.Contains(name) || Critical.Contains(TrimExe(name));

        private static string TrimExe(string n) => n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? n.Substring(0, n.Length - 4) : n;

        private static readonly ConcurrentDictionary<string, (string Title, string Company)> Info = new(StringComparer.OrdinalIgnoreCase);
        private static Dictionary<int, (long Cpu, long Created)> _last = new();
        private static long _lastTime;
        private static readonly object Gate = new();
        private static readonly string Win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        /// <summary>Lista os processos. O uso de CPU é a média desde a chamada anterior.</summary>
        public static List<ProcInfo> Snapshot()
        {
            lock (Gate)
            {
                var list = Query();
                var now = Stopwatch.GetTimestamp();
                var elapsed = _lastTime == 0 ? 0 : (now - _lastTime) * 10_000_000d / Stopwatch.Frequency;
                var next = new Dictionary<int, (long, long)>(list.Count);
                foreach (var p in list)
                {
                    if (elapsed > 0 && _last.TryGetValue(p.Pid, out var prev) && prev.Created == p.Created)
                        p.Cpu = ((p.CpuTicks - prev.Cpu) / elapsed / Environment.ProcessorCount * 100).Clamp(0, 100);
                    next[p.Pid] = (p.CpuTicks, p.Created);
                }
                _last = next;
                _lastTime = now;

                var windows = WindowOwners();
                foreach (var p in list) p.HasWindow = windows.Contains(p.Pid);
                return list;
            }
        }

        /// <summary>A lista crua, sem calcular o uso de CPU nem procurar janelas.</summary>
        internal static List<ProcInfo> Raw(bool paths) => Query(paths);

        private static List<ProcInfo> Query(bool paths = true)
        {
            int size = 1 << 20;
            for (int attempt = 0; attempt < 8; attempt++)
            {
                var buf = Marshal.AllocHGlobal(size);
                try
                {
                    var status = Native.NtQuerySystemInformation(5, buf, size, out var needed);
                    if (status == unchecked((int)0xC0000004)) { size = Math.Max(size * 2, needed + 65536); continue; }
                    if (status != 0) throw new Win32Exception("NtQuerySystemInformation: 0x" + status.ToString("X"));
                    var list = new List<ProcInfo>(256);
                    var at = buf;
                    while (true)
                    {
                        var s = (Native.SYSTEM_PROCESS_INFORMATION)Marshal.PtrToStructure(at, typeof(Native.SYSTEM_PROCESS_INFORMATION));
                        var pid = (int)s.UniqueProcessId.ToInt64();
                        if (pid != 0)
                        {
                            var name = s.ImageName.Buffer == IntPtr.Zero ? "System" : Marshal.PtrToStringUni(s.ImageName.Buffer, s.ImageName.Length / 2);
                            long ws = (long)s.WorkingSetSize.ToUInt64(), own = (long)s.PrivatePageCount.ToUInt64();
                            list.Add(new ProcInfo
                            {
                                Pid = pid,
                                ParentPid = (int)s.InheritedFromUniqueProcessId.ToInt64(),
                                Session = (int)s.SessionId,
                                Name = TrimExe(name),
                                WorkingSet = ws,
                                Memory = s.WorkingSetPrivateSize > 0 ? s.WorkingSetPrivateSize : own > 0 ? Math.Min(ws, own) : ws,
                                CpuTicks = s.UserTime + s.KernelTime,
                                Created = s.CreateTime,
                                Path = paths ? PathOf(pid) : null
                            });
                        }
                        if (s.NextEntryOffset == 0) break;
                        at = IntPtr.Add(at, (int)s.NextEntryOffset);
                    }
                    return list;
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            throw new Win32Exception("Não deu para listar os processos.");
        }

        /// <summary>Caminhos dos programas abertos agora.</summary>
        internal static List<string> RunningPaths() => Query().Where(p => p.Path != null).Select(p => p.Path!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        internal static string? PathOf(int pid)
        {
            var h = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                uint n = 1024;
                var sb = new StringBuilder((int)n);
                return Native.QueryFullProcessImageName(h, 0, sb, ref n) ? sb.ToString() : null;
            }
            finally { Native.CloseHandle(h); }
        }

        private static HashSet<int> WindowOwners()
        {
            var set = new HashSet<int>();
            Native.EnumWindows((h, _) =>
            {
                if (IsAppWindow(h)) { Native.GetWindowThreadProcessId(h, out var pid); set.Add(pid); }
                return true;
            }, IntPtr.Zero);
            return set;
        }

        private static bool IsAppWindow(IntPtr h)
        {
            if (!Native.IsWindowVisible(h) || Native.GetWindowTextLength(h) == 0) return false;
            var ex = Native.GetWindowLong(h, -20);
            if ((ex & 0x80) != 0) return false; // janela de ferramenta
            if (Native.GetWindow(h, 4) != IntPtr.Zero && (ex & 0x40000) == 0) return false; // tem dono
            try { if (Native.DwmGetWindowAttribute(h, 14, out var cloaked, 4) == 0 && cloaked != 0) return false; } catch { }
            return true;
        }

        /// <summary>Os programas abertos agora, já somados.</summary>
        public static List<ProcGroup> Read() => Samples.Processes?.Invoke() ?? Groups(Snapshot());

        public static List<ProcGroup> Groups(List<ProcInfo> list)
        {
            var map = new Dictionary<string, ProcGroup>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in list)
            {
                var key = p.Path ?? p.Name;
                if (!map.TryGetValue(key, out var g))
                {
                    var info = Describe(p.Path, p.Name);
                    g = new ProcGroup { Key = key, Path = p.Path, Title = info.Title, Company = info.Company };
                    g.Hint = Known.Find(p.Name);
                    map[key] = g;
                }
                g.Items.Add(p);
            }
            foreach (var g in map.Values)
            {
                var first = g.Items[0];
                bool critical = IsCritical(first.Name);
                bool inWindows = g.Path == null || SafePath.Inside(g.Path, Win);
                g.Protected = critical || g.Items.Any(i => i.Pid == Self || i.Pid <= 4) || (g.Path == null && !Known.ContainsKey(first.Name));
                g.Kind = critical || (inWindows && !g.Items.Any(i => i.HasWindow)) ? ProcKind.Windows
                    : g.Items.Any(i => i.HasWindow) ? ProcKind.App : ProcKind.Background;
            }
            return map.Values.ToList();
        }

        private static readonly int Self = Process.GetCurrentProcess().Id;

        private static (string Title, string Company) Describe(string? path, string name)
        {
            if (path == null) return (name, "");
            return Info.GetOrAdd(path, p =>
            {
                try
                {
                    var v = FileVersionInfo.GetVersionInfo(p);
                    return (v.FileDescription.Or(v.ProductName.Or(name)).Trim(), (v.CompanyName ?? "").Trim());
                }
                catch { return (name, ""); }
            });
        }

        /// <summary>
        /// Encerra um programa. Quem tem janela recebe primeiro um pedido para fechar, com tempo de salvar;
        /// só quem não responde é encerrado à força.
        /// </summary>
        public static List<string> End(ProcGroup g, bool force, int waitMs = 4000)
        {
            var errors = new List<string>();
            if (g.Protected) { errors.Add($"{g.Title} faz parte do Windows e não pode ser encerrado."); return errors; }

            if (!force && g.Items.Any(i => i.HasWindow))
            {
                var pids = new HashSet<int>(g.Items.Select(i => i.Pid));
                Native.EnumWindows((h, _) =>
                {
                    if (IsAppWindow(h)) { Native.GetWindowThreadProcessId(h, out var pid); if (pids.Contains(pid)) Native.PostMessage(h, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero); }
                    return true;
                }, IntPtr.Zero);
                var clock = Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < waitMs && g.Items.Any(i => i.HasWindow && Alive(i))) Thread.Sleep(120);
                if (g.Items.Any(i => i.HasWindow && Alive(i)))
                {
                    errors.Add($"{g.Title} não fechou. Pode haver algo para salvar na janela dele.");
                    return errors;
                }
            }

            foreach (var p in g.Items)
            {
                if (!Alive(p)) continue;
                var h = Native.OpenProcess(Native.PROCESS_TERMINATE | Native.PROCESS_QUERY_LIMITED_INFORMATION, false, p.Pid);
                if (h == IntPtr.Zero)
                {
                    var code = Marshal.GetLastWin32Error();
                    if (code == 87) continue; // já terminou
                    errors.Add(code == 5
                        ? Elevation.IsAdmin ? $"O Windows não deixa encerrar {g.Title}." : $"Encerrar {g.Title} precisa de administrador."
                        : $"{g.Title}: {new Win32Exception(code).Message}");
                    break;
                }
                try
                {
                    // Última trava: o próprio Windows diz se o processo é vital.
                    if (IsVital(h)) { errors.Add($"{g.Title} é vital para o Windows."); break; }
                    if (!Native.TerminateProcess(h, 1)) errors.Add($"{g.Title}: {new Win32Exception(Marshal.GetLastWin32Error()).Message}");
                }
                finally { Native.CloseHandle(h); }
            }
            Log.Info($"Encerrar {g.Title} ({g.Items.Count} processos): {(errors.Count == 0 ? "ok" : string.Join("; ", errors))}");
            return errors;
        }

        private static bool IsVital(IntPtr process)
        {
            try { return Native.IsProcessCritical(process, out var critical) && critical; }
            catch (EntryPointNotFoundException) { return false; } // anterior ao Windows 8.1
        }

        private static bool Alive(ProcInfo p)
        {
            try
            {
                using var x = Process.GetProcessById(p.Pid);
                return !x.HasExited && x.ProcessName.Same(p.Name);
            }
            catch { return false; }
        }

        /// <summary>Nome do programa que está na frente (sem .exe), ou nulo.</summary>
        internal static string? FrontName()
        {
            static string? NameOf(int id)
            {
                if (id == 0) return null;
                try { using var p = Process.GetProcessById(id); return p.ProcessName; }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return null; }
            }
            var window = Native.GetForegroundWindow();
            Native.GetWindowThreadProcessId(window, out var pid);
            var name = NameOf(pid);
            if (!name.Same("ApplicationFrameHost")) return name;
            // Os apps da Store aparecem dentro de uma moldura do Windows: o dono de verdade é o da janela de dentro.
            int inner = 0;
            Native.EnumChildWindows(window, (h, _) => { Native.GetWindowThreadProcessId(h, out var id); if (id == pid) return true; inner = id; return false; }, IntPtr.Zero);
            return NameOf(inner) ?? name;
        }

        /// <summary>O programa que mais usa memória, fora os do Windows.</summary>
        internal static (string Title, long Bytes)? Heaviest()
        {
            var g = Groups(Query()).Where(x => x.Kind != ProcKind.Windows && !x.Protected).OrderByDescending(x => x.Memory).FirstOrDefault();
            return g == null ? null : (g.Title, g.Memory);
        }

        internal static string TitleOf(int pid)
        {
            var path = PathOf(pid);
            return Describe(path, path == null ? "Um programa" : TrimExe(Path.GetFileName(path))).Title;
        }

        internal static uint GetPriority(int pid)
        {
            var h = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return 0;
            try { return Native.GetPriorityClass(h); } finally { Native.CloseHandle(h); }
        }

        internal static bool SetPriority(int pid, Priority priority)
        {
            var h = Native.OpenProcess(Native.PROCESS_SET_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return false;
            try { return Native.SetPriorityClass(h, (uint)priority); } finally { Native.CloseHandle(h); }
        }

        /// <summary>
        /// Segura um processo durante um jogo: prioridade um degrau abaixo e núcleos econômicos. Só mexe em quem está na
        /// prioridade normal, e ao voltar só em quem continua como ficou.
        /// </summary>
        internal static bool SetGentle(int pid, bool on)
        {
            if (GetPriority(pid) != (uint)(on ? Priority.Normal : Priority.BelowNormal)) return false;
            var h = Native.OpenProcess(Native.PROCESS_SET_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return false;
            try
            {
                if (!Native.SetPriorityClass(h, (uint)(on ? Priority.BelowNormal : Priority.Normal))) return false;
                // Na volta, quem decide de novo é o Windows (máscara zero), e não "nunca economizar".
                var st = new Native.PROCESS_POWER_THROTTLING_STATE { Version = 1, ControlMask = on ? 1u : 0u, StateMask = on ? 1u : 0u };
                try { Native.SetProcessInformation(h, 4, ref st, 12); } catch (EntryPointNotFoundException) { } // Windows 7
                return true;
            }
            finally { Native.CloseHandle(h); }
        }

        /// <summary>O programa da janela da frente: número e caminho.</summary>
        internal static (int Pid, string? Path) Front()
        {
            Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out var pid);
            return (pid, pid == 0 ? null : PathOf(pid));
        }

        public enum Priority : uint { Low = 0x40, BelowNormal = 0x4000, Normal = 0x20, AboveNormal = 0x8000, High = 0x80 }

        public static int SetPriority(ProcGroup g, Priority priority)
        {
            int ok = 0;
            foreach (var p in g.Items)
            {
                var h = Native.OpenProcess(Native.PROCESS_SET_INFORMATION, false, p.Pid);
                if (h == IntPtr.Zero) continue;
                try { if (Native.SetPriorityClass(h, (uint)priority)) ok++; } finally { Native.CloseHandle(h); }
            }
            return ok;
        }

        /// <summary>Modo de eficiência: o Windows roda o app nos núcleos econômicos e com prioridade baixa.</summary>
        public static int SetEfficiency(ProcGroup g, bool on)
        {
            int ok = 0;
            foreach (var p in g.Items)
            {
                var h = Native.OpenProcess(Native.PROCESS_SET_INFORMATION, false, p.Pid);
                if (h == IntPtr.Zero) continue;
                try
                {
                    var st = new Native.PROCESS_POWER_THROTTLING_STATE { Version = 1, ControlMask = 1, StateMask = on ? 1u : 0u };
                    if (Native.SetProcessInformation(h, 4, ref st, 12)) ok++;
                    Native.SetPriorityClass(h, (uint)(on ? Priority.Low : Priority.Normal));
                }
                catch (EntryPointNotFoundException) { }
                finally { Native.CloseHandle(h); }
            }
            return ok;
        }
    }
}
