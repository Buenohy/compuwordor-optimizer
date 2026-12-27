using System;
using System.Collections.Generic;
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
    /// <summary>Memória ao vivo: o mapa, o último minuto e os programas que mais usam.</summary>
    public partial class MemoryPage : PageBase
    {
        private static readonly int[] Minutes = { 0, 15, 30, 60 };
        private readonly DispatcherTimer _slow = new() { Interval = TimeSpan.FromSeconds(4) };
        private IDisposable? _live;
        private bool _filling = true, _busy, _reading;
        private Task _load = Task.CompletedTask;

        public MemoryPage()
        {
            InitializeComponent();
            ShortHeader(Head);
            StandbyRow.Admin = !Elevation.IsAdmin;
            _slow.Tick += (_, _) => { if (!_reading) _load = ShowTop(); };
        }

        public override void OnShow(string? argument)
        {
            _filling = true;
            EveryBox.SelectedIndex = Math.Max(0, Array.IndexOf(Minutes, Settings.MemoryEvery));
            Standby.IsChecked = Settings.BoostPurgesStandby;
            LimitRow.Description = Settings.SmartBoost && Settings.CareMemory ? $"Ligado: age quando passa de {Settings.SmartBoostRamPercent}% por mais de dois minutos." : "Desligado na otimização automática.";
            _filling = false;
            if (_live == null)
            {
                S.Live.Changed += Later;
                _live = S.Live.Watch();
            }
            ShowNow(false);
            _slow.Start();
            _load = ShowTop();
        }

        public override void OnHide()
        {
            _slow.Stop();
            S.Live.Changed -= Later;
            _live?.Dispose();
            _live = null;
        }

        internal override Task Ready() => _load;

        private void Later() => Dispatcher.BeginInvoke(new Action(() => { if (!_busy && _live != null) ShowNow(false); }));

        private void ShowNow(bool sweep)
        {
            var m = MemoryInfo.Read();
            if (m.Total == 0) return;
            var slices = HomePage.Slices(m);
            Map.Show(slices, sweep);
            HomePage.FillLegend(Legend, slices, this);
            UsedNumber.Text = Fmt.Percent(m.UsedFraction);
            UsedText.Text = $"{Fmt.Bytes(m.Used)} de {Fmt.Bytes(m.Total)} em uso";
            FreeText.Text = Fmt.Bytes(m.Available) + " disponíveis para o que você abrir";

            var history = S.Live.Memory.History;
            Wave.Show("Memória em uso", history, .9, v => Fmt.Percent(v));
            var known = history.Where(v => v != null).Select(v => v!.Value).ToList();
            PeakText.Text = known.Count < 2 ? "" : $"De {Fmt.Percent(known.Min())} a {Fmt.Percent(known.Max())}";
            WaveFrom.Text = known.Count < 55 ? "" : "Há 1 minuto";
        }

        private async Task ShowTop()
        {
            _reading = true;
            try
            {
                var list = await Task.Run(() => ProcessService.Read().Where(g => !g.Protected || g.Kind != ProcKind.Windows).OrderByDescending(g => g.Memory).Take(8).ToList());
                var total = Math.Max(1, MemoryInfo.Read().Total);
                var most = Math.Max(1, list.Count == 0 ? 1 : list[0].Memory);
                while (Top.Children.Count > list.Count) Top.Children.RemoveAt(Top.Children.Count - 1);
                for (int i = 0; i < list.Count; i++)
                {
                    if (i >= Top.Children.Count) Top.Children.Add(new UserRow(this));
                    ((UserRow)Top.Children[i]).Show(list[i], (double)list[i].Memory / most, (double)list[i].Memory / total, i == list.Count - 1);
                }
            }
            finally { _reading = false; }
        }

        /// <summary>Uma linha da lista: ícone, nome, barra e quanto da memória do PC. É reaproveitada a cada leitura, para não piscar.</summary>
        private sealed class UserRow : Border
        {
            private readonly Image _image = new() { Width = 22, Height = 22 };
            private readonly Icon _glyph = new() { Kind = "app-window", Size = 20 };
            private readonly TextBlock _name, _share, _size;
            private readonly UsageBar _bar = new() { Height = 8, VerticalAlignment = VerticalAlignment.Center };
            private string? _path = "?";

            public UserRow(FrameworkElement owner)
            {
                SetResourceReference(BorderBrushProperty, "Line");
                SetResourceReference(PaddingProperty, "ListPad");
                _glyph.SetResourceReference(Controls.Icon.ForegroundProperty, "Text3");
                _name = new TextBlock { Style = (Style)owner.FindResource("Body"), TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                _share = new TextBlock { Style = (Style)owner.FindResource("Faint"), VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right };
                _size = new TextBlock { Style = (Style)owner.FindResource("Number"), VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right };
                var g = new Grid { Height = 42 };
                foreach (var w in new[] { new GridLength(36), new GridLength(1.1, GridUnitType.Star), new GridLength(1, GridUnitType.Star), new GridLength(54), new GridLength(82) }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
                var icon = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
                icon.Children.Add(_glyph);
                icon.Children.Add(_image);
                foreach (var (e, c) in new (UIElement, int)[] { (icon, 0), (_name, 1), (_bar, 2), (_share, 3), (_size, 4) }) { Grid.SetColumn(e, c); g.Children.Add(e); }
                _name.Margin = new Thickness(0, 0, 14, 0);
                Child = g;
            }

            public void Show(ProcGroup p, double bar, double share, bool last)
            {
                BorderThickness = new Thickness(0, 0, 0, last ? 0 : 1);
                _name.Text = p.Title;
                _bar.Value = bar;
                _share.Text = share < .01 ? "" : Fmt.Percent(share);
                _size.Text = Fmt.Bytes(p.Memory);
                System.Windows.Automation.AutomationProperties.SetName(this, $"{p.Title}: {_size.Text}");
                if (_path == p.Path) return;
                _path = p.Path;
                _image.Source = null;
                _glyph.Visibility = Visibility.Visible;
                Load(p.Path);
            }

            private async void Load(string? path)
            {
                var image = await Task.Run(() => AppIcons.Get(path));
                if (path != _path || image == null) return;
                _image.Source = image;
                _glyph.Visibility = Visibility.Collapsed;
            }
        }

        // ---------- ações ----------

        private async void FreeClick(object sender, RoutedEventArgs e) => await Do(FreeButton, async () =>
        {
            _busy = true;
            FreeButton.Content = "Reduzindo...";
            try
            {
                var r = await Task.Run(() => BoostService.FreeMemory(Settings, CancellationToken.None));
                ShowNow(true);
                Sounds.Play(Sounds.Done);
                Toast(r.MemoryFreed > 50L << 20 ? $"{Fmt.Bytes(r.MemoryFreed)} de memória liberados." : "Nada para liberar agora: a memória já estava em ordem.");
                await ShowTop();
            }
            finally { FreeButton.Content = "Reduzir memória"; _busy = false; }
        });

        private void EveryChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_filling || EveryBox.SelectedIndex < 0) return;
            Settings.MemoryEvery = Minutes[EveryBox.SelectedIndex];
            Settings.Save();
            _ = S.Care.Tick(Settings);
        }

        private void StandbyClick(object sender, RoutedEventArgs e) { Settings.BoostPurgesStandby = Standby.IsChecked == true; Settings.Save(); }
        private void CareClick(object sender, RoutedEventArgs e) => Shell.Go("automatico");
        private void ProcessesClick(object sender, RoutedEventArgs e) => Shell.Go("processos");
    }
}
