using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using CMOptimizer.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;
using CMOptimizer.Views.Bench;

namespace CMOptimizer.Views
{
    /// <summary>
    /// A página dos técnicos: as etapas do atendimento na ordem do trabalho, com o estado de cada
    /// uma à vista. As abas vivem em Views\Bench e o que elas compartilham, no <see cref="BenchContext"/>.
    /// </summary>
    public partial class BenchPage : PageBase
    {
        /// <summary>O app abriu com --bancada: só assim a página existe no menu.</summary>
        public static bool Enabled { get; set; }

        private static BenchContext? _context;

        /// <summary>O atendimento é um só no app: trocar de página não perde corrida, conexões nem escolhas.</summary>
        internal static BenchContext Context
        {
            get
            {
                if (_context == null)
                {
                    var folder = Path.Combine(AppPaths.Data, "bancada");
                    // A etapa Notebook só existe em notebook (seção 13); a leitura do PcInfo é cacheada.
                    _context = new BenchContext(new BenchFlow(Path.Combine(folder, "atendimento.json"),
                            notebook: PcInfo.Read(AppServices.Current).IsLaptop),
                        folder, Path.Combine(AppContext.BaseDirectory, "ferramentas-bancada"))
                    { GlpiOpener = GlpiLogin.Ask };
                    // Sessão anterior que caiu no susto pode ter deixado perfil Wi-Fi com senha de
                    // cliente no Windows: a varredura apaga os do app. Fora da UI; falha vira aviso.
                    System.Threading.Tasks.Task.Run(WifiProbe.CleanLeftovers);
                }
                return _context;
            }
        }

        /// <summary>Na saída do app: derruba GLPI e servidor de arquivos e para os vigias.</summary>
        internal static void Shutdown()
        {
            if (_context == null) return; // a bancada nunca abriu: nenhum perfil nosso para varrer
            _context.Dispose();
            _context = null;
            // Fechar o app no meio do teste de Wi-Fi mata o "apagar o perfil" da aba (o Dispatcher
            // já parou): a varredura síncrona aqui garante que a senha não fica no PC do cliente.
            try { WifiProbe.CleanLeftovers(); }
            catch (Exception ex) { Core.Log.Warn("Varredura de perfis Wi-Fi na saída: " + ex.Message); }
            // E a chave do BitLocker não fica na área de transferência se o app fechou antes do minuto.
            Bench.BenchUi.ClearSecret();
        }

        private readonly BenchContext _ctx = Context;
        private readonly TabView[] _tabs;

        public BenchPage()
        {
            InitializeComponent();
            StepsBar.Items = string.Join("|", _ctx.Flow.Steps.Select(s => s.Title));

            var winget = new WingetTab(_ctx);
            var agent = new AgentGlpiTab(_ctx);
            var server = new ServerTab(_ctx);
            var spec = new SpecTab(_ctx);
            var bitlocker = new BitLockerTab(_ctx);
            var backup = new BackupTab(_ctx);
            var ports = new PortsTab(_ctx);
            var run = new RunTab(_ctx);
            var report = new ReportTab(_ctx);
            var logs = new LogsTab(_ctx);
            // A ordem vem de Flow.Steps, a mesma fonte do StepsBar: reordenar etapas não desalinha aba.
            var byId = new Dictionary<string, (FrameworkElement Content, Action Retry, bool InCard)>
            {
                [BenchFlow.Winget] = (winget.Root, winget.Retry, true),
                [BenchFlow.Agent] = (agent.Root, agent.Retry, true),
                [BenchFlow.Server] = (server.Root, server.Retry, true),
                [BenchFlow.Spec] = (spec.Root, spec.Retry, true),
                [BenchFlow.BitLocker] = (bitlocker.Root, bitlocker.Retry, true),
                [BenchFlow.Backup] = (backup.Root, backup.Retry, true),
                [BenchFlow.Ports] = (ports.Root, ports.Retry, true),
                [BenchFlow.Run] = (run.Root, run.Retry, false),
                [BenchFlow.Report] = (report.Root, report.Retry, true),
                [BenchFlow.Logs] = (logs.Root, logs.Retry, true)
            };
            if (_ctx.Flow.IndexOf(BenchFlow.Notebook) >= 0)
            {
                var notebook = new NotebookTab(_ctx);
                byId[BenchFlow.Notebook] = (notebook.Root, notebook.Retry, true);
            }
            _tabs = _ctx.Flow.Steps.Select(s => { var t = byId[s.Id]; return BuildTab(s, t.Content, t.Retry, t.InCard); }).ToArray();
            foreach (var t in _tabs) TabHost.Children.Add(t.Root);
            StepsBar.Changed += i => { for (int t = 0; t < _tabs.Length; t++) _tabs[t].Root.Visibility = t == i ? Visibility.Visible : Visibility.Collapsed; };
            // As etapas mudam também fora da linha da tela (corrida, vigias); o desenho fica na linha dela.
            _ctx.Flow.Changed += s => { if (Dispatcher.CheckAccess()) Paint(s); else Dispatcher.BeginInvoke(new Action(() => Paint(s))); };
            foreach (var s in _ctx.Flow.Steps) Paint(s);
            ShowStarted();
            ShortHeader(Head);
        }

        public override void OnShow(string? argument) =>
            StepsBar.Select(argument != null && _ctx.Flow.IndexOf(argument) >= 0 ? _ctx.Flow.IndexOf(argument) : Math.Max(0, StepsBar.Selected));

        private async void NewClick(object sender, RoutedEventArgs e) => await Do((UIElement)sender, async () =>
        {
            if (!await Shell.Ask("Novo atendimento", "O quadro volta ao começo para o próximo PC: conexões abertas caem e os relatórios guardados saem do kit.", "Começar")) return;
            _ctx.Reset();
            ShowStarted();
            Toast("Quadro zerado para o próximo atendimento.");
        });

        private void ShowStarted() => StartedText.Text = "Atendimento de " + _ctx.Flow.StartedAt.ToString("dd/MM 'às' HH:mm", Fmt.Culture);

        /// <summary>Leva o estado de uma etapa para a aba dela e para a fileira de cima.</summary>
        private void Paint(BenchStep step)
        {
            var (icon, brush, text) = step.State switch
            {
                BenchState.Running => ("clock.fill", "Attention", "Executando agora..."),
                BenchState.Done => ("check-circle.fill", "Ok", "Concluída."),
                BenchState.Error => ("x-circle.fill", "Critical", "Terminou com erro."),
                _ => ("circle", "Text3", step.Optional ? "Opcional: rode quando precisar." : "Ainda não executada.")
            };
            int i = _ctx.Flow.IndexOf(step.Id);
            StepsBar.SetState(i, icon, brush, step.State == BenchState.Error ? step.Error : null);
            var tab = _tabs[i];
            tab.StateIcon.Kind = icon;
            tab.StateIcon.SetResourceReference(Icon.ForegroundProperty, brush);
            tab.StateText.Text = text;
            tab.ErrorText.Text = step.Error;
            tab.ErrorBox.Visibility = step.State == BenchState.Error ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>
        /// Monta a moldura de uma aba: o que a etapa faz, o miolo dela, a linha de estado e o erro com
        /// "Tentar de novo". Miolo que traz os próprios cartões (a Corrida) entra abaixo da moldura.
        /// </summary>
        private TabView BuildTab(BenchStep step, FrameworkElement content, Action retry, bool inCard)
        {
            var body = new StackPanel();
            body.Children.Add(new TextBlock { Style = (Style)FindResource("H2"), Text = step.Title, TextWrapping = TextWrapping.Wrap });
            body.Children.Add(new TextBlock { Style = (Style)FindResource("Muted"), Text = Describe(step.Id), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
            if (inCard) body.Children.Add(content);

            var stateIcon = new Icon { Size = 16, Margin = new Thickness(0, 0, 8, 0) };
            var stateText = new TextBlock { Style = (Style)FindResource("Body"), VerticalAlignment = VerticalAlignment.Center };
            var stateRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
            stateRow.Children.Add(stateIcon);
            stateRow.Children.Add(stateText);
            body.Children.Add(stateRow);

            var errorText = new TextBlock { Style = (Style)FindResource("Body"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            var retryButton = new Button { Content = "Tentar de novo", Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            retryButton.Click += (_, _) => retry();
            var errorRow = new DockPanel();
            DockPanel.SetDock(retryButton, Dock.Right);
            errorRow.Children.Add(retryButton);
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
            if (!inCard) page.Children.Add(content);
            var root = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Visibility = Visibility.Collapsed, Content = page };
            return new TabView(root, stateIcon, stateText, errorBox, errorText);
        }

        private static string Describe(string id) => id switch
        {
            BenchFlow.Winget => "Confere se o winget existe e funciona neste PC; se não funcionar, garante a instalação antes do agente.",
            BenchFlow.Agent => "Instala ou dispara o GLPI Agent com a TAG escolhida e acerta no GLPI o nome do computador e o técnico encarregado.",
            BenchFlow.Server => "Conecta ao servidor de arquivos com o login do técnico, sem gravar a senha, e desconecta sozinho ao concluir.",
            BenchFlow.Spec => "Monta a ficha do PC para a ordem de serviço: processador, placas, memória pente a pente, discos com saúde e chave do Windows. Sai pronta para copiar e colar.",
            BenchFlow.BitLocker => "Mostra quais volumes têm BitLocker e em que estado, antes de formatar, trocar disco ou fazer backup. A chave de recuperação só aparece sob clique e não é gravada.",
            BenchFlow.Backup => "Tira a imagem VHDX dos volumes do cliente a quente (Disk2vhd) direto para o servidor, antes de intervenção arriscada. O arquivo fica no \\\\fs; ao GLPI vai só caminho, tamanho e data.",
            BenchFlow.Ports => "Valida conector por conector, guiado: USB com o pendrive do kit (velocidade negociada), jacks de áudio com presença do codec, saídas de vídeo com o monitor da bancada e o cabo de rede.",
            BenchFlow.Notebook => "O checklist físico do notebook, item a item com estado e observação: tela, câmera (só preview, nada é salvo), som, teclado ABNT2, touchpad, Wi-Fi (senha nunca fica salva) e Bluetooth.",
            BenchFlow.Run => "Mede o PC ocioso, estressa processador, placa de vídeo e discos, e verifica o Windows com DISM e SFC. Rode na entrada e de novo na saída, para comparar.",
            BenchFlow.Logs => "Consulta os erros e avisos do Windows e separa o que tem cara de hardware, explicado em bom português. Opcional: ajuda quando o defeito é intermitente.",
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
