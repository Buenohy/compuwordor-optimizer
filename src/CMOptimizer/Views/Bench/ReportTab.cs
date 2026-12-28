using System;
using System.IO;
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
            File.WriteAllText(file, BenchHtml.Render(_ctx.EntryReport, _ctx.ExitReport), new UTF8Encoding(false));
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
            _ctx.Flow.Start(BenchFlow.Report);
            try
            {
                var glpi = await _ctx.Glpi();
                if (glpi == null)
                {
                    _ctx.Flow.Fail(BenchFlow.Report, "Envio cancelado: é preciso entrar no GLPI.");
                    return;
                }
                var done = await BenchSend.Send(glpi, _ctx.EntryReport, _ctx.ExitReport, _ctx.Ticket);
                _ctx.Touch();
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
                // Sessão vencida: derruba a guardada para o próximo clique pedir a credencial de novo.
                if (ex.Problem == GlpiProblem.BadLogin) _ctx.CloseGlpi();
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

        // A aba não é uma página (PageBase): os mesmos confortos, em miniatura.

        private static async Task Do(Button button, Func<Task> work)
        {
            button.IsEnabled = false;
            try { await work(); }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Log.Error("Bancada: aba Relatório", ex);
                Warn(ex.GetBaseException().Message);
            }
            finally { button.IsEnabled = true; }
        }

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
