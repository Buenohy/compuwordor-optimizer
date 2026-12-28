using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>
    /// O leitor de sensores PawnIO. O Windows não informa a temperatura do processador nem da memória: ela fica em
    /// registradores que só um driver alcança. O PawnIO é gratuito, de código aberto, assinado, e só atende administradores.
    /// </summary>
    internal static class SensorDriver
    {
        public const string Site = "https://pawnio.eu/";
        // Os mesmos endereço e impressão digital que o winget usa (namazso.PawnIO 2.2.0).
        private const string Setup = "https://github.com/namazso/PawnIO.Setup/releases/download/2.2.0/PawnIO_setup.exe";
        private const string Sha256 = "1f519a22e47187f70a1379a48ca604981c4fcf694f4e65b734aaa74a9fba3032";
        private const string Key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO";

        /// <summary>O driver declara suporte do Windows 10 1809 em diante.</summary>
        public static bool Fits(WindowsVersion w) => w.Build >= 17763 && Environment.Is64BitOperatingSystem;
        /// <summary>A biblioteca de sensores conversa com o PawnIO 2 em diante; um mais velho conta como falta, e a instalação o atualiza.</summary>
        public static bool Installed(IRegistryStore reg) => Version.TryParse(reg.GetText(Hive.LocalMachine, Key, "DisplayVersion"), out var v) && v.Major >= 2;

        /// <summary>Baixa do site oficial, confere e instala. Precisa de administrador.</summary>
        /// <summary>
        /// O Install com o monitor de calor em espera e fora da thread da tela: a coreografia é UMA para
        /// todas as telas (página Temperatura e bancada); cada uma só desenha o progresso do seu jeito.
        /// </summary>
        public static async Task<InstallResult> InstallHeld(AppServices s, Action<string, double?> step, CancellationToken ct = default)
        {
            s.Heat.Hold = true;
            try { return await Task.Run(() => Install(s.Registry, step, ct)).ConfigureAwait(false); }
            finally { s.Heat.Hold = false; }
        }

        public static async Task<InstallResult> Install(IRegistryStore reg, Action<string, double?> step, CancellationToken ct = default)
        {
            if (Installed(reg)) return new InstallResult { Ok = true, Message = "Já instalado." };
            var dir = AdminFolder.Create();
            try
            {
                var exe = Path.Combine(dir, "PawnIO_setup.exe");
                step("Baixando o leitor de sensores", null);
                await Web.Download(Setup, exe, Sha256, p => step("Baixando o leitor de sensores", p), ct);
                step("Instalando o leitor de sensores", null);
                var r = await Runner.Run(exe, "-install -silent", null, ct, null, null, 5 * 60_000);
                if (r.ExitCode is not (0 or 3010) || !Installed(reg)) return new InstallResult { Message = $"O leitor de sensores não foi instalado (código {Fmt.Code(r.ExitCode)})." };
                return new InstallResult { Ok = true, Reboot = r.ExitCode == 3010, Message = r.ExitCode == 3010 ? "Leitor instalado. Reinicie o PC para ele começar a funcionar." : "Leitor instalado." };
            }
            finally { AdminFolder.Delete(dir); }
        }

        /// <summary>
        /// Remove o driver pelo desinstalador que ele registrou no Windows (o "Limpar vestígios" da
        /// bancada usa isto). Precisa de administrador; feche o leitor de sensores antes.
        /// </summary>
        public static async Task<InstallResult> Uninstall(IRegistryStore reg, CancellationToken ct = default)
        {
            if (!Installed(reg)) return new InstallResult { Ok = true, Message = "O leitor de sensores já não está instalado." };
            var quiet = reg.GetText(Hive.LocalMachine, Key, "QuietUninstallString");
            var line = quiet is { Length: > 0 } ? quiet : reg.GetText(Hive.LocalMachine, Key, "UninstallString");
            if (line is not { Length: > 0 }) return new InstallResult { Message = "O Windows não registrou o desinstalador do PawnIO. Remova por Aplicativos do Windows." };
            var (exe, args) = SplitCommand(line);
            // Sem o comando silencioso registrado, o pedido de silêncio vai no padrão do instalador dele.
            var r = await Runner.Run(exe, quiet is { Length: > 0 } ? args : (args + " -silent").Trim(), null, ct, null, null, 5 * 60_000);
            if (Installed(reg)) return new InstallResult { Message = $"O PawnIO não saiu (código {Fmt.Code(r.ExitCode)}). Remova por Aplicativos do Windows." };
            return new InstallResult { Ok = true, Reboot = r.ExitCode == 3010, Message = "Leitor de sensores removido." };
        }

        /// <summary>Separa o executável dos argumentos num comando registrado, com ou sem aspas.</summary>
        internal static (string Exe, string Args) SplitCommand(string line)
        {
            line = line.Trim();
            if (line.StartsWith("\"", StringComparison.Ordinal) && line.IndexOf('"', 1) is var end and > 0)
                return (line.Substring(1, end - 1), line.Substring(end + 1).Trim());
            int space = line.IndexOf(' ');
            return space < 0 ? (line, "") : (line.Substring(0, space), line.Substring(space + 1).Trim());
        }
    }

    /// <summary>
    /// Processo auxiliar que lê os sensores com a biblioteca LibreHardwareMonitor. Fica separado do app porque conversa
    /// com o hardware de muitos fabricantes: se algo travar ou falhar, só ele cai. Termina junto com o app.
    /// </summary>
    internal sealed class SensorProcess
    {
        public const string Switch = "--sensores";
        private readonly object _gate = new();
        private Process? _process;
        private string _parts = "";
        private int _failures;
        private DateTime _restUntil = DateTime.MaxValue;
        private List<HeatReading> _latest = new();

        public List<HeatReading> Latest { get { lock (_gate) return _latest.Select(Copy).ToList(); } }
        /// <summary>Já mandou pelo menos uma leitura completa.</summary>
        public bool Answered { get; private set; }

        private static HeatReading Copy(HeatReading r) { var c = HeatReading.Of(r.Kind, r.Key, r.Name); c.Now = r.Now; return c; }

        /// <summary>Garante que o auxiliar está lendo estas partes: "cpu,memoria,gpu".</summary>
        public void Want(string parts)
        {
            lock (_gate)
            {
                _restUntil = DateTime.MaxValue;
                if (_process is { HasExited: false } && _parts == parts) return;
                if (_failures >= 3) return; // já caiu três vezes: este PC não se dá com a leitura
                if (_process is { HasExited: true }) { _failures++; Log.Warn($"Leitor de sensores fechou (código {Fmt.Code(_process.ExitCode)})"); _process = null; if (_failures >= 3) return; }
                End();
                _parts = parts;
                Answered = false;
                var psi = new ProcessStartInfo(AppPaths.Exe, Switch + " " + parts) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
                try
                {
                    var p = _process = Process.Start(psi)!;
                    Task.Run(() => Listen(p));
                }
                catch (Exception ex) { _failures++; Log.Error("Leitor de sensores", ex); }
            }
        }

        private void Listen(Process p)
        {
            var next = new List<HeatReading>();
            try
            {
                while (p.StandardOutput.ReadLine() is { } line)
                {
                    if (line == ".") { lock (_gate) { if (_process == p) { _latest = next; Answered = true; _failures = 0; } } next = new List<HeatReading>(); }
                    else if (Parse(line) is { } r) next.Add(r);
                    else if (line.Length > 0) Log.Info("Sensores: " + line);
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException) { }
        }

        internal static string Format(HeatKind kind, string key, string name, double value) => string.Join("\t", kind, key, name.Replace('\t', ' '), value.ToString("0.#", CultureInfo.InvariantCulture));

        internal static HeatReading? Parse(string line)
        {
            var p = line.Split('\t');
            if (p.Length != 4 || !Enum.TryParse(p[0], out HeatKind kind) || !double.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return null;
            var r = HeatReading.Of(kind, p[1], p[2]);
            r.Now = HeatReading.Sane(v);
            return r;
        }

        /// <summary>Ninguém está olhando: fecha daqui a pouco, a não ser que alguém volte.</summary>
        public void Rest()
        {
            lock (_gate) { if (_process == null) return; _restUntil = DateTime.Now.AddSeconds(20); }
            Task.Delay(21_000).ContinueWith(_ => { lock (_gate) if (DateTime.Now >= _restUntil) End(); });
        }

        public void Stop() { lock (_gate) End(); }

        private void End()
        {
            var p = _process;
            _process = null;
            _latest = new List<HeatReading>();
            if (p == null) return;
            // Fechar a entrada é o pedido para terminar; se ele não sair, encerra.
            Task.Run(() => { try { p.StandardInput.Close(); if (!p.WaitForExit(3000)) p.Kill(); } catch (Exception ex) { Log.Warn("Fechar o leitor de sensores: " + ex.Message); } finally { p.Dispose(); } });
        }

        // ---------- do lado do auxiliar ----------

        /// <summary>Escreve uma linha por peça e um ponto no fim de cada rodada, até o app fechar a entrada.</summary>
        internal static void Serve(string parts)
        {
            AppDomain.CurrentDomain.AssemblyResolve += (_, e) => Embedded(new AssemblyName(e.Name).Name);
            var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            var input = Console.OpenStandardInput();
            new Thread(() => { try { while (input.ReadByte() >= 0) { } } catch (IOException) { } Environment.Exit(0); }) { IsBackground = true }.Start();
            Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
            try { SensorLibrary.Run(parts.Split(','), output.WriteLine); }
            catch (Exception ex) { output.WriteLine("erro: " + ex.GetBaseException().Message); Log.Error("Sensores", ex); }
        }

        private static readonly Dictionary<string, Assembly?> Loaded = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// As bibliotecas de sensores vão dentro do .exe e só este processo as carrega. Cada uma é carregada uma vez só: elas
        /// pedem versões diferentes umas das outras, e duas cópias da mesma não se entenderiam.
        /// </summary>
        internal static Assembly? Embedded(string name)
        {
            lock (Loaded)
            {
                if (Loaded.TryGetValue(name, out var known)) return known;
                using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("sensores/" + name + ".dll");
                if (s == null) return null;
                var b = new byte[s.Length];
                for (int n, at = 0; at < b.Length && (n = s.Read(b, at, b.Length - at)) > 0;) at += n;
                return Loaded[name] = Assembly.Load(b);
            }
        }
    }

    /// <summary>O único trecho que usa a LibreHardwareMonitor. Só é compilado em memória no processo auxiliar.</summary>
    internal static class SensorLibrary
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Run(string[] parts, Action<string> write)
        {
            var pc = new LibreHardwareMonitor.Hardware.Computer { IsCpuEnabled = parts.Contains("cpu"), IsMemoryEnabled = parts.Contains("memoria"), IsGpuEnabled = parts.Contains("gpu") };
            pc.Open();
            var seen = new HashSet<string>(); // os pentes de memória podem aparecer alguns segundos depois
            while (true)
            {
                foreach (var h in pc.Hardware)
                {
                    bool first = seen.Add(h.Identifier.ToString());
                    try { h.Update(); } catch (Exception ex) { if (first) write($"{h.Name}: {ex.Message}"); continue; }
                    var kind = h.HardwareType switch
                    {
                        LibreHardwareMonitor.Hardware.HardwareType.Cpu => HeatKind.Cpu, LibreHardwareMonitor.Hardware.HardwareType.Memory => HeatKind.Memory,
                        LibreHardwareMonitor.Hardware.HardwareType.GpuNvidia or LibreHardwareMonitor.Hardware.HardwareType.GpuAmd or LibreHardwareMonitor.Hardware.HardwareType.GpuIntel => HeatKind.Gpu, _ => (HeatKind?)null
                    };
                    var heat = h.Sensors.Where(s => s.SensorType == LibreHardwareMonitor.Hardware.SensorType.Temperature).Select(s => (s.Name, (double?)s.Value)).ToList();
                    // Ao ver uma peça pela primeira vez, conta os sensores dela: é o que ajuda a entender um PC em que falta leitura.
                    if (first) write($"{h.HardwareType} {h.Name}: " + (heat.Count == 0 ? "nenhum sensor" : string.Join(", ", heat.Select(x => $"{x.Name} {x.Item2:0}"))));
                    if (kind is { } k && Pick(k, heat) is { } value) write(SensorProcess.Format(k, h.Identifier.ToString(), h.Name, value));
                }
                write(".");
                Thread.Sleep(2000);
            }
        }

        /// <summary>De vários sensores, o que representa a peça.</summary>
        internal static double? Pick(HeatKind kind, IEnumerable<(string Name, double? Value)> sensors)
        {
            // Limites e distâncias até o máximo também aparecem como "temperatura", mas não são leituras.
            var real = sensors.Where(s => HeatReading.Sane(s.Value) != null && !s.Name.Has("Distance") && !s.Name.Has("Limit") && !s.Name.Has("Resolution")).ToList();
            string[] best = kind switch
            {
                HeatKind.Cpu => new[] { "CPU Package", "Core (Tctl/Tdie)", "Core (Tdie)", "Core (Tctl)", "Core Max" },
                HeatKind.Gpu => new[] { "GPU Core" },
                _ => new[] { "DIMM #" }
            };
            foreach (var b in best) if (real.FirstOrDefault(s => s.Name.StartsWith(b, StringComparison.OrdinalIgnoreCase)) is { Value: { } v }) return v;
            return real.Count == 0 || kind == HeatKind.Memory ? null : real.Max(s => s.Value);
        }
    }
}
