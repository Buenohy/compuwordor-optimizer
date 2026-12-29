using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using CMOptimizer.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views.Bench
{
    /// <summary>
    /// A aba Corrida da bancada: escolhe a fase (entrada ou saída), roda o protocolo completo ou o
    /// rápido e acompanha cada etapa ao vivo. O relatório pronto fica no BenchContext, de onde a aba
    /// Relatório envia ao GLPI; o quadro de etapas anda pelo BenchFlow.
    /// </summary>
    internal sealed class RunTab
    {
        private readonly BenchContext _ctx;
        private readonly StackPanel _root = new StackPanel();

        private readonly RadioButton _phaseIn = new RadioButton { Content = "Entrada (como o PC chegou)", GroupName = "fase-corrida", IsChecked = true };
        private readonly RadioButton _phaseOut = new RadioButton { Content = "Saída (depois do serviço)", GroupName = "fase-corrida", Margin = new Thickness(0, 6, 0, 0) };
        private readonly CheckBox _fast = new CheckBox { Content = "Corrida rápida (ensaio: segundos em vez de minutos)", Margin = new Thickness(0, 12, 0, 0) };
        private readonly CheckBox _fullSurface = new CheckBox { Content = "Varrer os discos inteiros (horas em HD grande)", Margin = new Thickness(0, 6, 0, 0) };
        private readonly TextBlock _hints = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };
        private readonly Button _reader = new Button { Content = "Instalar o leitor de sensores", Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
        private readonly Button _start = new Button { Content = "Começar a corrida", MinWidth = 160 };
        private readonly Button _stop = new Button { Content = "Cancelar", Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };

        private readonly Border _progressBox;
        private readonly TextBlock _phaseText = new TextBlock { TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock _tempText = new TextBlock { Margin = new Thickness(0, 4, 0, 0) };
        private readonly BlockProgress _bar = new BlockProgress { Margin = new Thickness(0, 10, 0, 0) };

        private readonly Border _verdictBox;
        private readonly Icon _verdictIcon = new Icon { Size = 18, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _verdictTitle = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock _reasons = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };

        private CancellationTokenSource? _cts;

        public FrameworkElement Root => _root;

        public RunTab(BenchContext ctx)
        {
            _ctx = ctx;

            // O que a corrida faz está na moldura da página; aqui começam as escolhas.
            var options = new StackPanel();
            var phases = new StackPanel();
            phases.Children.Add(_phaseIn);
            phases.Children.Add(_phaseOut);
            options.Children.Add(phases);
            options.Children.Add(_fast);
            options.Children.Add(_fullSurface);
            _hints.SetResourceReference(FrameworkElement.StyleProperty, "Muted");
            options.Children.Add(_hints);
            // _start também trava: instalar o leitor no meio de uma largada confundiria o driver.
            _reader.Click += async (_, _) => await BenchUi.Guard(InstallReader, _reader, _start);
            options.Children.Add(_reader);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
            _start.SetResourceReference(FrameworkElement.StyleProperty, "Primary");
            actions.Children.Add(_start);
            actions.Children.Add(_stop);
            options.Children.Add(actions);

            var progress = new StackPanel();
            _phaseText.SetResourceReference(FrameworkElement.StyleProperty, "Body");
            _tempText.SetResourceReference(FrameworkElement.StyleProperty, "Muted");
            progress.Children.Add(_phaseText);
            progress.Children.Add(_tempText);
            progress.Children.Add(_bar);
            _progressBox = Panel(progress);
            _progressBox.Visibility = Visibility.Collapsed;

            var verdict = new StackPanel();
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            head.Children.Add(_verdictIcon);
            _verdictTitle.SetResourceReference(FrameworkElement.StyleProperty, "Body");
            head.Children.Add(_verdictTitle);
            verdict.Children.Add(head);
            _reasons.SetResourceReference(FrameworkElement.StyleProperty, "Muted");
            verdict.Children.Add(_reasons);
            _verdictBox = Panel(verdict);
            _verdictBox.Visibility = Visibility.Collapsed;

            _root.Children.Add(Panel(options, first: true));
            _root.Children.Add(_progressBox);
            _root.Children.Add(_verdictBox);

            _start.Click += StartClick;
            _stop.Click += (_, _) => { _cts?.Cancel(); _stop.IsEnabled = false; };
            _phaseIn.Checked += (_, _) => ShowExisting();
            _phaseOut.Checked += (_, _) => ShowExisting();

            if (_ctx.EntryReport != null && _ctx.ExitReport == null) _phaseOut.IsChecked = true;
            ShowExisting();
            RefreshHints();
        }

        /// <summary>O "Tentar de novo" da página cai aqui: começa a corrida de novo.</summary>
        public void Retry() => StartClick(_start, new RoutedEventArgs());

        private static Border Panel(UIElement child, bool first = false)
        {
            var box = new Border { Child = child };
            box.SetResourceReference(Border.PaddingProperty, "CardPad");
            box.SetResourceReference(FrameworkElement.StyleProperty, "Panel");
            if (!first) box.Margin = new Thickness(0, 12, 0, 0);
            return box;
        }

        /// <summary>Avisos do que vai faltar nesta corrida, antes de o técnico apertar o botão.</summary>
        private void RefreshHints()
        {
            var s = AppServices.Current;
            var lines = new List<string>();
            if (!Elevation.IsAdmin) lines.Add("• Sem administrador: a varredura de superfície fica de fora. Abra o app como administrador para a corrida completa.");
            // A temperatura do processador vem do leitor de sensores (PawnIO), instalado sob demanda
            // e removido no "Limpar vestígios" do Relatório. Sem ele, a corrida grava "sem leitura".
            bool fits = SensorDriver.Fits(s.Windows);
            bool readerOk = SensorDriver.Installed(s.Registry);
            if (!fits)
                lines.Add("• Este Windows não deixa ler a temperatura do processador (o leitor pede Windows 10 1809+ de 64 bits): a corrida sai sem ela.");
            else if (!readerOk)
                lines.Add("• Sem o leitor de sensores, a corrida NÃO registra a temperatura do processador. Instale pelo botão abaixo (sai na limpeza de vestígios).");
            _reader.Visibility = fits && !readerOk ? Visibility.Visible : Visibility.Collapsed;
            _reader.Content = "Instalar o leitor de sensores";
            Ui.SetAdmin(_reader, !Elevation.IsAdmin);
            if (SmartCtl.Locate(_ctx.ToolsFolder) == null) lines.Add("• smartctl não está na pasta ferramentas-bancada do kit: sem SMART nem self-test dos discos.");
            if (BenchTools.Find(_ctx.ToolsFolder, "memtest_vulkan.exe") == null) lines.Add("• memtest_vulkan não está no kit: a placa de vídeo esquenta só no uso, sem teste de memória.");
            if (OnBattery()) lines.Add("• Notebook na bateria: ligue na tomada antes de começar.");
            _hints.Text = string.Join("\n", lines);
            _hints.Visibility = lines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>Instala o PawnIO (assinado, baixado do endereço oficial) para a corrida medir o processador.</summary>
        private async Task InstallReader()
        {
            var shell = App.Current.Shell;
            if (!Elevation.IsAdmin) { shell?.Elevate("bancada"); return; }
            if (shell != null && !await shell.Ask("Instalar o leitor de sensores?",
                "O Compuword Optimizer usa o PawnIO, um driver gratuito e de código aberto. A versão assinada é baixada do endereço oficial e conferida antes de instalar.\n\nEle fica no Windows até o \"Limpar vestígios\" do Relatório (ou Aplicativos do Windows).",
                "Instalar")) return;
            try
            {
                var r = await SensorDriver.InstallHeld(AppServices.Current, (text, part) =>
                    _root.Dispatcher.BeginInvoke(new Action(() =>
                        _reader.Content = text + (part is { } p ? ", " + Fmt.Percent(p) : "") + "...")));
                if (!r.Ok || r.Reboot) shell?.Toast(r.Message, "warning.fill", "Attention");
                else shell?.Toast("Leitor instalado: a corrida agora mede a temperatura do processador.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.Error("Bancada: instalar leitor de sensores", ex);
                shell?.Toast(ex.GetBaseException().Message, "warning.fill", "Attention");
            }
            finally { RefreshHints(); }
        }

        private static bool OnBattery()
        {
            var p = System.Windows.Forms.SystemInformation.PowerStatus;
            bool hasBattery = (p.BatteryChargeStatus & System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) == 0
                              && p.BatteryChargeStatus != System.Windows.Forms.BatteryChargeStatus.Unknown;
            return hasBattery && p.PowerLineStatus != System.Windows.Forms.PowerLineStatus.Online;
        }

        private async void StartClick(object sender, RoutedEventArgs e)
        {
            RefreshHints();
            if (BenchRun.Busy) { _phaseText.Text = "Já há uma corrida em andamento."; _progressBox.Visibility = Visibility.Visible; return; }
            if (OnBattery())
            {
                App.Current.Shell?.Toast("Ligue o notebook na tomada: o estresse na bateria mede errado e pode desligar no meio.");
                return;
            }

            var s = AppServices.Current;
            _ctx.Phase = _phaseOut.IsChecked == true ? BenchReport.PhaseOut : BenchReport.PhaseIn;
            var o = _fast.IsChecked == true ? BenchRunOptions.Fast() : new BenchRunOptions();
            o.FullSurface = _fullSurface.IsChecked == true;

            _ctx.Flow.Start(BenchFlow.Run);
            _ctx.Touch();
            _cts = new CancellationTokenSource();
            SetRunning(true);
            s.Heat.Start();
            var run = new BenchRun();
            run.Progress += (text, fraction, temp) => _root.Dispatcher.BeginInvoke(new Action(() =>
            {
                // Corrida andando = técnico presente: o vigia de ociosidade não pode derrubar GLPI/servidor no meio.
                _ctx.Touch();
                _phaseText.Text = text;
                _bar.Value = fraction;
                _tempText.Text = temp is { } t ? "Temperatura agora: " + HeatReading.Text(t) : "";
            }));
            // Se "Novo atendimento" rodar durante a corrida, o contexto troca de Extras: o relatório
            // desta corrida é do PC ANTERIOR e não pode ser gravado como se fosse do novo.
            var era = _ctx.Extras;
            try
            {
                var report = await run.Run(_ctx, BenchProbe.Real(s, _ctx), o, _cts.Token);
                if (!ReferenceEquals(era, _ctx.Extras))
                {
                    _ctx.Flow.Fail(BenchFlow.Run, "Novo atendimento começou no meio: esta corrida foi descartada.");
                    return;
                }
                _ctx.Keep(report);
                _ctx.Flow.Finish(BenchFlow.Run);
                ShowVerdict(report);
                App.Current.Shell?.Toast("Corrida concluída: " + Word(report.Verdict.Result) + ".");
            }
            catch (OperationCanceledException)
            {
                _ctx.Flow.Fail(BenchFlow.Run, "Cancelada pelo técnico.");
            }
            catch (InvalidOperationException ex)
            {
                _ctx.Flow.Fail(BenchFlow.Run, ex.Message);
            }
            catch (Exception ex)
            {
                Log.Error("Corrida da bancada", ex);
                _ctx.Flow.Fail(BenchFlow.Run, ex.GetBaseException().Message);
            }
            finally
            {
                s.Heat.Stop();
                _cts?.Dispose();
                _cts = null;
                SetRunning(false);
                RefreshHints();
            }
        }

        private void SetRunning(bool on)
        {
            _start.IsEnabled = !on;
            _stop.IsEnabled = on;
            _stop.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            _progressBox.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            // _reader entra na trava; ao soltar, o RefreshHints do chamador decide se ele volta (admin etc.).
            foreach (var c in new Control[] { _phaseIn, _phaseOut, _fast, _fullSurface, _reader }) c.IsEnabled = !on;
            if (on) { _verdictBox.Visibility = Visibility.Collapsed; _bar.Value = null; _tempText.Text = ""; _phaseText.Text = "Preparando..."; }
        }

        /// <summary>Mostra o relatório já feito da fase escolhida, se houver (sobrevive a fechar o app).</summary>
        private void ShowExisting()
        {
            var report = _phaseOut.IsChecked == true ? _ctx.ExitReport : _ctx.EntryReport;
            if (report != null) ShowVerdict(report);
            else _verdictBox.Visibility = Visibility.Collapsed;
        }

        private void ShowVerdict(BenchReport report)
        {
            var level = report.Verdict.Result switch
            {
                "aprovado" => Level.Ok,
                "atencao" => Level.Attention,
                "reprovado" => Level.Critical,
                _ => Level.Unknown
            };
            _verdictIcon.Kind = CheckStrip.IconOf(level);
            _verdictIcon.SetResourceReference(Icon.ForegroundProperty, CheckStrip.BrushOf(level));
            var when = DateTime.TryParse(report.CreatedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d)
                ? " em " + d.ToLocalTime().ToString("dd/MM 'às' HH:mm", Fmt.Culture) : "";
            _verdictTitle.Text = $"{Word(report.Verdict.Result)} — fase de {report.Phase}{when}.";
            _reasons.Text = report.Verdict.Reasons.Count > 0
                ? string.Join("\n", report.Verdict.Reasons.Select(r => "• " + r))
                : "Nenhuma ressalva: temperatura, discos e Windows dentro do esperado.";
            _verdictBox.Visibility = Visibility.Visible;
        }

        private static string Word(string result) => result switch
        {
            "aprovado" => "Aprovado",
            "atencao" => "Aprovado com ressalvas",
            "reprovado" => "Reprovado",
            _ => "Sem veredito"
        };
    }
}
