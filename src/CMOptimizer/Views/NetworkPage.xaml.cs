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
    public partial class NetworkPage : PageBase
    {
        private readonly Dictionary<string, Row> _steps = new();
        private CancellationTokenSource? _cts;
        private AdapterInfo? _adapter;
        private bool _filling;
        private Task _load = Task.CompletedTask;

        public NetworkPage()
        {
            InitializeComponent();
            _filling = true;
            foreach (var p in NetworkService.Presets) DnsBox.Items.Add($"{p.Name} ({p.Note})");
            _filling = false;
            RenewRow.Admin = ResetRow.Admin = !Elevation.IsAdmin;
        }

        public override void OnShow(string? argument)
        {
            _load = Task.WhenAll(Load(), (DateTime.Now - _routeAt).TotalSeconds > 90 ? LoadRoute() : Task.CompletedTask);
        }

        public override void OnHide() { _cts?.Cancel(); _routeCts?.Cancel(); _benchCts?.Cancel(); }
        internal override Task Ready() => _load;

        private async Task Load()
        {
            _adapter = await Task.Run(() => NetworkService.Primary(S.Registry));
            ShowDns();
            await LoadUsers();
        }

        // ---------- caminho ----------

        private CancellationTokenSource? _routeCts, _benchCts;
        private DateTime _routeAt = DateTime.MinValue;

        private async void RouteClick(object sender, RoutedEventArgs e) => await Do(RouteButton, LoadRoute);

        private async Task LoadRoute()
        {
            var ct = Tasks.Restart(ref _routeCts);
            RouteText.Text = "Medindo cada trecho...";
            try
            {
                var hops = await NetRoute.Read(S.Registry, h => Dispatcher.BeginInvoke(new Action(() => { if (!ct.IsCancellationRequested) ShowRoute(h, false); })), ct);
                ShowRoute(hops, true);
                RouteText.Text = NetRoute.Verdict(hops);
                _routeAt = DateTime.Now;
            }
            catch (OperationCanceledException) { }
        }

        /// <summary>Na janela completa, uma linha de blocos liga um ponto ao outro; na compacta, uma lista.</summary>
        private void ShowRoute(IReadOnlyList<RouteHop> hops, bool done)
        {
            Route.Children.Clear();
            Route.ColumnDefinitions.Clear();
            RouteList.Children.Clear();
            for (int i = 0; i < hops.Count; i++)
            {
                var h = hops[i];
                bool waiting = !done && h.Level == Level.Unknown;
                var time = h.Ms is { } ms ? Fmt.Ms(ms) : "";
                var tone = h.Level switch { Level.Critical => "Critical", Level.Attention => "Attention", _ => "Accent" };

                if (i > 0)
                {
                    Route.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 24 });
                    var link = new BlockLine { Height = 8, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(6, 18, 6, 0), Brush = waiting ? "BlockEmpty" : h.Level is Level.Unknown or Level.Info ? "Block5" : tone + "Fill" };
                    if (link.Brush == "AccentFill") link.Brush = "Accent";
                    Grid.SetColumn(link, Route.ColumnDefinitions.Count - 1);
                    Route.Children.Add(link);
                }
                Route.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(116) });
                var icon = new Icon { Kind = h.Icon, Size = 22 };
                icon.SetResourceReference(Controls.Icon.ForegroundProperty, waiting ? "Text3" : tone);
                var box = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), Child = icon };
                box.SetResourceReference(Border.BackgroundProperty, "Raised");
                box.SetResourceReference(Border.BorderBrushProperty, "Line");
                var cell = new StackPanel();
                cell.Children.Add(box);
                cell.Children.Add(new TextBlock { Style = (Style)FindResource("Strong"), Text = h.Name, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 7, 0, 0) });
                cell.Children.Add(new TextBlock { Style = (Style)FindResource("Faint"), Text = h.Detail, TextAlignment = TextAlignment.Center, FontSize = 11.5 });
                cell.Children.Add(new TextBlock { Style = (Style)FindResource("Number"), Text = time, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 2, 0, 0) });
                Grid.SetColumn(cell, Route.ColumnDefinitions.Count - 1);
                Route.Children.Add(cell);

                var row = new Row { Icon = h.Icon, Title = h.Name, Description = h.Detail, Last = i == hops.Count - 1, Content = new TextBlock { Style = (Style)FindResource("Number"), Text = time } };
                row.SetResourceReference(Row.IconBrushProperty, waiting ? "Text3" : tone);
                RouteList.Children.Add(row);
            }
        }

        // ---------- comparação de DNS ----------

        private DnsResult? _best;

        private async void BenchClick(object sender, RoutedEventArgs e) => await Do(BenchButton, RunBench);

        internal async Task RunBench()
        {
            var ct = Tasks.Restart(ref _benchCts);
            BenchBox.Visibility = Visibility.Visible;
            BenchUse.Visibility = Visibility.Collapsed;
            BenchText.Text = "Perguntando o endereço de 12 sites a cada servidor...";
            BenchButton.Content = "Comparando...";
            try
            {
                _adapter ??= await Task.Run(() => NetworkService.Primary(S.Registry), ct);
                var list = await DnsBench.Run(_adapter, l => Dispatcher.BeginInvoke(new Action(() => { if (!ct.IsCancellationRequested) ShowBench(l.ToList(), null); })), ct);
                _best = DnsBench.Best(list);
                ShowBench(list, _best);
                FirstSteps.Done("dns");
                var now = list.FirstOrDefault(r => r.Current);
                var first = DnsBench.Ranked(list).FirstOrDefault(r => r.Reliable);
                BenchText.Text = _best == null ? "Nenhum servidor respondeu. A rede pode bloquear perguntas a outros DNS."
                    : _best == first && _best.Current ? $"O seu DNS de agora já é o mais rápido daqui: responde em {Fmt.Ms(_best.Ms!.Value)}."
                    : _best.Current ? $"Não vale a pena trocar: o seu DNS responde em {Fmt.Ms(_best.Ms!.Value)}, e a diferença para o mais rápido não se nota."
                    : $"{_best.Provider.Name} é o mais rápido: {Fmt.Ms(_best.Ms!.Value)}" + (now?.Ms is { } m ? $", contra {Fmt.Ms(m)} do seu." : ".") + " Os sites começam a abrir antes; o ping dos jogos não muda.";
                bool can = _best is { Current: false } && _adapter != null && NetworkService.Presets.Contains(_best.Provider);
                BenchUse.Visibility = can ? Visibility.Visible : Visibility.Collapsed;
                if (can) { BenchUse.Content = "Usar " + _best!.Provider.Name; Ui.SetAdmin(BenchUse, !Elevation.IsAdmin); }
            }
            finally { BenchButton.Content = "Achar o mais rápido"; }
        }

        private void ShowBench(List<DnsResult> list, DnsResult? best)
        {
            var most = Math.Max(20, list.Where(r => r.Ms != null).Select(r => r.Ms!.Value).DefaultIfEmpty(20).Max());
            Bench.Children.Clear();
            for (int i = 0; i < list.Count; i++)
            {
                var r = list[i];
                var g = new Grid { Height = 44 };
                foreach (var w in new[] { new GridLength(1.25, GridUnitType.Star), new GridLength(1, GridUnitType.Star), new GridLength(92) }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
                var name = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
                name.Children.Add(new TextBlock { Style = (Style)FindResource(r == best ? "Strong" : "Body"), Text = r.Provider.Name, VerticalAlignment = VerticalAlignment.Center });
                if (r.Current) name.Children.Add(new Border { Style = (Style)FindResource("Tag"), Margin = new Thickness(9, 0, 0, 0), Child = new TextBlock { Style = (Style)FindResource("Muted"), FontSize = 11.5, Text = "Em uso" } });
                var note = new TextBlock { Style = (Style)FindResource("Faint"), Text = r.Provider.Note, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 0, 0), TextWrapping = TextWrapping.NoWrap };
                note.SetResourceReference(VisibilityProperty, "FullOnly");
                name.Children.Add(note);
                var bar = new UsageBar { Height = 10, VerticalAlignment = VerticalAlignment.Center, Value = r.Ms is { } ms ? ms / most : 0 };
                bar.SetResourceReference(UsageBar.FillProperty, r == best ? "Accent" : "Block5");
                var time = new TextBlock { Style = (Style)FindResource("Number"), VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right, Text = r.Ms is { } t ? Fmt.Ms(t) : r.Finished ? "sem resposta" : "..." };
                if (r.Ms == null) time.SetResourceReference(TextBlock.ForegroundProperty, "Text3");
                if (r.Finished && r.Ms != null && !r.Reliable) time.ToolTip = $"Respondeu a {r.Answered} de {r.Asked} perguntas";
                Grid.SetColumn(bar, 1);
                Grid.SetColumn(time, 2);
                foreach (UIElement e in new UIElement[] { name, bar, time }) g.Children.Add(e);
                var line = new Border { Child = g, BorderThickness = new Thickness(0, 0, 0, i == list.Count - 1 ? 0 : 1) };
                line.SetResourceReference(Border.BorderBrushProperty, "Line");
                line.SetResourceReference(Border.PaddingProperty, "ListPad");
                Bench.Children.Add(line);
            }
        }

        private async void BenchUseClick(object sender, RoutedEventArgs e)
        {
            if (_best == null) return;
            await UseDns(_best.Provider, BenchUse);
            if (_best != null && _adapter != null && _adapter.Dns.Any(d => _best.Provider.Servers.Contains(d))) BenchUse.Visibility = Visibility.Collapsed;
        }

        // ---------- diagnóstico ----------

        private async void CheckClick(object sender, RoutedEventArgs e) => await Do(CheckButton, async () =>
        {
            var ct = Tasks.Restart(ref _cts);
            Steps.Children.Clear();
            _steps.Clear();
            StepsEmpty.Visibility = Visibility.Collapsed;
            await NetworkService.Check(S.Registry, s => Dispatcher.Invoke(() => Report(s)), ct);
            if (Steps.Children.Count > 0) ((Row)Steps.Children[Steps.Children.Count - 1]).Last = true;
        });

        private void Report(NetStep s)
        {
            if (!_steps.TryGetValue(s.Title, out var row))
            {
                _steps[s.Title] = row = new Row { Title = s.Title };
                Steps.Children.Add(row);
            }
            row.Description = s.Detail;
            row.Icon = s.Running ? "hourglass" : CheckStrip.IconOf(s.Level);
            row.SetResourceReference(Row.IconBrushProperty, s.Running ? "Text3" : CheckStrip.BrushOf(s.Level));
        }

        private async void SpeedClick(object sender, RoutedEventArgs e) => await Do(SpeedButton, async () =>
        {
            var ct = Tasks.Restart(ref _cts);
            Down.Text = Up.Text = "-";
            SpeedButton.Content = "Medindo...";
            try
            {
                var (down, up) = await NetworkService.SpeedTest((what, v) => Dispatcher.BeginInvoke(new Action(() => (what == "Recebendo" ? Down : Up).Text = Fmt.Speed(v))), ct);
                Down.Text = Fmt.Speed(down);
                Up.Text = Fmt.Speed(up);
            }
            finally { SpeedButton.Content = "Medir"; }
        });

        // ---------- DNS ----------

        private void ShowDns()
        {
            _filling = true;
            var now = _adapter == null ? "" : NetworkService.ManualDns(S.Registry, _adapter.Id);
            var first = now.Split(',')[0];
            var i = first.Length == 0 ? 0 : Array.FindIndex(NetworkService.Presets, p => p.Servers.Contains(first));
            DnsBox.SelectedIndex = i;
            DnsBox.IsEnabled = _adapter != null;
            DnsText.Text = _adapter == null ? "Nenhuma rede conectada." : i < 0 ? $"Definido à mão: {now}." : "O serviço que transforma o nome do site em endereço.";
            _filling = false;
        }

        private async void DnsChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_filling || _adapter == null || DnsBox.SelectedIndex < 0) return;
            await UseDns(NetworkService.Presets[DnsBox.SelectedIndex], DnsBox);
        }

        private async Task UseDns(DnsPreset p, UIElement button)
        {
            if (_adapter == null) { Warn("Nenhuma rede conectada."); return; }
            if (!await NeedAdmin("Trocar o DNS", "rede")) { ShowDns(); return; }
            var a = _adapter;
            await Do(button, async () =>
            {
                var old = NetworkService.ManualDns(S.Registry, a.Id);
                var next = string.Join(",", p.Servers);
                await Task.Run(() => S.History.Apply("rede:dns:" + a.Id, $"DNS de {a.Name}: {p.Name}", tx => tx.Custom("dns", a.Id, old, next, () => NetworkService.SetDns(a.Id, next))));
                Toast(p.Servers.Length == 0 ? "DNS automático de volta." : $"DNS trocado para {p.Name}.");
            });
            _adapter = await Task.Run(() => NetworkService.Primary(S.Registry));
            ShowDns();
        }

        // ---------- consertos ----------

        private async void FlushClick(object sender, RoutedEventArgs e) => await Do((UIElement)sender, async () => { await NetworkService.FlushDns(); Toast("Cache de DNS limpo."); });

        private async void RenewClick(object sender, RoutedEventArgs e)
        {
            if (!await NeedAdmin("Pedir um IP novo", "rede")) return;
            await Do((UIElement)sender, async () => { await NetworkService.RenewIp(S.Registry, _adapter); Toast("O roteador entregou um IP novo."); await Load(); });
        }

        private async void ResetClick(object sender, RoutedEventArgs e)
        {
            if (!await NeedAdmin("Redefinir a rede", "rede")) return;
            if (!await Shell.Ask("Redefinir a rede do Windows?", "IP e DNS fixados à mão e alguns programas de VPN precisam ser configurados de novo. O PC precisa reiniciar no fim.", "Redefinir", true)) return;
            await Do((UIElement)sender, async () =>
            {
                await NetworkService.ResetStack();
                if (await Shell.Ask("Rede redefinida", "Reinicie o PC para concluir.", "Reiniciar agora", false, null, "Depois")) Runner.TryOpen("shutdown.exe", "/r /t 3");
            });
        }

        // ---------- quem usa ----------

        private async void UsersClick(object sender, RoutedEventArgs e) => await Do((UIElement)sender, LoadUsers);

        private async Task LoadUsers()
        {
            var users = await Task.Run(() => { try { return NetworkService.Users(); } catch (Exception ex) { Log.Error("Conexões", ex); return new List<NetUser>(); } });
            Users.Children.Clear();
            if (users.Count == 0) { Users.Children.Add(new Row { Icon = "wifi-slash", Title = "Nenhum programa com conexão aberta", Last = true }); return; }
            foreach (var (u, i) in users.Take(12).Select((u, i) => (u, i)))
                Users.Children.Add(new Row
                {
                    Icon = "globe", Title = u.Name, Description = string.Join(", ", u.Remotes.Take(3)), Last = i == Math.Min(12, users.Count) - 1,
                    Content = new TextBlock { Text = Fmt.Count(u.Connections, "conexão", "conexões"), Style = (Style)FindResource("Muted") }
                });
        }
    }
}
