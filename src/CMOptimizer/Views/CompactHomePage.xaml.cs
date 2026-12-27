using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CMOptimizer.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views
{
    /// <summary>Início da janela compacta: a memória, o botão Otimizar e um cartão com o número de cada parte.</summary>
    public partial class CompactHomePage : PageBase
    {
        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
        private bool _busy;
        private Task _load = Task.CompletedTask;
        private DateTime _numbersAt = DateTime.MinValue;

        public CompactHomePage()
        {
            InitializeComponent();
            _timer.Tick += (_, _) => { if (!_busy) ShowMemory(false); };
        }

        public override void OnShow(string? argument)
        {
            ShowMemory(false);
            ShowCare();
            _timer.Start();
            S.Care.Changed -= Later;
            S.Care.Changed += Later;
            ShowExam(HealthReport.Last());
            S.Game.Changed -= GameLater;
            S.Game.Changed += GameLater;
            ShowGame();
            if (_load.IsCompleted && (DateTime.Now - _numbersAt).TotalSeconds > 45) _load = LoadNumbers();
        }

        public override void OnHide() { _timer.Stop(); S.Care.Changed -= Later; S.Game.Changed -= GameLater; }
        internal override Task Ready() => _load;

        private void Later() => Dispatcher.BeginInvoke(new Action(ShowCare));
        private void GameLater() => Dispatcher.BeginInvoke(new Action(ShowGame));
        private void ShowGame() => GameCard.Tag = S.Game.Now != null ? "Jogando agora" : Settings.GameMode ? "Ligado" : "Desligado";

        private void ShowMemory(bool sweep)
        {
            var m = MemoryInfo.Read();
            if (m.Total == 0) return;
            Map.Show(HomePage.Slices(m), sweep);
            MemoryText.Text = $"{Fmt.Bytes(m.Used)} de {Fmt.Bytes(m.Total)}";
            MemoryNumber.Text = Fmt.Percent(m.UsedFraction);
        }

        private void ShowCare()
        {
            CareButton.Content = CarePage.Line();
            CareButton.SetResourceReference(ForegroundProperty, Settings.SmartBoost ? "Accent" : "Text2");
        }

        private void ShowExam(HealthReport? r)
        {
            bool none = r == null || r.Items.Count == 0;
            var bad = none ? 0 : r!.Problems.Count;
            Ui.SetCaption(ExamCard, none ? "Este PC" : "Feito " + Fmt.When(r!.Date));
            ExamCard.Tag = none ? "Ainda não examinado" : bad == 0 ? "Tudo em ordem" : Fmt.Count(bad, "ponto a ver", "pontos a ver");
            ExamCard.SetResourceReference(ForegroundProperty, bad > 0 ? "Attention" : "Accent");
        }

        private async Task LoadNumbers()
        {
            _numbersAt = DateTime.Now;
            var heat = S.Heat.Once().ContinueWith(t => Dispatcher.BeginInvoke(new Action(() => ShowHeat(t.Status == TaskStatus.RanToCompletion ? t.Result : new System.Collections.Generic.List<HeatReading>()))));
            var v = await Task.Run(() => DiskInfo.System());
            if (v != null)
            {
                Ui.SetCaption(CleanCard, "Livre em " + v.Root.TrimEnd('\\'));
                CleanCard.Tag = $"{Fmt.Bytes(v.Free)} de {Fmt.Bytes(v.Total)}";
                CleanCard.SetResourceReference(ForegroundProperty, v.Room == DiskRoom.Fine ? "Accent" : "Attention");
            }
            var goal = Settings.Goal;
            int todo = await Task.Run(() => new TurboPlan(S, PcInfo.Read(S), goal).ToDo.Count);
            TurboCard.Tag = todo == 0 ? "Tudo aplicado" : todo + " para fazer";
            var start = await Task.Run(() => S.Startup.Apps().Count(a => a.Enabled));
            StartCard.Tag = Fmt.Count(start, "aplicativo", "aplicativos");
            var back = await Task.Run(() => ProcessService.Read().Count(g => g.Kind == ProcKind.Background));
            ProcessCard.Tag = Fmt.Count(back, "aplicativo", "aplicativos");
            var temp = await Task.Run(() => CareCleaner.MeasureTemp(CancellationToken.None));
            TempNumber.Text = temp < 1 << 20 ? "Limpo" : Fmt.Bytes(temp);
        }

        /// <summary>O número é o do processador; sem ele, o da placa de vídeo ou do disco. O que estiver quente demais passa na frente.</summary>
        private void ShowHeat(System.Collections.Generic.List<HeatReading> items)
        {
            var r = items.Where(x => x.Now != null).OrderBy(x => x.Level is Level.Attention or Level.Critical ? 0 : 1).ThenBy(x => x.Kind switch { HeatKind.Cpu => 0, HeatKind.Gpu => 1, HeatKind.Memory => 3, _ => 2 }).FirstOrDefault();
            HeatNumber.Text = r == null ? "Ver" : HeatReading.Text(r.Now!.Value);
            HeatName.Text = r == null ? "Temperatura" : r.Kind switch { HeatKind.Cpu => "Processador", HeatKind.Gpu => "Vídeo", _ => r.Title };
            HeatNumber.SetResourceReference(TextBlock.ForegroundProperty, r?.Level switch { Level.Critical => "Critical", Level.Attention => "Attention", _ => "Text" });
        }

        private async void BoostClick(object sender, RoutedEventArgs e) => await Do(BoostButton, async () =>
        {
            _busy = true;
            BoostButton.Content = "Otimizando...";
            try
            {
                var r = await BoostService.Run(Settings);
                ShowMemory(true);
                Toast(HomePage.Describe(r));
                await LoadNumbers();
            }
            finally { BoostButton.Content = "Otimizar agora"; _busy = false; }
        });

        private void GoClick(object sender, RoutedEventArgs e) => Shell.Go((string)((Button)sender).CommandParameter);
        private void ShotClick(object sender, RoutedEventArgs e) => ToolsPage.Capture();
    }
}
