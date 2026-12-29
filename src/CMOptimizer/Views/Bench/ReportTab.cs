using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views.Bench
{
    /// <summary>
    /// A aba Relatório: mostra o que será enviado (nada sai sem o técnico mandar), abre o HTML para
    /// conferir ou imprimir e grava o atendimento no GLPI pelo <see cref="BenchSend"/>. Sem rede, o
    /// HTML e os JSON ficam na pasta do kit, para enviar de outro PC depois.
    /// </summary>
    internal sealed class ReportTab
    {
        private readonly BenchContext _ctx;
        private readonly TextBlock _summary;
        private readonly TextBlock _status;
        private readonly Button _view;
        private readonly Button _send;
        private readonly Button _finish = new Button { Content = "Concluir atendimento" };
        private readonly Button _wipe = new Button { Content = "Limpar vestígios", Margin = new Thickness(10, 0, 0, 0) };
        private string _last = "";

        public FrameworkElement Root { get; }

        public ReportTab(BenchContext ctx)
        {
            _ctx = ctx;
            // A moldura (cartão, título e descrição) é da página; aqui vai só o miolo.
            var root = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            _summary = Text("", "Body");
            root.Children.Add(_summary);

            _view = new Button { Content = "Ver o relatório" };
            _send = new Button { Content = "Enviar ao GLPI", Margin = new Thickness(10, 0, 0, 0) };
            _send.SetResourceReference(FrameworkElement.StyleProperty, "Primary");
            _view.Click += ViewClick;
            _send.Click += SendClick;
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0) };
            buttons.Children.Add(_view);
            buttons.Children.Add(_send);
            root.Children.Add(buttons);

            _finish.Click += FinishClick;
            _finish.ToolTip = "Derruba a sessão do GLPI e a conexão ao servidor de arquivos. Nada é apagado.";
            _wipe.Click += WipeClick;
            _wipe.ToolTip = "Tira do PC do cliente o que o atendimento deixou: driver de sensores, dados fora do kit e a cópia do kit. O pendrive fica.";
            var closing = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            closing.Children.Add(_finish);
            closing.Children.Add(_wipe);
            root.Children.Add(closing);

            _status = Text("", "Muted", top: 12);
            root.Children.Add(_status);

            root.IsVisibleChanged += (_, _) => { if (root.IsVisible) Refresh(); };
            Root = root;
            Refresh();
        }

        /// <summary>O "Tentar de novo" da página cai aqui: tenta o envio de novo.</summary>
        public void Retry() => SendClick(_send, new RoutedEventArgs());

        /// <summary>Relê o contexto: a Corrida pode ter criado relatórios enquanto esta aba estava escondida.</summary>
        private void Refresh()
        {
            var last = _ctx.ExitReport ?? _ctx.EntryReport;
            _view.IsEnabled = _send.IsEnabled = last != null;
            if (last == null)
            {
                _summary.Text = "Nada para enviar ainda: rode a etapa Corrida primeiro.";
            }
            else
            {
                var sb = new StringBuilder();
                sb.Append("Computador: ").Append(last.Computer.Name.Or("sem nome"));
                if (last.Computer.Serial.Length > 0) sb.Append(" (série ").Append(last.Computer.Serial).Append(')');
                sb.Append("\nEntrada: ").Append(Phase(_ctx.EntryReport));
                sb.Append("\nSaída: ").Append(Phase(_ctx.ExitReport));
                sb.Append("\nChamado: ").Append(_ctx.Ticket.Trim().Or("sem número"));
                sb.Append("\nTécnico: ").Append(_ctx.Technician?.Name ?? last.Technician.Or("não escolhido"));
                sb.Append("\nDestino: bloco Bancada do computador no GLPI, com o relatório anexo (HTML e JSON).");
                if (_ctx.Extras.SendLog is { Count: > 0 } sent)
                    sb.Append("\nJá enviado ").Append(sent.Count).Append("×: ").Append(sent[sent.Count - 1])
                        .Append(sent.Count > 1 ? " (os anteriores seguem anexados no GLPI)" : "");
                _summary.Text = sb.ToString();
            }
            _status.Text = _last;
        }

        private static string Phase(BenchReport? report) => report == null
            ? "não rodou"
            : (BenchFields.VerdictLabel(report.Verdict.Result) ?? "não avaliado") +
              (BenchFields.GlpiDate(report.CreatedAt) is { } when ? " — " + when : "");

        /// <summary>Gera o HTML na pasta do atendimento e abre no navegador, para conferir ou imprimir.</summary>
        private async void ViewClick(object sender, RoutedEventArgs e) => await Do((Button)sender, () =>
        {
            Directory.CreateDirectory(_ctx.Folder);
            var file = Path.Combine(_ctx.Folder, "relatorio_bancada.html");
            File.WriteAllText(file, BenchHtml.Render(_ctx.EntryReport, _ctx.ExitReport, _ctx.Extras), new UTF8Encoding(false));
            Runner.Open(file);
            return Task.CompletedTask;
        });

        private async void SendClick(object sender, RoutedEventArgs e) => await Do((Button)sender, async () =>
        {
            if (_ctx.EntryReport == null && _ctx.ExitReport == null)
            {
                Warn("Rode a etapa Corrida antes de enviar.");
                return;
            }
            // Religar o PC não perde o atendimento; o que pede cuidado é reenviar sem querer.
            if (_ctx.Extras.SendLog is { Count: > 0 } sent && App.Current.Shell is { } shell)
            {
                // Atendimento com muitos reenvios: só os últimos, senão o diálogo estoura a tela.
                int hidden = sent.Count > 4 ? sent.Count - 3 : 0;
                var head = hidden == 0 ? "" : "… e mais " + hidden + " antes (todos anexados no GLPI)\n• ";
                if (!await shell.Ask("Enviar de novo?",
                        "Este atendimento já foi enviado:\n• " + head + string.Join("\n• ", sent.Skip(hidden)) +
                        "\n\nEnviar de novo atualiza os campos por cima e cria OUTRO anexo, com a fase e a hora no nome — o histórico fica todo no GLPI.",
                        "Enviar de novo")) return;
            }
            _ctx.Flow.Start(BenchFlow.Report);
            try
            {
                var glpi = await _ctx.Glpi();
                if (glpi == null)
                {
                    _ctx.Flow.Fail(BenchFlow.Report, "Envio cancelado: é preciso entrar no GLPI.");
                    return;
                }
                var done = await BenchSend.Send(glpi, _ctx.EntryReport, _ctx.ExitReport, _ctx.Ticket, _ctx.Extras);
                _ctx.Touch();
                (_ctx.Extras.SendLog ??= new System.Collections.Generic.List<string>()).Add(
                    done.Phase + " em " + DateTime.Now.ToString("dd/MM HH:mm", Fmt.Culture) +
                    " → " + done.ComputerName.Or("PC nº " + done.ComputerId) + ", anexo nº " + done.HtmlDocumentId);
                _ctx.KeepExtras();
                _ctx.Flow.Finish(BenchFlow.Report);
                _last = "Enviado às " + DateTime.Now.ToString("HH:mm", Fmt.Culture) + ": computador " +
                    done.ComputerName.Or("nº " + done.ComputerId) + " atualizado" +
                    (done.TicketLinked ? ", com anexo no chamado " + _ctx.Ticket.Trim() : "") + ".";
                if (done.TicketWarning.Length > 0) _last += "\n" + done.TicketWarning;
                Refresh();
                Toast("Atendimento gravado no GLPI.");
            }
            catch (GlpiException ex)
            {
                _ctx.CloseIfExpired(ex);
                _ctx.Flow.Fail(BenchFlow.Report, ex.Message);
                Warn(ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                _ctx.Flow.Fail(BenchFlow.Report, ex.Message);
                Warn(ex.Message);
            }
            catch (Exception ex)
            {
                // Imprevisto não pode deixar a etapa presa no laranja; o Do avisa e registra.
                _ctx.Flow.Fail(BenchFlow.Report, ex.GetBaseException().Message);
                throw;
            }
        });

        /// <summary>Fim do atendimento sem mexer no PC: derruba o GLPI e o servidor de arquivos.</summary>
        private async void FinishClick(object sender, RoutedEventArgs e) => await Do((Button)sender, () =>
        {
            _ctx.EndService("atendimento concluído");
            _last = "Atendimento concluído às " + DateTime.Now.ToString("HH:mm", Fmt.Culture) + ": GLPI e servidor de arquivos desconectados.";
            Refresh();
            Toast("Conexões do atendimento encerradas.");
            return Task.CompletedTask;
        });

        /// <summary>Tira do PC do cliente o que o atendimento deixou. As pastas somem depois que o app fechar.</summary>
        private async void WipeClick(object sender, RoutedEventArgs e) => await Do((Button)sender, async () =>
        {
            var shell = App.Current.Shell;
            if (shell == null) return;
            var s = AppServices.Current;
            bool driver = SensorDriver.Installed(s.Registry);
            if (driver && !Elevation.IsAdmin)
            {
                Warn("Remover o driver de sensores precisa do app aberto como administrador.");
                return;
            }
            var targets = BenchCleanup.Targets();
            if (!driver && targets.Count == 0)
            {
                _last = "Nada para limpar: sem driver de sensores instalado nem pastas fora do pendrive.";
                Refresh();
                return;
            }
            var parts = new System.Collections.Generic.List<string>();
            if (driver) parts.Add("o leitor de sensores (PawnIO)");
            // Num kit copiado saem só os itens do kit: a pasta pode ser do cliente (Área de Trabalho).
            parts.AddRange(targets.Select(t =>
                BenchCleanup.CopiedKit(t) ? "os arquivos do kit em " + t + " (outros arquivos da pasta ficam)" : t));
            var text = "Sai do PC: " + string.Join("; ", parts) + ". O pendrive não é tocado." +
                (targets.Count > 0 ? "\n\nO app fecha ao concluir, para a limpeza terminar." : "");
            if (!await shell.Ask("Limpar vestígios", text, "Limpar")) return;

            _ctx.EndService("limpeza de vestígios");
            if (driver)
            {
                s.Heat.Close(); // o auxiliar solta o driver antes da remoção
                var r = await Task.Run(() => SensorDriver.Uninstall(s.Registry));
                if (!r.Ok || r.Reboot) Warn(r.Message);
            }
            if (targets.Count > 0)
            {
                BenchCleanup.WipeAfterExit(targets);
                App.Current.Quit();
                return;
            }
            _last = "Vestígios limpos às " + DateTime.Now.ToString("HH:mm", Fmt.Culture) + ".";
            Refresh();
            Toast("Vestígios limpos.");
        });

        // A aba não é uma página (PageBase): os mesmos confortos, em miniatura.

        // As quatro ações mexem no mesmo atendimento: travam juntas no Guard (o clicado é a trava),
        // senão "Concluir" no meio do envio derruba a sessão do GLPI com o anexo subindo.
        private Task Do(Button button, Func<Task> work) => BenchUi.Guard(async () =>
        {
            try { await work(); }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Log.Error("Bancada: aba Relatório", ex);
                Warn(ex.GetBaseException().Message);
            }
        }, button, _view, _send, _finish, _wipe);

        private static void Toast(string text) => App.Current.Shell?.Toast(text);
        private static void Warn(string text) => App.Current.Shell?.Toast(text, "warning.fill", "Attention");

        private static TextBlock Text(string text, string style, double top = 0)
        {
            var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0) };
            block.SetResourceReference(FrameworkElement.StyleProperty, style);
            return block;
        }
    }
}
