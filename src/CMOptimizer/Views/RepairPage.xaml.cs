using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using CMOptimizer.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views
{
    public partial class RepairPage : PageBase
    {
        private CancellationTokenSource? _cts;
        private bool _running;
        private Task _load = Task.CompletedTask;

        public RepairPage()
        {
            InitializeComponent();
            TabBar.Changed += i =>
            {
                TaskbarTab.Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed;
                SystemTab.Visibility = i == 1 ? Visibility.Visible : Visibility.Collapsed;
                HistoryTab.Visibility = i == 2 ? Visibility.Visible : Visibility.Collapsed;
                if (i == 0) _load = ShowTaskbar();
                if (i == 2) ShowHistory();
            };
            TitleFromTabs(Head, TabBar, "Barra de tarefas", "Consertar o Windows", "Mudanças feitas");
            PointRow.Admin = !Elevation.IsAdmin;
            // Só do Windows 10 em diante o Iniciar e a barra são pacotes que dá para registrar de novo.
            if (!S.Windows.Is10) { DeepRow.Visibility = Visibility.Collapsed; TrayRow.Last = true; }
            BuildJobs();
            Loaded += (_, _) => { S.History.Changed -= HistoryChanged; S.History.Changed += HistoryChanged; };
            Unloaded += (_, _) => S.History.Changed -= HistoryChanged;
        }

        private void HistoryChanged() => Dispatcher.BeginInvoke(new Action(() => { if (TabBar.Selected == 2) ShowHistory(); }));

        public override void OnShow(string? argument) => TabBar.Select(argument switch { "sistema" => 1, "mudancas" => 2, "barra" => 0, _ => Math.Max(0, TabBar.Selected) });
        internal override Task Ready() => _load;

        // ---------- barra de tarefas ----------

        private async Task ShowTaskbar()
        {
            var changed = TaskbarRepair.Changed(S.Registry, S.Windows);
            ChangedTitle.Text = changed.Count == 0 ? "A barra está no padrão do Windows" : changed.Count == 1 ? "1 item fora do padrão" : $"{changed.Count} itens fora do padrão";
            ChangedText.Text = changed.Count == 0 ? "Posição, pesquisa, botões e agrupamento." : "Se foi você que mudou, não precisa fazer nada.";
            RestoreButton.Visibility = changed.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            ChangedList.Children.Clear();
            foreach (var c in changed)
            {
                var line = new TextBlock { Style = (Style)FindResource("Body"), Margin = new Thickness(0, 6, 0, 0) };
                line.Inlines.Add(new System.Windows.Documents.Run(c.Title + ": ") { Foreground = Paint("Text2") });
                line.Inlines.Add(new System.Windows.Documents.Run(c.Current));
                line.Inlines.Add(new System.Windows.Documents.Run($"  (padrão: {c.Default.ToLower(Fmt.Culture)})") { Foreground = Paint("Text3") });
                ChangedList.Children.Add(line);
            }
            var mods = await Task.Run(() => TaskbarRepair.InstalledModders(S.Apps.Desktop()));
            Modders.Children.Clear();
            for (int i = 0; i < mods.Count; i++)
            {
                var b = new Button { Content = "Ver em Aplicativos" };
                b.Click += (_, _) => Shell.Go("aplicativos");
                Modders.Children.Add(new Row { Icon = "warning", Title = mods[i], Description = "Pode ser a causa se a barra quebrou depois de uma atualização do Windows.", Content = b, Last = i == mods.Count - 1 });
            }
            ModderBox.Visibility = mods.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void RestoreClick(object sender, RoutedEventArgs e) => await Do(RestoreButton, async () =>
        {
            await Task.Run(() => TaskbarRepair.Restore(S.History, S.Windows));
            await TaskbarRepair.RestartExplorer();
            Toast("Barra de tarefas no padrão. Dá para desfazer em Mudanças feitas.");
            await ShowTaskbar();
        });

        private async void ExplorerClick(object sender, RoutedEventArgs e) => await Do((UIElement)sender, async () => { await TaskbarRepair.RestartExplorer(); S.Tweaks.ClearPending(ApplyWhen.Explorer); Toast("Explorador reiniciado."); });
        private async void IconsClick(object sender, RoutedEventArgs e) => await Do((UIElement)sender, async () => { await TaskbarRepair.RebuildIconCache(); Toast("Cache de ícones recriado."); });
        private async void TrayClick(object sender, RoutedEventArgs e) => await Do((UIElement)sender, async () => { await TaskbarRepair.ResetTrayIcons(S.History); Toast("Bandeja limpa. Os ícones reaparecem conforme os programas abrem."); });

        private async void DeepClick(object sender, RoutedEventArgs e)
        {
            if (!await Shell.Ask("Registrar o Iniciar e a barra de novo?", "Leva cerca de um minuto. A barra some e volta durante o processo.", "Registrar de novo")) return;
            await Do((UIElement)sender, async () => { Toast("Registrando os componentes...", "hourglass", "Info"); await TaskbarRepair.Reregister(); Toast("Componentes registrados. Teste o menu Iniciar."); });
        }

        // ---------- sistema ----------

        private void BuildJobs()
        {
            var jobs = RepairService.Jobs(S.Windows);
            for (int i = 0; i < jobs.Count; i++)
            {
                var j = jobs[i];
                var b = new Button { Content = "Reparar" };
                b.Click += async (_, _) => await RunJob(j);
                Jobs.Children.Add(new Row { Icon = j.Icon, Title = j.Title, Description = j.Description, Admin = j.NeedsAdmin && !Elevation.IsAdmin, Content = b, Last = i == jobs.Count - 1 });
            }
        }

        private async Task RunJob(RepairJob j)
        {
            if (_running) { Warn("Espere o reparo atual terminar."); return; }
            if (j.NeedsAdmin && !await NeedAdmin(j.Title, "reparo/sistema")) return;
            if (j.Confirm != null && !await Shell.Ask(j.Title, j.Confirm, "Continuar")) return;
            _running = true;
            var ct = Tasks.Restart(ref _cts);
            JobBox.Visibility = JobProgress.Visibility = JobStop.Visibility = Visibility.Visible;
            JobTitle.Text = j.Title;
            JobText.Text = "Começando";
            JobProgress.Value = null;
            SystemTab.ScrollToTop();
            try
            {
                var text = await j.Run((p, line) => Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!_running) return;
                    if (p != null) JobProgress.Value = p;
                    if (line != null) JobText.Text = p != null ? Fmt.Percent(p.Value) + " concluído" : line;
                })), ct);
                if (j.Id is "sfc" or "dism") S.SystemCheck.Forget();
                JobText.Text = text;
                Toast(text);
            }
            catch (OperationCanceledException) { JobText.Text = "Interrompido."; }
            catch (Exception ex) { Log.Error("Reparo " + j.Id, ex); JobText.Text = ex.GetBaseException().Message; Warn("O reparo não terminou."); }
            finally { _running = false; JobProgress.Visibility = JobStop.Visibility = Visibility.Collapsed; }
        }

        private void JobStopClick(object sender, RoutedEventArgs e) => _cts?.Cancel();

        private async void PointClick(object sender, RoutedEventArgs e)
        {
            if (!await NeedAdmin("Criar um ponto de restauração", "reparo/sistema")) return;
            await Do(PointButton, async () =>
            {
                PointButton.Content = "Criando...";
                try
                {
                    var error = await RestorePoints.Create("Compuword Optimizer: ponto manual");
                    if (error == null) Toast("Ponto de restauração criado.");
                    else if (await Shell.Ask("O ponto não foi criado", error, "Abrir Proteção do Sistema", false, null, "Fechar")) Runner.TryOpen("SystemPropertiesProtection.exe");
                }
                finally { PointButton.Content = "Criar ponto"; }
            });
        }

        private void PointOpenClick(object sender, RoutedEventArgs e) => Runner.TryOpen("rstrui.exe");

        // ---------- histórico ----------

        private void ShowHistory()
        {
            var list = S.History.Records;
            History.Children.Clear();
            for (int i = 0; i < list.Count; i++)
            {
                var r = list[i];
                var b = new Button { Content = "Desfazer" };
                Ui.SetIcon(b, "arrow-counter-clockwise");
                b.Click += async (_, _) => await Undo(r, b);
                History.Children.Add(new Row { Title = r.Title, Description = Fmt.When(r.Date), Admin = r.NeedsAdmin && !Elevation.IsAdmin, Content = b, Last = i == list.Count - 1 });
            }
            HistoryPanel.Visibility = HistoryHead.Visibility = list.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            HistoryEmpty.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Ui.SetAdmin(UndoAllButton, list.Any(r => r.NeedsAdmin) && !Elevation.IsAdmin);
        }

        private async Task Undo(ChangeRecord r, Button b)
        {
            if (r.NeedsAdmin && !await NeedAdmin("Desfazer esta mudança", "reparo/mudancas")) return;
            await Do(b, async () => { await Task.Run(() => S.History.Undo(r.Id)); Toast("Desfeito: " + r.Title + "."); });
            ShowHistory();
        }

        private async void UndoAllClick(object sender, RoutedEventArgs e)
        {
            var list = S.History.Records;
            if (list.Any(r => r.NeedsAdmin) && !await NeedAdmin("Desfazer todas as mudanças", "reparo/mudancas")) return;
            if (!await Shell.Ask($"Desfazer {Fmt.Count(list.Count, "mudança", "mudanças")}?", "Tudo que o Compuword Optimizer mudou volta a ser como era antes, inclusive itens da inicialização.", "Desfazer tudo")) return;
            await Do(UndoAllButton, async () =>
            {
                var failed = await Task.Run(() => S.History.UndoAll());
                if (failed.Count == 0) Toast("Tudo voltou a ser como era.");
                else Warn($"{Fmt.Count(failed.Count, "mudança não voltou", "mudanças não voltaram")}: {failed[0].Error.GetBaseException().Message}");
            });
            ShowHistory();
        }
    }
}
