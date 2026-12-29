using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CMOptimizer.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views
{
    /// <summary>Modo Jogo: a partida de agora, o que muda durante ela, os jogos encontrados e o relógio do Windows.</summary>
    public partial class GamePage : PageBase
    {
        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
        private Task _load = Task.CompletedTask;
        private static GameMode Game => S.Game;

        public GamePage()
        {
            InitializeComponent();
            TabBar.Changed += i =>
            {
                GamesTab.Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed;
                ClockTab.Visibility = i == 1 ? Visibility.Visible : Visibility.Collapsed;
                if (i == 1) ShowClock();
                ShowSwitch();
            };
            TabBar.Select(0);
            TitleFromTabs(Head, TabBar, "Modo Jogo", "Relógio do Windows");
            _timer.Tick += (_, _) => { if (TabBar.Selected == 1) ShowClock(); else if (Game.Now != null) ShowNow(); };
        }

        public override void OnShow(string? argument)
        {
            if (argument == "relogio") TabBar.Select(1);
            else if (argument == "jogos") TabBar.Select(0);
            var s = Settings;
            ShowSwitch();
            Main.IsChecked = s.GameMode;
            MainText.Text = s.GameMode ? "Ligado" : "Desligado";
            PowerOn.IsChecked = s.GamePower;
            BackOn.IsChecked = s.GameBackground;
            MemoryOn.IsChecked = s.GameMemory;
            TimerOn.IsChecked = s.GameTimer;
            Game.Changed -= Later;
            Game.Changed += Later;
            ShowClose();
            ShowNow();
            ShowLast();
            if (TabBar.Selected == 1) ShowClock();
            _timer.Start();
            _load = Load();
        }

        /// <summary>Na janela compacta o relógio tem página própria: a chave do Modo Jogo ali pareceria ser dele.</summary>
        private void ShowSwitch() => MainBox.Visibility = Layout.IsCompact && TabBar.Selected == 1 ? Visibility.Collapsed : Visibility.Visible;

        public override void OnHide() { _timer.Stop(); Game.Changed -= Later; }
        internal override Task Ready() => _load;

        private void Later() => Dispatcher.BeginInvoke(new Action(() => { ShowNow(); ShowLast(); }));

        private async Task Load()
        {
            var (plans, active) = await Task.Run(() => (TweakCatalog.PowerPlans(), TweakCatalog.ActivePlan()));
            var fast = TurboPlan.FastPlan(plans, active);
            PowerRow.Note = fast == null ? "Este PC só oferece o plano Equilibrado, então esta parte não faz nada nele." : fast == active ? "O PC já está neste plano o tempo todo." : null;
            TimerRow.Note = TimerService.ReachesOthers(S.Windows, S.Registry) ? null : S.Tweaks.Toggle("relogio-global") != null ? "Só chega aos jogos com a opção Valer para todos os programas, em Relógio do Windows."
                : "Neste Windows 10, o pedido vale só para o próprio Compuword Optimizer: ligar aqui não ajuda os jogos.";
            var list = await Task.Run(() => Game.Library.Read(Settings));
            ShowGames(list);
        }

        // ---------- partida de agora ----------

        private void ShowNow()
        {
            var now = Game.Now;
            NowIcon.SetResourceReference(Controls.Icon.ForegroundProperty, now != null ? "Accent" : "Text3");
            if (now != null)
            {
                NowTitle.Text = Game.Manual ? "PC preparado" : "Jogando " + now.Name;
                NowText.Text = $"Há {Fmt.Duration(DateTime.Now - now.Date)}. " + (now.Did.Count > 0 ? string.Join(". ", now.Did) + "." : "Preparando o PC...") + (now.PeakGpu > 0 ? $" Placa de vídeo em até {HeatReading.Text(now.PeakGpu)}." : "");
                NowButton.Content = Game.Manual ? "Voltar ao normal" : "Encerrar";
                return;
            }
            NowTitle.Text = Settings.GameMode ? "Esperando um jogo abrir" : "Desligado";
            NowText.Text = Settings.GameMode ? "Assim que um jogo da lista vier para a frente, o PC se prepara sozinho." : "Ligue a chave acima para o PC se preparar sozinho, ou prepare só desta vez.";
            NowButton.Content = "Preparar agora";
        }

        private async void NowClick(object sender, RoutedEventArgs e) => await Do(NowButton, async () =>
        {
            if (Game.Now != null) await Task.Run(Game.Stop);
            else { NowButton.Content = "Preparando..."; await Game.BeginByHand(Settings); }
            ShowNow();
        });

        private void MainClick(object sender, RoutedEventArgs e)
        {
            bool on = Main.IsChecked == true;
            App.Current.Background.SetGameMode(on);
            MainText.Text = on ? "Ligado" : "Desligado";
            if (on && !Settings.CloseToTray) { Settings.CloseToTray = true; Settings.Save(); }
            ShowNow();
            Toast(on ? "Modo Jogo ligado. O Compuword Optimizer fica ao lado do relógio esperando um jogo abrir." : "Modo Jogo desligado.");
        }

        private void SaveClick(object sender, RoutedEventArgs e)
        {
            var s = Settings;
            (s.GamePower, s.GameBackground, s.GameMemory, s.GameTimer) = (PowerOn.IsChecked == true, BackOn.IsChecked == true, MemoryOn.IsChecked == true, TimerOn.IsChecked == true);
            s.Save();
        }

        // ---------- programas para fechar ----------

        private void ShowClose()
        {
            var names = Settings.GameClose.Select(GameLibrary.NameOf).ToList();
            CloseRow.Description = names.Count == 0 ? "Nenhum escolhido. Marque os que pesam e você não usa enquanto joga."
                : string.Join(", ", names.Take(4)) + (names.Count > 4 ? $" e mais {names.Count - 4}" : "") + (Settings.GameReopen ? ". Abrem de novo depois do jogo." : ". Ficam fechados depois do jogo.");
        }

        private async void CloseClick(object sender, RoutedEventArgs e)
        {
            var open = await Task.Run(() => ProcessService.Read().Where(g => g.Path != null && !g.Protected && g.Kind != ProcKind.Windows && !SafePath.Inside(g.Path, Environment.GetFolderPath(Environment.SpecialFolder.Windows)) && !GameGuard.Covers(g.Path) && !GameLibrary.IsLauncher(g.Path))
                .OrderByDescending(g => g.Memory).Take(24).Select(g => (Path: g.Path!, g.Title, Note: Fmt.Bytes(g.Memory))).ToList());
            var all = Settings.GameClose.Where(p => !open.Any(o => string.Equals(o.Path, p, StringComparison.OrdinalIgnoreCase))).Select(p => (Path: p, Title: GameLibrary.NameOf(p), Note: "fechado agora")).Concat(open).ToList();
            var list = new StackPanel();
            var boxes = new List<(CheckBox Box, string Path)>();
            foreach (var (path, title, note) in all)
            {
                var c = new CheckBox { Content = $"{title} ({note})", IsChecked = Settings.GameClose.Contains(path, StringComparer.OrdinalIgnoreCase), Margin = new Thickness(0, 5, 0, 5), ToolTip = path };
                boxes.Add((c, path));
                list.Children.Add(c);
            }
            var again = new CheckBox { Content = "Abrir de novo quando o jogo fechar", IsChecked = Settings.GameReopen, Margin = new Thickness(0, 14, 0, 0) };
            var body = new StackPanel();
            body.Children.Add(new ScrollViewer { MaxHeight = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list });
            body.Children.Add(again);
            if (!await Shell.Ask("Fechar quando um jogo abrir", "Quem tem janela recebe um pedido para fechar, como no X: se houver algo para salvar, ele fica aberto. Steam, Epic e as outras lojas não aparecem, porque os jogos dependem delas.", "Salvar", false, body)) return;
            Settings.GameClose = boxes.Where(b => b.Box.IsChecked == true).Select(b => b.Path).ToList();
            Settings.GameReopen = again.IsChecked == true;
            Settings.Save();
            ShowClose();
        }

        // ---------- jogos ----------

        private void ShowGames(List<GameInfo> list)
        {
            GamesTitle.Text = list.Count == 0 ? "Jogos deste PC" : $"Jogos deste PC ({list.Count})";
            NoGames.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Games.Children.Clear();
            foreach (var g in list) Games.Children.Add(Card(g));
        }

        private FrameworkElement Card(GameInfo g)
        {
            var image = new Image { Width = 28, Height = 28 };
            System.Windows.Media.RenderOptions.SetBitmapScalingMode(image, System.Windows.Media.BitmapScalingMode.HighQuality);
            var glyph = new Icon { Kind = "game-controller", Size = 24 };
            glyph.SetResourceReference(Controls.Icon.ForegroundProperty, "Text3");
            var icon = new Grid { Width = 28, Margin = new Thickness(0, 0, 12, 0) };
            icon.Children.Add(glyph);
            icon.Children.Add(image);
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(new TextBlock { Style = (Style)FindResource("Body"), Text = g.Name, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis });
            texts.Children.Add(new TextBlock { Style = (Style)FindResource("Faint"), Text = g.Store == "Windows" ? "Reconhecido pelo Windows" : g.Store, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis });
            var remove = new Button { Style = (Style)FindResource("IconButton"), Width = 28, Height = 28, Margin = new Thickness(6, 0, -6, 0) };
            Ui.SetIcon(remove, "x");
            System.Windows.Automation.AutomationProperties.SetName(remove, "Tirar da lista: " + g.Name);
            remove.ToolTip = "Tirar da lista: o Modo Jogo não liga com ele";
            remove.Click += (_, _) =>
            {
                if (g.Added) Settings.GameAdded.RemoveAll(x => string.Equals(x, g.Exe, StringComparison.OrdinalIgnoreCase));
                else Settings.GameIgnored.Add(g.Key);
                Settings.Save();
                _load = Load();
            };
            DockPanel.SetDock(icon, Dock.Left);
            DockPanel.SetDock(remove, Dock.Right);
            var row = new DockPanel();
            foreach (UIElement e in new UIElement[] { icon, remove, texts }) row.Children.Add(e);
            LoadIcon(g, image, glyph);
            return new Border { Style = (Style)FindResource("Panel"), Padding = new Thickness(13, 10, 13, 10), Child = row, ToolTip = g.Folder };
        }

        private static async void LoadIcon(GameInfo g, Image image, Icon glyph)
        {
            var source = await Task.Run(() => AppIcons.Get(GameLibrary.MainExe(g)));
            if (source == null) return;
            image.Source = source;
            glyph.Visibility = Visibility.Collapsed;
        }

        private void AddClick(object sender, RoutedEventArgs e)
        {
            var d = new Microsoft.Win32.OpenFileDialog { Title = "Escolha o programa do jogo", Filter = "Programas (*.exe)|*.exe", CheckFileExists = true };
            if (d.ShowDialog(Shell) != true) return;
            Settings.GameIgnored.RemoveAll(x => string.Equals(x, d.FileName, StringComparison.OrdinalIgnoreCase));
            if (!Settings.GameAdded.Contains(d.FileName, StringComparer.OrdinalIgnoreCase)) Settings.GameAdded.Add(d.FileName);
            Settings.Save();
            _load = Load();
            Toast(GameLibrary.NameOf(d.FileName) + " entrou na lista.");
        }

        // ---------- partidas ----------

        private void ShowLast()
        {
            var list = Game.History.Take(8).ToList();
            LastBox.Visibility = list.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            Last.Children.Clear();
            for (int i = 0; i < list.Count; i++)
            {
                var g = list[i];
                var parts = new List<string> { Fmt.When(g.Date) };
                if (g.Freed > 50L << 20) parts.Add(Fmt.Bytes(g.Freed) + " de memória liberados");
                if (g.PeakGpu > 0) parts.Add("placa de vídeo em até " + HeatReading.Text(g.PeakGpu));
                var row = new Row { Icon = "timer", Title = g.Name, Description = string.Join(", ", parts), Last = i == list.Count - 1 };
                row.Content = new TextBlock { Style = (Style)FindResource("Number"), Text = Fmt.Duration(TimeSpan.FromMinutes(g.Minutes)) };
                Last.Children.Add(row);
            }
        }

        private void ForgetClick(object sender, RoutedEventArgs e) => Game.Forget();

        // ---------- relógio ----------

        private void ShowClock()
        {
            if (TimerService.Read() is not { } c) { ClockNumber.Text = "?"; ClockTitle.Text = "Este Windows não informa o relógio"; ClockText.Text = ""; HoldButton.Visibility = Visibility.Collapsed; return; }
            string Ms(double v) => v.ToString(v < 10 ? "0.0" : "0.0", Fmt.Culture) + " ms";
            ClockNumber.Text = Ms(c.Now);
            ClockTitle.Text = TimerService.Held ? "Segurado pelo Compuword Optimizer" : c.Now < c.Slowest - .1 ? "Um programa aberto pediu mais precisão" : "No ritmo normal";
            ClockText.Text = $"Vai de {Ms(c.Slowest)}, o mais econômico, a {Ms(c.Fastest)}, o mais preciso.";
            HoldButton.Content = TimerService.Held ? "Soltar" : "Segurar em " + Ms(c.Fastest);
            var t = S.Tweaks.Toggle("relogio-global");
            GlobalOn.Visibility = t == null ? Visibility.Collapsed : Visibility.Visible;
            GlobalRow.Admin = t != null && !Elevation.IsAdmin;
            GlobalRow.Description = t != null ? "Desde 2020, o relógio pedido por um programa vale só para ele. Esta opção do Windows 11 faz valer para todos. Precisa reiniciar o PC."
                : S.Windows.Build >= 19041 ? "Neste Windows 10, o relógio pedido por um programa vale só para ele, e a Microsoft não deu opção para mudar. Segurar aqui não ajuda os jogos."
                : "Neste Windows, o pedido de um programa já vale para todos.";
            if (t != null) GlobalOn.IsChecked = t.Read(S.Registry) == TweakState.On;
        }

        private void HoldClick(object sender, RoutedEventArgs e)
        {
            if (!TimerService.Hold(!TimerService.Held)) Warn("O Windows não aceitou o pedido.");
            ShowClock();
        }

        private async void GlobalClick(object sender, RoutedEventArgs e)
        {
            bool on = GlobalOn.IsChecked == true;
            if (S.Tweaks.Toggle("relogio-global") is not { } t) return;
            if (!await NeedAdmin("Mudar esta opção", "jogo/relogio")) { ShowClock(); return; }
            await Do(GlobalOn, async () => { await Task.Run(() => S.Tweaks.Set(t, on)); });
            ShowClock();
        }

        private async void MeasureClick(object sender, RoutedEventArgs e) => await Do(MeasureButton, async () =>
        {
            MeasureButton.Content = "Medindo...";
            try
            {
                var ms = await Task.Run(() => TimerService.Sleep());
                MeasureRow.Description = $"Uma pausa de 1 ms durou {ms.ToString("0.0", Fmt.Culture)} ms em média." + (ms > 10 ? " É o ritmo normal, sem pedido de precisão." : ms > 2 ? " Há algum pedido de precisão valendo." : " Está perto do mais preciso possível.");
            }
            finally { MeasureButton.Content = "Medir"; }
        });
    }
}
