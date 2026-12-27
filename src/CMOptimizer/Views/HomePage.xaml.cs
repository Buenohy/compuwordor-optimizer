using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using CMOptimizer.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views
{
    public partial class HomePage : PageBase
    {
        private IDisposable? _live;
        private bool _busy;
        private Task _load = Task.CompletedTask;
        private DateTime _numbersAt = DateTime.MinValue;

        public HomePage() => InitializeComponent();

        public override void OnShow(string? argument)
        {
            Header.Title = Person.Greeting(DateTime.Now);
            Header.Description = $"{Environment.MachineName}, {S.Windows.Name}. Ligado há {Fmt.Duration(TimeSpan.FromMilliseconds(PcInfo.Uptime()))}.";
            if (_live == null)
            {
                S.Live.Changed += LiveLater;
                _live = S.Live.Watch(ping: true);
            }
            ShowLive();
            ShowCare();
            ShowSteps();
            S.Care.Changed -= Later;
            S.Care.Changed += Later;
            ShowReport(HealthReport.Last());
            S.Game.Changed -= GameLater;
            S.Game.Changed += GameLater;
            ShowGame();
            if (_load.IsCompleted && (DateTime.Now - _numbersAt).TotalSeconds > 45) _load = LoadNumbers();
            else if (_load.IsCompleted) _load = LoadTurbo(); // os ajustes mudam em outras páginas
        }

        public override void OnHide()
        {
            S.Live.Changed -= LiveLater;
            _live?.Dispose();
            _live = null;
            S.Care.Changed -= Later;
            S.Game.Changed -= GameLater;
        }

        internal override Task Ready() => _load;

        // ---------- ao vivo ----------

        private void LiveLater() => Dispatcher.BeginInvoke(new Action(() => { if (_live != null && !_busy) ShowLive(); }));

        private static string Pct(double v) => Fmt.Percent(v);

        private void ShowLive()
        {
            var l = S.Live;
            void One(LiveTile t, LiveTrack track, double warn)
            {
                if (track.Now != null) t.Visibility = Visibility.Visible;
                t.Number = track.Now is { } v ? Pct(v) : "...";
                t.Show(track.History, warn, Pct);
            }
            One(CpuTile, l.Cpu, .9);
            One(GpuTile, l.Gpu, .98);
            One(MemoryTile, l.Memory, .9);
            One(DiskTile, l.Disk, .95);
            var m = l.LastMemory.Total > 0 ? l.LastMemory : MemoryInfo.Read();
            if (l.Memory.Now == null) MemoryTile.Number = Pct(m.UsedFraction);
            MemoryTile.Detail = $"{Fmt.Bytes(m.Used)} de {Fmt.Bytes(m.Total)}";
            if (CpuTile.Detail.Length == 0) CpuTile.Detail = "Em uso agora";
            if (GpuTile.Detail.Length == 0) GpuTile.Detail = "Em uso agora";
            DiskTile.Detail = l.Disk.Now switch { > .95 => "Trabalhando no limite", < .01 => "Parado", _ => "Lendo e gravando" };

            // A internet não tem cem por cento: 200 ms enche a coluna.
            var ping = l.Ping.History.Select(v => v / 200).ToArray();
            bool lost = l.Silent >= 3 || l.Ping.History.Any(v => v != null); // antes disso, ainda pode estar vindo a primeira resposta
            PingTile.Number = l.Ping.Now is { } ms ? Fmt.Ms(ms) : lost ? "sem resposta" : "...";
            PingTile.Show(ping, .5, v => Fmt.Ms(v * 200));
            PingTile.Detail = l.Ping.Now switch { null => lost ? "O teste não voltou" : "Medindo", < 40 => "Rápido", < 100 => "Normal", _ => "Lento" };
        }

        // ---------- memória ----------

        internal static List<BlockSlice> Slices(MemoryInfo m) => new()
        {
            new BlockSlice("Programas e Windows", Fmt.Bytes(m.Used), m.Used, "Block1"),
            new BlockSlice("Cache do Windows", Fmt.Bytes(m.Cached), m.Cached, "Block2"),
            new BlockSlice("Livre", Fmt.Bytes(m.Free), m.Free, "BlockEmpty", true)
        };

        private void Later() => Dispatcher.BeginInvoke(new Action(ShowCare));
        private void GameLater() => Dispatcher.BeginInvoke(new Action(ShowGame));

        private void ShowGame() => GameRow.Tag = S.Game.Now is { } g ? "Jogando " + g.Name : Settings.GameMode ? "Ligado" : "Desligado";

        private void ShowCare()
        {
            CareButton.Content = CarePage.Line();
            CareButton.SetResourceReference(ForegroundProperty, Settings.SmartBoost ? "Accent" : "Text2");
        }

        /// <summary>Legenda do mapa: um bloco da cor, o nome e o tamanho.</summary>
        internal static void FillLegend(Panel panel, IReadOnlyList<BlockSlice> slices, FrameworkElement owner)
        {
            // Reaproveita os textos para não piscar a cada atualização.
            if (panel.Children.Count != slices.Count)
            {
                panel.Children.Clear();
                foreach (var s in slices)
                {
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 22, 2) };
                    var box = new Rectangle { Width = 11, Height = 11, RadiusX = 2, RadiusY = 2, VerticalAlignment = VerticalAlignment.Center };
                    if (s.Empty) { box.StrokeThickness = 1; box.SetResourceReference(Shape.StrokeProperty, "LineStrong"); }
                    else box.SetResourceReference(Shape.FillProperty, s.Brush);
                    row.Children.Add(box);
                    row.Children.Add(new TextBlock { Style = (Style)owner.FindResource("Muted"), Margin = new Thickness(8, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
                    row.Children.Add(new TextBlock { Style = (Style)owner.FindResource("Number"), FontSize = 14, VerticalAlignment = VerticalAlignment.Center });
                    panel.Children.Add(row);
                }
            }
            for (int i = 0; i < slices.Count; i++)
            {
                var row = (StackPanel)panel.Children[i];
                ((TextBlock)row.Children[1]).Text = slices[i].Name;
                ((TextBlock)row.Children[2]).Text = slices[i].Text;
            }
        }

        private async void BoostClick(object sender, RoutedEventArgs e) => await Do(BoostButton, async () =>
        {
            _busy = true;
            BoostButton.Content = "Otimizando...";
            try
            {
                var r = await BoostService.Run(Settings);
                ShowLive();
                Sounds.Play(Sounds.Done);
                Toast(Describe(r));
                await LoadNumbers();
            }
            finally { BoostButton.Content = "Otimizar agora"; _busy = false; }
        });

        internal static string Describe(BoostResult r)
        {
            bool memory = r.MemoryFreed > 50L << 20, temp = r.TempFreed > 0;
            if (memory && temp) return $"{Fmt.Bytes(r.MemoryFreed)} de memória e {Fmt.Bytes(r.TempFreed)} de temporários liberados.";
            if (memory) return $"{Fmt.Bytes(r.MemoryFreed)} de memória liberados.";
            if (temp) return $"{Fmt.Bytes(r.TempFreed)} de temporários apagados. A memória já estava em ordem.";
            return "Nada para liberar agora: a memória já estava em ordem.";
        }

        // ---------- comece por aqui ----------

        private void ShowSteps()
        {
            var list = FirstSteps.List;
            int done = list.Count(x => x.IsDone);
            StepsBox.Visibility = Settings.FirstStepsHidden || done == list.Count ? Visibility.Collapsed : Visibility.Visible;
            StepsText.Text = done == 0 ? "" : $"{done} de {list.Count} feitos";
            Steps.Children.Clear();
            foreach (var x in list)
            {
                var b = new Button { Style = (Style)FindResource("Step"), Content = x.Title, CommandParameter = x.Page, Tag = x.IsDone ? "feito" : null };
                Ui.SetIcon(b, x.IsDone ? "check-circle.fill" : x.Icon);
                System.Windows.Automation.AutomationProperties.SetName(b, x.Title + (x.IsDone ? ", feito" : ""));
                b.Click += GoClick;
                Steps.Children.Add(b);
            }
        }

        private void HideStepsClick(object sender, RoutedEventArgs e) { Settings.FirstStepsHidden = true; Settings.Save(); ShowSteps(); }

        // ---------- turbo ----------

        private async Task LoadTurbo()
        {
            var goal = Settings.Goal;
            var plan = await Task.Run(() => new TurboPlan(S, PcInfo.Read(S), goal));
            int todo = plan.ToDo.Count;
            TurboText.Text = todo == 0 ? "Tudo aplicado para o seu objetivo" : Fmt.Count(todo, "ajuste para fazer neste PC", "ajustes para fazer neste PC");
            var items = plan.Items.Where(i => i.Weight == TurboWeight.Suggested || i.Done).ToList();
            TurboStrip.Show(items.Select(i => (Level?)(i.Done ? Level.Ok : Level.Info)).ToList(), items.Select(i => i.Title + (i.Done ? ": aplicado" : ": para fazer")).ToList());
        }

        // ---------- exame ----------

        private void ShowReport(HealthReport? r)
        {
            Problems.Children.Clear();
            if (r == null || r.Items.Count == 0)
            {
                ExamText.Text = "Você ainda não examinou este PC";
                Strip.Show(Enumerable.Repeat<Level?>(null, S.Health.CheckCount).ToList(), new string[0]);
                return;
            }
            Strip.Show(r.Items.Select(i => (Level?)i.Value).ToList(), r.Items.Select(i => $"{i.Title}: {i.Detail}").ToList());
            var bad = r.Problems;
            ExamText.Text = r.Headline + ", " + Fmt.When(r.Date);
            foreach (var p in bad.Take(4)) Problems.Children.Add(HealthPage.ProblemRow(p, this, compact: true));
            if (bad.Count == 0)
                Problems.Children.Add(new TextBlock { Style = (Style)FindResource("Muted"), Text = "Nenhum ponto precisa da sua atenção.", Margin = new Thickness(0, 8, 0, 0) });
        }

        private async void ExamClick(object sender, RoutedEventArgs e) => await Do(ExamButton, async () =>
        {
            Problems.Children.Clear();
            ExamText.Text = "Examinando...";
            var levels = new Level?[S.Health.CheckCount];
            var names = new string[levels.Length];
            Strip.Show(levels, new string[0]);
            var r = await S.Health.Run((i, item) => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (i >= levels.Length) return;
                levels[i] = item.Value;
                names[i] = item.Title;
                Strip.Show(levels, names);
            })), CancellationToken.None);
            ShowReport(r);
        });

        // ---------- números ----------

        private async Task LoadNumbers()
        {
            _numbersAt = DateTime.Now;
            HeatRow.Tag ??= "Lendo...";
            var heat = S.Heat.Once().ContinueWith(t => Dispatcher.BeginInvoke(new Action(() => ShowHeat(t.Status == TaskStatus.RanToCompletion ? t.Result : new List<HeatReading>()))));
            DriverRow.Tag = DriverCheck.LastResult(AppPaths.DriversFile) is not { } d ? "Comparar" : d.Outdated == 0 ? "Em dia" : Fmt.Count(d.Outdated, "desatualizado", "desatualizados");

            var v = await Task.Run(() => DiskInfo.System());
            if (v != null) { DiskRow.Content = "Disco " + v.Root.TrimEnd('\\'); DiskRow.Tag = Fmt.Bytes(v.Free) + " livres"; }

            await LoadTurbo();
            var start = await Task.Run(() => S.Startup.Apps().Count(a => a.Enabled));
            StartRow.Tag = Fmt.Count(start, "app", "apps");

            var back = await Task.Run(() => ProcessService.Read().Count(g => g.Kind == ProcKind.Background));
            BackRow.Tag = Fmt.Count(back, "app", "apps");

            TempRow.Tag ??= "Medindo...";
            var temp = await Task.Run(() =>
            {
                long total = 0;
                foreach (var t in CleanCatalog.Build().Where(t => !t.IsRecycleBin && (t.Default || Settings.CleanSelection.TryGetValue(t.Id, out var on) && on)))
                {
                    Cleaner.Scan(t, CancellationToken.None);
                    if (t.CanClean) total += t.Bytes;
                }
                return total;
            });
            TempRow.Tag = temp == 0 ? "Limpo" : Fmt.Bytes(temp);
        }

        private void ShowHeat(List<HeatReading> items)
        {
            var worst = items.Where(r => r.Now != null).OrderByDescending(r => r.Level).FirstOrDefault();
            string Of(HeatKind k) => items.FirstOrDefault(i => i.Kind == k && i.Now != null) is { } r ? HeatReading.Text(r.Now!.Value) + (r.Level is Level.Attention or Level.Critical ? ", " + r.State.ToLower(Fmt.Culture) : "") : "Em uso agora";
            CpuTile.Detail = Of(HeatKind.Cpu);
            GpuTile.Detail = Of(HeatKind.Gpu);
            HeatRow.Tag = worst == null ? "Ver" : worst.Level > Level.Info && worst.Level != Level.Unknown ? $"{worst.Short} {HeatReading.Text(worst.Now!.Value)}, {worst.State.ToLower(Fmt.Culture)}" : HeatMonitor.Line(items, 2);
        }

        private void GoClick(object sender, RoutedEventArgs e) => Shell.Go((string)((Button)sender).CommandParameter);
        private void ShotClick(object sender, RoutedEventArgs e) => ToolsPage.Capture();
    }
}
