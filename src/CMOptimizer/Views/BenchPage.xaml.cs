using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using CMOptimizer.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views
{
    /// <summary>
    /// A página dos técnicos: as etapas do atendimento na ordem do trabalho, com o estado de cada
    /// uma à vista. Nesta fase as abas são o esqueleto; os serviços de cada etapa entram depois e
    /// dirigem o quadro pelo <see cref="BenchFlow"/>.
    /// </summary>
    public partial class BenchPage : PageBase
    {
        /// <summary>O app abriu com --bancada: só assim a página existe no menu.</summary>
        public static bool Enabled { get; set; }

        private readonly BenchFlow _flow;
        private readonly TabView[] _tabs;

        public BenchPage()
        {
            InitializeComponent();
            _flow = new BenchFlow(Path.Combine(AppPaths.Data, "bancada", "atendimento.json"));
            StepsBar.Items = string.Join("|", _flow.Steps.Select(s => s.Title));
            _tabs = _flow.Steps.Select(BuildTab).ToArray();
            foreach (var t in _tabs) TabHost.Children.Add(t.Root);
            StepsBar.Changed += i => { for (int t = 0; t < _tabs.Length; t++) _tabs[t].Root.Visibility = t == i ? Visibility.Visible : Visibility.Collapsed; };
            // Na fase seguinte os serviços avisam de outras linhas; o desenho fica na linha da tela.
            _flow.Changed += s => { if (Dispatcher.CheckAccess()) Paint(s); else Dispatcher.BeginInvoke(new Action(() => Paint(s))); };
            foreach (var s in _flow.Steps) Paint(s);
            ShowStarted();
            ShortHeader(Head);
        }

        public override void OnShow(string? argument) =>
            StepsBar.Select(argument != null && _flow.IndexOf(argument) >= 0 ? _flow.IndexOf(argument) : Math.Max(0, StepsBar.Selected));

        private async void NewClick(object sender, RoutedEventArgs e) => await Do((UIElement)sender, async () =>
        {
            if (!await Shell.Ask("Novo atendimento", "O quadro de etapas volta ao começo, para o próximo PC.", "Começar")) return;
            _flow.Reset();
            ShowStarted();
            Toast("Quadro zerado para o próximo atendimento.");
        });

        private void ShowStarted() => StartedText.Text = "Atendimento de " + _flow.StartedAt.ToString("dd/MM 'às' HH:mm", Fmt.Culture);

        /// <summary>Leva o estado de uma etapa para a aba dela e para a fileira de cima.</summary>
        private void Paint(BenchStep step)
        {
            var (icon, brush, text) = step.State switch
            {
                BenchState.Running => ("clock.fill", "Attention", "Executando agora..."),
                BenchState.Done => ("check-circle.fill", "Ok", "Concluída."),
                BenchState.Error => ("x-circle.fill", "Critical", "Terminou com erro."),
                _ => ("circle", "Text3", "Ainda não executada.")
            };
            int i = _flow.IndexOf(step.Id);
            StepsBar.SetState(i, icon, brush, step.State == BenchState.Error ? step.Error : null);
            var tab = _tabs[i];
            tab.StateIcon.Kind = icon;
            tab.StateIcon.SetResourceReference(Icon.ForegroundProperty, brush);
            tab.StateText.Text = text;
            tab.ErrorText.Text = step.Error;
            tab.ErrorBox.Visibility = step.State == BenchState.Error ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>Monta o esqueleto de uma aba: o que a etapa fará, o estado e o erro com "Tentar de novo".</summary>
        private TabView BuildTab(BenchStep step)
        {
            var body = new StackPanel();
            body.Children.Add(new TextBlock { Style = (Style)FindResource("H2"), Text = step.Title, TextWrapping = TextWrapping.Wrap });
            body.Children.Add(new TextBlock { Style = (Style)FindResource("Muted"), Text = Describe(step.Id), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });

            var stateIcon = new Icon { Size = 16, Margin = new Thickness(0, 0, 8, 0) };
            var stateText = new TextBlock { Style = (Style)FindResource("Body"), VerticalAlignment = VerticalAlignment.Center };
            var stateRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
            stateRow.Children.Add(stateIcon);
            stateRow.Children.Add(stateText);
            body.Children.Add(stateRow);

            var errorText = new TextBlock { Style = (Style)FindResource("Body"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            var retry = new Button { Content = "Tentar de novo", Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            // Por enquanto voltar a executar só reabre a etapa; o serviço dela assume este botão depois.
            retry.Click += (_, _) => _flow.Start(step.Id);
            var errorRow = new DockPanel();
            DockPanel.SetDock(retry, Dock.Right);
            errorRow.Children.Add(retry);
            errorRow.Children.Add(errorText);
            var errorBox = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed, Child = errorRow };
            errorBox.SetResourceReference(Border.BackgroundProperty, "CriticalSoft");
            body.Children.Add(errorBox);

            // Por referência de recurso: as medidas trocam junto com a janela completa ou compacta.
            var card = new Border { Child = body };
            card.SetResourceReference(Border.PaddingProperty, "CardPad");
            card.SetResourceReference(StyleProperty, "Panel");
            var page = new StackPanel();
            page.SetResourceReference(MarginProperty, "InnerPad");
            page.Children.Add(card);
            var root = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Visibility = Visibility.Collapsed, Content = page };
            return new TabView(root, stateIcon, stateText, errorBox, errorText);
        }

        private static string Describe(string id) => id switch
        {
            BenchFlow.Winget => "Confere se o winget existe e funciona neste PC; se não funcionar, garante a instalação antes do agente.",
            BenchFlow.Agent => "Instala ou dispara o GLPI Agent com a TAG escolhida e acerta no GLPI o nome do computador e o técnico encarregado.",
            BenchFlow.Server => "Conecta ao servidor de arquivos com o login do técnico, sem gravar a senha, e desconecta sozinho ao concluir.",
            BenchFlow.Run => "Mede o PC ocioso, estressa processador, placa de vídeo e discos, e verifica o Windows com DISM e SFC.",
            _ => "Mostra o que será enviado e grava o resultado do atendimento no computador correspondente do GLPI."
        };

        /// <summary>Os pedaços de uma aba que mudam com o estado.</summary>
        private sealed class TabView
        {
            public ScrollViewer Root { get; }
            public Icon StateIcon { get; }
            public TextBlock StateText { get; }
            public Border ErrorBox { get; }
            public TextBlock ErrorText { get; }
            public TabView(ScrollViewer root, Icon stateIcon, TextBlock stateText, Border errorBox, TextBlock errorText)
            { Root = root; StateIcon = stateIcon; StateText = stateText; ErrorBox = errorBox; ErrorText = errorText; }
        }
    }
}
