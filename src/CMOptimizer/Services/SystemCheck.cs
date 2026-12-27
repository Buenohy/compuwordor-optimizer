using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>
    /// O que o DISM ou o SFC disseram, num valor que programa lê: a bancada manda isso ao GLPI,
    /// enquanto o Level continua sendo a cor para a tela.
    /// </summary>
    public enum RepairVerdict
    {
        NotRun,
        /// <summary>Nenhum dano.</summary>
        Healthy,
        /// <summary>Há danos e o Windows consegue (ou conseguiria) se consertar.</summary>
        Repairable,
        /// <summary>Havia danos e o reparo os corrigiu.</summary>
        Repaired,
        /// <summary>Danos que as ferramentas não corrigem: o caminho é reinstalar por cima.</summary>
        Unrepairable,
        /// <summary>Há um reparo esperando o PC reiniciar.</summary>
        PendingReboot,
        Unknown
    }

    /// <summary>O que uma verificação encontrou. Fica guardado para a pessoa ver de novo depois.</summary>
    public sealed class CheckOutcome
    {
        public string Id { get; set; } = "";
        public string Level { get; set; } = nameof(Services.Level.Unknown);
        public string Text { get; set; } = "";
        public string When { get; set; } = "";
        /// <summary>O que a ferramenta da Microsoft escreveu, sem as linhas de porcentagem.</summary>
        public string Output { get; set; } = "";
        public List<string> Files { get; set; } = new();
        /// <summary>Resultado em valor de programa (ver <see cref="RepairVerdict"/>).</summary>
        public string Verdict { get; set; } = nameof(RepairVerdict.Unknown);
        public int ExitCode { get; set; }
        public double Seconds { get; set; }

        public Level Value => (Level)Enum.Parse(typeof(Level), Level);
        public RepairVerdict VerdictValue => Enum.TryParse<RepairVerdict>(Verdict, out var v) ? v : RepairVerdict.Unknown;
        public DateTime Date => DateTime.TryParse(When, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d.ToLocalTime() : DateTime.MinValue;

        internal static CheckOutcome Of(Level level, string text, RepairVerdict verdict = RepairVerdict.Unknown) =>
            new() { Level = level.ToString(), Text = text, Verdict = verdict.ToString() };
    }

    public sealed class SystemCheck
    {
        public string Id { get; internal set; } = "";
        public string Title { get; internal set; } = "";
        public string Description { get; internal set; } = "";
        /// <summary>O comando de verdade, para quem quiser repetir num terminal.</summary>
        public string Command { get; internal set; } = "";
        public string Icon { get; internal set; } = "shield-check";
        internal Func<Action<double?, string?>, CancellationToken, Task<CheckOutcome>> Run = (_, _) => Task.FromResult(new CheckOutcome());
    }

    /// <summary>
    /// DISM e SFC nos modos que só olham. Nada é corrigido nem baixado: serve para saber se o Windows
    /// precisa de reparo antes de mexer nele.
    /// </summary>
    public static class SystemChecks
    {
        private static string Tool(string n) => Path.Combine(Runner.System32, n);

        /// <summary>As opções do DISM que só verificam existem do Windows 8 em diante; no 7, fica o SFC.</summary>
        public static readonly SystemCheck[] All = For(WindowsVersion.Current);

        internal static SystemCheck[] For(WindowsVersion win) => Every().Where(c => win.Is8 || c.Id == "sfc").ToArray();

        private static SystemCheck[] Every() => new SystemCheck[]
        {
            new()
            {
                Id = "dism-rapido", Title = "DISM, verificação rápida", Icon = "lightning", Command = "Dism /English /Online /Cleanup-Image /CheckHealth",
                Description = "Diz se o Windows já marcou algum dano nele mesmo. Leva segundos.",
                Run = (report, ct) => Dism("/CheckHealth", report, ct)
            },
            new()
            {
                Id = "dism-completo", Title = "DISM, verificação completa", Icon = "package", Command = "Dism /English /Online /Cleanup-Image /ScanHealth",
                Description = "Examina todos os componentes do Windows à procura de danos. Leva de 5 a 30 minutos.",
                Run = (report, ct) => Dism("/ScanHealth", report, ct)
            },
            new()
            {
                Id = "sfc", Title = "SFC, arquivos do sistema", Icon = "files", Command = "sfc /verifyonly",
                Description = "Compara os arquivos protegidos do Windows com os originais. Leva de 5 a 20 minutos.",
                Run = Sfc
            }
        };

        // ---------- DISM ----------

        private static async Task<CheckOutcome> Dism(string mode, Action<double?, string?> report, CancellationToken ct)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            // Com /English a resposta tem o mesmo texto em qualquer idioma do Windows, e dá para ler sem errar.
            var r = await Runner.Run(Tool("Dism.exe"), "/English /Online /Cleanup-Image " + mode, l => report(RepairService.ParsePercent(l), l), ct, Encoding.GetEncoding(CultureInfo.InstalledUICulture.TextInfo.OEMCodePage));
            var o = ReadDism(r.ExitCode, r.Output);
            o.Output = Tidy(r.Output + r.Error);
            o.ExitCode = r.ExitCode;
            o.Seconds = clock.Elapsed.TotalSeconds;
            return o;
        }

        internal static CheckOutcome ReadDism(int code, string output)
        {
            if (output.Has("No component store corruption detected")) return CheckOutcome.Of(Level.Ok, "Nenhum dano encontrado", RepairVerdict.Healthy);
            if (output.Has("cannot be repaired") || output.Has("not repairable"))
                return CheckOutcome.Of(Level.Critical, "Há danos que o DISM não consegue consertar. O caminho é reinstalar o Windows por cima, mantendo os arquivos", RepairVerdict.Unrepairable);
            if (output.Has("is repairable")) return CheckOutcome.Of(Level.Attention, "Há danos, e o Windows consegue se consertar", RepairVerdict.Repairable);
            return code switch
            {
                740 => CheckOutcome.Of(Level.Unknown, "O DISM precisa de administrador"),
                14098 => CheckOutcome.Of(Level.Attention, "Os componentes do Windows estão danificados", RepairVerdict.Repairable),
                0 => CheckOutcome.Of(Level.Unknown, "O DISM terminou sem dizer o resultado. Veja a saída"),
                _ => CheckOutcome.Of(Level.Unknown, $"O DISM parou com o código {code}. Veja a saída")
            };
        }

        // ---------- SFC ----------

        private static async Task<CheckOutcome> Sfc(Action<double?, string?> report, CancellationToken ct)
        {
            var log = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Logs\CBS\CBS.log");
            long start = 0;
            try { if (File.Exists(log)) start = new FileInfo(log).Length; } catch (IOException) { }

            var clock = System.Diagnostics.Stopwatch.StartNew();
            // O SFC escreve em UTF-16 quando a saída é capturada.
            var r = await Runner.Run(Tool("sfc.exe"), "/verifyonly", l => { var t = l.Replace("\0", ""); report(RepairService.ParsePercent(t), t); }, ct, Encoding.Unicode);
            var files = await Task.Run(() => DamagedFiles(Tail(log, start)), ct);
            var o = ReadSfc(r.ExitCode, r.Output, files);
            o.Output = Tidy(r.Output + r.Error);
            if (files.Count > 0) o.Output += "\r\n\r\n" + string.Join("\r\n", files);
            o.ExitCode = r.ExitCode;
            o.Seconds = clock.Elapsed.TotalSeconds;
            return o;
        }

        /// <summary>O SFC responde no idioma do Windows: vale o radical da palavra em português, inglês e espanhol.</summary>
        internal static CheckOutcome ReadSfc(int code, string output, List<string> files)
        {
            var text = RepairService.Verdict(output);
            bool Any(params string[] words) => words.Any(w => text.Has(w));
            CheckOutcome o;
            if (files.Count == 0 && Any("não encontrou", "did not find", "no encontró")) o = CheckOutcome.Of(Level.Ok, "Nenhum arquivo alterado", RepairVerdict.Healthy);
            else if (files.Count > 0 || Any("viola", "corrup", "corromp"))
                o = CheckOutcome.Of(Level.Attention, files.Count == 0 ? "Há arquivos do Windows diferentes do original" : Fmt.Count(files.Count, "arquivo do Windows diferente", "arquivos do Windows diferentes") + " do original: " + Names(files), RepairVerdict.Repairable);
            else if (Any("pendente", "pending", "pendiente")) o = CheckOutcome.Of(Level.Attention, "Há um reparo esperando o PC reiniciar. Reinicie e verifique de novo", RepairVerdict.PendingReboot);
            else o = CheckOutcome.Of(Level.Unknown, text.Length > 0 ? text.TrimEnd('.') : $"O SFC parou com o código {code}");
            o.Files = files;
            return o;
        }

        private static string Names(List<string> files) =>
            string.Join(", ", files.Take(3)) + (files.Count > 3 ? $" e mais {files.Count - 3}" : "");

        private static readonly Regex DamagedName = new(@"\[l:\d+[^\]]*\]['""]([^'""]+)['""]", RegexOptions.Compiled);

        /// <summary>O registro do SFC sai sempre em inglês e diz o nome de cada arquivo com problema.</summary>
        internal static List<string> DamagedFiles(string log)
        {
            var list = new List<string>();
            foreach (var line in log.Split('\n'))
            {
                if (!line.Contains("[SR]")) continue;
                var m = DamagedName.Match(line);
                if (m.Success && !list.Contains(m.Groups[1].Value, StringComparer.OrdinalIgnoreCase)) list.Add(m.Groups[1].Value);
                if (list.Count >= 200) break;
            }
            return list;
        }

        /// <summary>Só o que foi escrito depois do começo da verificação.</summary>
        private static string Tail(string file, long from)
        {
            const int max = 30 << 20;
            try
            {
                using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (f.Length < from) from = 0; // o Windows começou um registro novo no meio
                f.Position = Math.Max(from, f.Length - max);
                using var r = new StreamReader(f, Encoding.UTF8);
                return r.ReadToEnd();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("CBS.log: " + ex.Message); return ""; }
        }

        /// <summary>Tira as linhas de porcentagem e os espaços repetidos.</summary>
        internal static string Tidy(string output)
        {
            var sb = new StringBuilder();
            bool blank = true;
            foreach (var raw in output.Replace("\0", "").Replace("\r\n", "\n").Split('\n', '\r'))
            {
                var line = raw.TrimEnd();
                if (line.Length == 0 || RepairService.ParsePercent(line) != null) { blank = true; continue; }
                if (blank && sb.Length > 0) sb.Append("\r\n");
                sb.Append(line).Append("\r\n");
                blank = false;
            }
            return sb.ToString().TrimEnd();
        }
    }

    /// <summary>
    /// Roda as verificações uma de cada vez e guarda o último resultado. Fica fora da página para
    /// continuar quando a pessoa muda de tela ou fecha a janela.
    /// </summary>
    public sealed class SystemCheckRunner
    {
        private readonly string _file;
        private readonly object _gate = new();
        private Dictionary<string, CheckOutcome> _last;
        private CancellationTokenSource? _cts;

        public SystemCheck? Running { get; private set; }
        public double? Progress { get; private set; }
        /// <summary>O que o comando atual já escreveu.</summary>
        public string Live { get; private set; } = "";
        public string? Problem { get; private set; }
        /// <summary>Algo mudou. Pode vir de qualquer thread.</summary>
        public event Action? Changed;

        public SystemCheckRunner(string file)
        {
            _file = file;
            _last = (Json.Load<List<CheckOutcome>>(file) ?? new List<CheckOutcome>()).GroupBy(o => o.Id).ToDictionary(g => g.Key, g => g.Last());
        }

        public bool Busy { get { lock (_gate) return _cts != null; } }
        public CheckOutcome? Last(string id) { lock (_gate) return _last.Find(id); }

        /// <summary>A resposta para "o Windows precisa de reparo?".</summary>
        public (Level Level, string Text) Verdict() => Verdict(SystemChecks.All.Select(c => Last(c.Id)).ToList());

        internal static (Level Level, string Text) Verdict(List<CheckOutcome?> results)
        {
            var bad = results.Where(r => r?.Value is Level.Attention or Level.Critical).OrderByDescending(r => r!.Value).FirstOrDefault();
            if (bad != null) return (bad.Value, "Sim. " + bad.Text + ".");
            int ok = results.Count(r => r?.Value == Level.Ok), missing = results.Count - ok;
            if (missing == 0) return (Level.Ok, "Não. Nenhuma das verificações encontrou danos.");
            if (ok > 0) return (Level.Unknown, $"Nenhum dano até aqui. {(missing == 1 ? "Falta 1 verificação" : $"Faltam {missing} verificações")} para ter certeza.");
            return (Level.Unknown, "Ainda não verificado. As verificações só olham: nada é corrigido nem baixado.");
        }

        internal void Put(CheckOutcome o) { lock (_gate) _last[o.Id] = o; }

        /// <summary>Depois de um reparo, os resultados antigos não valem mais.</summary>
        public void Forget()
        {
            lock (_gate) _last = new Dictionary<string, CheckOutcome>();
            Save();
            Changed?.Invoke();
        }

        public void Stop() { lock (_gate) _cts?.Cancel(); }

        public async Task Run(IEnumerable<SystemCheck> checks)
        {
            CancellationTokenSource cts;
            lock (_gate)
            {
                if (_cts != null) return;
                _cts = cts = new CancellationTokenSource();
            }
            Problem = null;
            try
            {
                foreach (var c in checks)
                {
                    cts.Token.ThrowIfCancellationRequested();
                    Running = c; Progress = null; Live = "> " + c.Command;
                    Changed?.Invoke();
                    var lines = new StringBuilder(Live).Append("\r\n");
                    var shown = DateTime.MinValue;
                    var o = await c.Run((p, line) =>
                    {
                        if (p != null) Progress = p;
                        else if (!string.IsNullOrWhiteSpace(line)) { lines.Append("\r\n").Append(line!.TrimEnd()); Live = lines.ToString(); }
                        // A porcentagem muda dezenas de vezes por segundo em PC rápido; a tela não precisa de todas.
                        if ((DateTime.UtcNow - shown).TotalMilliseconds < 150) return;
                        shown = DateTime.UtcNow;
                        Changed?.Invoke();
                    }, cts.Token);
                    o.Id = c.Id;
                    o.When = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                    lock (_gate) _last[c.Id] = o;
                    Save();
                    Log.Info($"{c.Command}: {o.Text}");
                }
            }
            catch (OperationCanceledException) { Problem = "Interrompido. O que já terminou continua valendo."; }
            catch (Exception ex) { Log.Error("Verificar o Windows", ex); Problem = ex.GetBaseException().Message; }
            finally
            {
                lock (_gate) _cts = null;
                cts.Dispose();
                Running = null; Progress = null;
                Changed?.Invoke();
            }
        }

        private void Save()
        {
            try { List<CheckOutcome> all; lock (_gate) all = _last.Values.ToList(); Json.Save(_file, all); }
            catch (Exception ex) { Log.Error("Gravar verificação", ex); }
        }
    }
}
