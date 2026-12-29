using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    public enum AgentStep { Working, Sent, Installed, Failed }

    /// <summary>Uma novidade do trabalho em andamento. Vira uma linha de texto para passar de um processo ao outro.</summary>
    public sealed class AgentNews
    {
        public const string Agent = "agente", Winget = "winget";

        public string Part { get; set; } = Agent;
        public AgentStep Step { get; set; }
        public string Text { get; set; } = "";
        /// <summary>De 0 a 1, quando dá para saber.</summary>
        public double? Progress { get; set; }

        public string Write() => string.Join("\t", Part, Step.ToString(), Progress?.ToString("0.###", CultureInfo.InvariantCulture) ?? "", Text.Replace('\t', ' ').Replace("\r", "").Replace('\n', ' '));

        public static AgentNews? Read(string line)
        {
            var p = line.Split(new[] { '\t' }, 4);
            if (p.Length < 4 || !Enum.TryParse(p[1], out AgentStep step)) return null;
            return new AgentNews { Part = p[0], Step = step, Text = p[3], Progress = double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null };
        }
    }

    /// <summary>
    /// Envia os dados deste computador para o GLPI da Compuword — com a TAG do suporte, ou com a que a
    /// bancada escolheu. Precisa de administrador. Se o GLPI Agent já está no PC, só aciona. Senão
    /// instala: pelo winget, onde ele existe, ou pelo MSI oficial.
    /// </summary>
    internal sealed class SupportAgent
    {
        private readonly Action<AgentNews> _tell;
        private readonly WindowsVersion _windows;
        private readonly string _tag;
        private readonly bool _addWinget;

        /// <param name="tag">TAG do inventário; vazia, vale a do suporte.</param>
        /// <param name="addWinget">Instalar o winget depois do envio, nos PCs sem ele (o suporte faz; a bancada cuida disso na etapa própria).</param>
        public SupportAgent(Action<AgentNews> tell, WindowsVersion windows, string? tag = null, bool addWinget = true)
        {
            _tell = tell;
            _windows = windows;
            _tag = tag is { Length: > 0 } ? tag : Compuword.GlpiTag;
            // A TAG vem de uma regra do GLPI e entra numa linha de comando elevada (cmd e
            // propriedades do MSI): só caracteres inofensivos passam, o resto para aqui.
            if (!System.Text.RegularExpressions.Regex.IsMatch(_tag, @"^[A-Za-z0-9][A-Za-z0-9 ._-]{0,63}\z"))
                throw new ArgumentException("A TAG \"" + _tag + "\" tem caracteres que o instalador do agente não aceita. Valem letras, números, espaço, ponto, hífen e sublinhado.");
            _addWinget = addWinget;
        }

        private void Tell(AgentStep step, string text, double? progress = null, string part = AgentNews.Agent)
        {
            if (progress == null) Log.Info($"Suporte ({part}): {step}, {text}");
            _tell(new AgentNews { Part = part, Step = step, Text = text, Progress = progress });
        }

        public async Task Run(CancellationToken ct = default)
        {
            bool noWinget = false;
            try
            {
                if (Home() is { } ready) await RunNow(ready, ct).ConfigureAwait(false);
                else
                {
                    var log = new LogTail(DefaultHome);
                    // O agente que o winget instala é só para 64 bits; no Windows de 32, vale o MSI.
                    if (IntPtr.Size == 8 && Winget.Fits(_windows))
                    {
                        Tell(AgentStep.Working, "Preparando o envio");
                        var winget = await Winget.Find(ct).ConfigureAwait(false) ?? await Winget.Enable(ct).ConfigureAwait(false);
                        noWinget = winget == null;
                        if (winget != null)
                        {
                            Tell(AgentStep.Working, "Instalando o GLPI Agent pelo winget");
                            try { await Winget.InstallAgent(winget, _tag, ct).ConfigureAwait(false); }
                            catch (TimeoutException ex) { Log.Warn(ex.Message); }
                        }
                    }
                    if (Home() == null) await InstallMsi(ct).ConfigureAwait(false);
                    if (Home() == null) throw new InvalidOperationException("O GLPI Agent não ficou instalado.");
                    Tell(AgentStep.Working, "Coletando e enviando os dados deste computador");
                    await WaitFirstRun(log, ct).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.Error("GLPI Agent", ex);
                Tell(AgentStep.Failed, ex.GetBaseException().Message);
            }
            // Só depois dos dados: baixar o winget demora, e o atendimento não precisa esperar por ele.
            if (noWinget && _addWinget) await AddWinget(ct).ConfigureAwait(false);
        }

        // ---------- agente já instalado ----------

        private static string DefaultHome => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "GLPI-Agent");

        /// <summary>Pasta do agente instalado, ou nulo.</summary>
        internal static string? Home()
        {
            var noted = WindowsRegistry.Instance.GetText(Hive.LocalMachine, @"SOFTWARE\GLPI-Agent\Installer", "InstallDir");
            return new[] { noted, DefaultHome }.FirstOrDefault(d => !string.IsNullOrWhiteSpace(d) && File.Exists(Path.Combine(d!, "glpi-agent.bat")));
        }

        /// <summary>Roda o inventário uma vez com o servidor da Compuword e a TAG do atendimento. A configuração do agente instalado não muda.</summary>
        private async Task RunNow(string home, CancellationToken ct)
        {
            Tell(AgentStep.Working, "Coletando e enviando os dados deste computador");
            // --full pede o inventário inteiro; agentes antigos não conhecem a opção, mas também só sabem mandar inteiro.
            var lines = await Launch(home, _tag, "--full", ct).ConfigureAwait(false);
            if (lines.Any(l => l.Has("Unknown option"))) lines = await Launch(home, _tag, "", ct).ConfigureAwait(false);
            Finish(AgentLog.Read(lines, true));
        }

        private static async Task<string[]> Launch(string home, string tag, string extra, CancellationToken ct)
        {
            // A TAG vai entre aspas: as do atendimento podem ter espaço ("os cliente").
            var line = $"\"\"{Path.Combine(home, "glpi-agent.bat")}\" --server={Compuword.GlpiServer} --tag=\"{tag}\" --tasks=inventory --force --logger=stderr {extra}\"";
            var r = await Runner.Run(Path.Combine(Runner.System32, "cmd.exe"), "/d /s /c " + line, null, ct, Encoding.UTF8, null, 15 * 60_000).ConfigureAwait(false);
            var lines = (r.Error + r.Output).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            Log.Info("GLPI Agent:\r\n" + string.Join("\r\n", lines).Tail(3000));
            return lines;
        }

        // ---------- instalação pelo MSI ----------

        private async Task InstallMsi(CancellationToken ct)
        {
            var folder = AdminFolder.Create();
            try
            {
                var msi = Path.Combine(folder, "GLPI-Agent.msi");
                // O instalador completo do CMOptimizer já traz o MSI ao lado do programa, para PCs sem internet boa.
                var bundled = Path.Combine(Path.GetDirectoryName(AppPaths.Exe)!, "GLPI-Agent.msi");
                if (File.Exists(bundled)) File.Copy(bundled, msi);
                if (!File.Exists(msi) || !FileHash.Sha256(msi).Same(Compuword.AgentMsiSha256))
                {
                    Tell(AgentStep.Working, "Baixando o GLPI Agent");
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    await Web.Download(Compuword.AgentMsi, msi, Compuword.AgentMsiSha256, p =>
                    {
                        if (p == null || clock.ElapsedMilliseconds < 150) return;
                        clock.Restart();
                        Tell(AgentStep.Working, "Baixando o GLPI Agent", p);
                    }, ct).ConfigureAwait(false);
                }
                Tell(AgentStep.Working, "Instalando o GLPI Agent");
                var args = $"/i {Runner.Quote(msi)} /quiet /norestart {Winget.Options(_tag)}";
                for (int attempt = 0; ; attempt++)
                {
                    var r = await Runner.Run(Path.Combine(Runner.System32, "msiexec.exe"), args, null, ct, null, null, 20 * 60_000).ConfigureAwait(false);
                    if (r.ExitCode is 0 or 3010 or 1641) return;
                    if (r.ExitCode != 1618 || attempt == 8) throw new InvalidOperationException(MsiProblem(r.ExitCode));
                    Tell(AgentStep.Working, "Esperando outra instalação do Windows terminar");
                    await Task.Delay(15_000, ct).ConfigureAwait(false);
                }
            }
            finally
            {
                try { Directory.Delete(folder, true); } catch (Exception ex) { Log.Warn("Apagar " + folder + ": " + ex.Message); }
            }
        }

        internal static string MsiProblem(int code) => code switch
        {
            1618 => "O Windows está instalando outro programa. Tente de novo daqui a pouco.",
            1625 or 1643 => "Uma regra da rede deste computador não deixa instalar programas.",
            1633 => "O GLPI Agent não funciona no processador deste computador.",
            _ => $"O instalador do GLPI Agent parou com o código {code}."
        };

        // ---------- primeiro envio ----------

        /// <summary>Com RUNNOW=1, quem envia é o serviço do agente, logo depois de instalado. O registro dele conta se deu certo.</summary>
        private async Task WaitFirstRun(LogTail log, CancellationToken ct)
        {
            for (int i = 0; i < 300; i++)
            {
                await Task.Delay(1000, ct).ConfigureAwait(false);
                var result = AgentLog.Read(log.Lines(), false);
                if (result.Step == AgentStep.Working) continue;
                Finish(result);
                return;
            }
            Tell(AgentStep.Installed, "GLPI Agent instalado. Ele ainda está coletando os dados e envia sozinho");
        }

        private void Finish((AgentStep Step, string? Error) result)
        {
            if (result.Step == AgentStep.Sent) Tell(AgentStep.Sent, "Enviados à Compuword");
            else if (result.Error == AgentLog.NoServer) Tell(AgentStep.Failed, "O GLPI Agent não conseguiu falar com o servidor da Compuword. Confira a internet");
            else Tell(AgentStep.Failed, "O envio falhou" + (result.Error == null ? "" : ": " + result.Error));
        }

        // ---------- winget ----------

        private async Task AddWinget(CancellationToken ct)
        {
            Tell(AgentStep.Working, "Instalando o winget, da Microsoft. São mais de 200 MB; pode usar o PC normalmente", null, AgentNews.Winget);
            bool ok = false;
            try { ok = await Winget.Install(ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.Error("Instalar o winget", ex); }
            Tell(ok ? AgentStep.Installed : AgentStep.Failed, ok ? "winget instalado" : "O winget não instalou desta vez. O suporte não depende dele", null, AgentNews.Winget);
        }
    }

    /// <summary>Entende o que o GLPI Agent escreve enquanto trabalha.</summary>
    internal static class AgentLog
    {
        public const string NoServer = "sem servidor";

        /// <param name="ended">O agente já terminou: o que não apareceu até aqui não vai mais aparecer.</param>
        public static (AgentStep Step, string? Error) Read(IEnumerable<string> lines, bool ended)
        {
            bool sending = false;
            string? error = null;
            foreach (var line in lines)
            {
                if (line.Has("] New inventory from ")) { sending = true; error = null; continue; }
                if (line.Has("[error]") || (line.Has("[warning]") && line.Has("disabled server-side")))
                {
                    // Durante a coleta, só um erro da conexão estraga o envio; uma peça que não deu para ler não.
                    if (sending) { if (line.Has("[http client]")) error ??= line.Substring(line.LastIndexOf("] ", StringComparison.Ordinal) + 2).Trim(); }
                    else if (line.Has("Failed to request contact with server") || line.Has("Failed to request prolog with server")) error = NoServer;
                }
                // Depois do inventário vem outra tarefa ou a data do próximo envio: aí o resultado está definido.
                else if (sending && (line.Has("] running task ") || line.Has(": next run: "))) return (error == null ? AgentStep.Sent : AgentStep.Failed, error);
                else if (error == NoServer && line.Has(": next run: ")) return (AgentStep.Failed, error);
            }
            if (!ended) return (AgentStep.Working, null);
            return (sending && error == null ? AgentStep.Sent : AgentStep.Failed, error);
        }
    }

    /// <summary>Lê só o que entrou no registro do agente depois de um certo momento.</summary>
    internal sealed class LogTail
    {
        private readonly string _file;
        private readonly long _start;

        public LogTail(string home)
        {
            _file = Path.Combine(home, "logs", "glpi-agent.log");
            try { _start = new FileInfo(_file) is { Exists: true } f ? f.Length : 0; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        public List<string> Lines()
        {
            var list = new List<string>();
            try
            {
                if (!File.Exists(_file)) return list;
                using var s = new FileStream(_file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (s.Length >= _start) s.Position = _start; // se encolheu, o agente recomeçou o arquivo
                using var r = new StreamReader(s, Encoding.UTF8);
                while (r.ReadLine() is { } line) list.Add(line);
            }
            catch (IOException ex) { Log.Warn("Registro do GLPI Agent: " + ex.Message); }
            return list;
        }
    }
}
