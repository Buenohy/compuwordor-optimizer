using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>
    /// Acompanha o envio dos dados do computador. No modo comum, o trabalho roda num processo do próprio app aberto como
    /// administrador, que manda as novidades por um tubo (named pipe).
    /// </summary>
    public sealed class SupportSession
    {
        internal const string HelperSwitch = "--suporte-agente";

        /// <summary>A última novidade de cada parte; nulo se ainda não começou.</summary>
        public AgentNews? Agent { get; internal set; }
        public AgentNews? Winget { get; internal set; }
        public bool Busy { get; private set; }
        /// <summary>Muda fora da linha da tela.</summary>
        public event Action? Changed;

        private void Take(AgentNews news)
        {
            if (news.Part == AgentNews.Winget) Winget = news; else Agent = news;
            Changed?.Invoke();
        }

        /// <summary>Começa o envio. A tarefa devolvida termina assim que a pessoa responde ao aviso do Windows; o trabalho segue sozinho.</summary>
        public async Task Start()
        {
            if (Busy) return;
            Busy = true;
            Winget = null;
            Take(new AgentNews { Step = AgentStep.Working, Text = "Preparando" });
            var asked = new TaskCompletionSource<bool>();
            _ = Task.Run(async () =>
            {
                try
                {
                    if (Elevation.IsAdmin) { asked.TrySetResult(true); await new SupportAgent(Take, WindowsVersion.Current).Run().ConfigureAwait(false); }
                    else await RunElevated(asked).ConfigureAwait(false);
                }
                catch (Exception ex) { Log.Error("Suporte", ex); Take(new AgentNews { Step = AgentStep.Failed, Text = ex.GetBaseException().Message }); }
                finally { Busy = false; asked.TrySetResult(false); Changed?.Invoke(); }
            });
            await asked.Task;
        }

        private async Task RunElevated(TaskCompletionSource<bool> asked)
        {
            var name = "CMOptimizer." + Guid.NewGuid().ToString("N");
            using var pipe = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            Process helper;
            try
            {
                helper = Process.Start(new ProcessStartInfo(AppPaths.Exe, HelperSwitch + " " + name) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden })!;
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) // "Não" no aviso do Controle de Conta de Usuário
            {
                Take(new AgentNews { Step = AgentStep.Failed, Text = "Não foram enviados, porque você não autorizou" });
                return;
            }
            asked.TrySetResult(true);
            using (helper)
            {
                using var stop = new CancellationTokenSource();
                var ended = Task.Run(() => helper.WaitForExit());
                var connected = pipe.WaitForConnectionAsync(stop.Token);
                if (await Task.WhenAny(connected, ended).ConfigureAwait(false) == ended && !pipe.IsConnected) { stop.Cancel(); }
                else
                {
                    await connected.ConfigureAwait(false);
                    using var reader = new StreamReader(pipe, new UTF8Encoding(false));
                    while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
                        if (AgentNews.Read(line) is { } news) Take(news);
                }
                await ended.ConfigureAwait(false);
            }
            // O ajudante caiu sem dizer como terminou.
            if (Agent?.Step == AgentStep.Working) Take(new AgentNews { Step = AgentStep.Failed, Text = "O envio parou no meio. Tente de novo" });
            if (Winget?.Step == AgentStep.Working) Take(new AgentNews { Part = AgentNews.Winget, Step = AgentStep.Failed, Text = "O winget não instalou desta vez. O suporte não depende dele" });
            // Numa conta comum, o ajudante instalou o winget para o PC todo; falta ativar nesta conta.
            else if (Winget?.Step == AgentStep.Installed && await Services.Winget.Find().ConfigureAwait(false) == null) await Services.Winget.Enable().ConfigureAwait(false);
        }

        /// <summary>O outro lado: roda dentro do processo de administrador, sem janela.</summary>
        internal static async Task Helper(string pipeName)
        {
            using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.Out);
            StreamWriter? writer = null;
            try { await Task.Run(() => pipe.Connect(10_000)).ConfigureAwait(false); writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true }; }
            catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException) { Log.Warn("Tubo do suporte: " + ex.Message); }
            var gate = new object();
            await new SupportAgent(news =>
            {
                lock (gate)
                {
                    // Se a janela foi fechada, o trabalho continua do mesmo jeito.
                    try { writer?.WriteLine(news.Write()); } catch (Exception ex) when (ex is IOException or ObjectDisposedException) { writer = null; }
                }
            }, WindowsVersion.Current).Run().ConfigureAwait(false);
        }
    }
}
