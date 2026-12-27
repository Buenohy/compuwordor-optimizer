using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using CMOptimizer.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views
{
    /// <summary>
    /// O painel que abre no ícone ao lado do relógio: os números de agora, o botão de reduzir memória e as chaves do que
    /// roda em segundo plano. Fecha sozinho quando a pessoa clica em outro lugar.
    /// </summary>
    public partial class TrayPanel : Window
    {
        private static AppServices S => AppServices.Current;
        private readonly bool _filling = true;
        private IDisposable? _live;
        private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(10) };
        private bool _closing;
        /// <summary>Para as fotos: não fecha ao perder o foco.</summary>
        internal bool Stay;

        public TrayPanel()
        {
            InitializeComponent();
            var s = AppSettings.Current;
            CareSwitch.IsChecked = s.SmartBoost;
            GameSwitch.IsChecked = s.GameMode;
            BarSwitch.IsChecked = s.DesktopBar;
            foreach (RadioButton b in Every.Children) b.IsChecked = (string)b.CommandParameter == s.MemoryEvery.ToString();
            _filling = false;

            SourceInitialized += (_, _) => { Theme.StyleWindow(this); if (!Snapshots.Running && Theme.OutlineWindow(this, "LineStrong")) Frame.BorderThickness = new Thickness(0); };
            Loaded += (_, _) =>
            {
                S.Live.Changed += Later;
                S.Game.Changed += Later;
                _live = S.Live.Watch(apart: true);
                ShowNumbers(MemoryInfo.Read());
                _ = S.Heat.Once().ContinueWith(t => Dispatcher.BeginInvoke(new Action(ShowHeat)), TaskScheduler.Default);
                _clock.Tick += (_, _) => { ShowNext(); ShowPlay(); };
                _clock.Start();
                ShowNext();
                ShowPlay();
            };
            Closed += (_, _) => { S.Live.Changed -= Later; S.Game.Changed -= Later; _live?.Dispose(); _clock.Stop(); };
            SizeChanged += (_, _) => { if (_screen != null) Place(); }; // a partida em andamento aparece e some
            Deactivated += (_, _) => { if (!Stay) Leave(); };
            PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Leave(); } };
        }

        /// <summary>Fechar enquanto já está fechando dá erro no WPF: sair do foco e clicar em Abrir chegam juntos.</summary>
        private void Leave() { if (_closing) return; _closing = true; Close(); }
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { _closing = true; base.OnClosing(e); }

        // ---------- lugar na tela ----------

        private System.Windows.Forms.Screen? _screen;
        private Point _at;
        private IntPtr _handle;

        /// <summary>Abre encostado na barra de tarefas, perto do ícone clicado.</summary>
        internal void ShowAt(System.Drawing.Point at)
        {
            var screen = System.Windows.Forms.Screen.FromPoint(at);
            var h = _handle = new WindowInteropHelper(this).EnsureHandle();
            // Primeiro vai para o monitor do clique: o tamanho em pontos depende da escala dele.
            Move(screen.WorkingArea.Left, screen.WorkingArea.Top);
            Opacity = 0;
            Show();
            UpdateLayout();
            (_screen, _at) = (screen, new Point(at.X, at.Y));
            Place();
            Opacity = 1;
            Activate();
            Native.SetForegroundWindow(h); // sem isto, um clique fora não avisa o painel
        }

        private void Move(double x, double y) => Native.SetWindowPos(_handle, IntPtr.Zero, (int)x, (int)y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);

        /// <summary>Encosta o painel na barra com o tamanho que ele tem agora.</summary>
        private void Place()
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            var spot = Spot(ToRect(_screen!.WorkingArea), _at, new Size(ActualWidth * dpi.DpiScaleX, ActualHeight * dpi.DpiScaleY), 10 * dpi.DpiScaleX);
            Move(spot.X, spot.Y);
        }

        private static Rect ToRect(System.Drawing.Rectangle r) => new(r.Left, r.Top, r.Width, r.Height);

        /// <summary>
        /// O canto do painel, em pontos da tela: centrado no clique e colado na borda onde a barra está, sem sair da área
        /// livre. Se o clique foi dentro dela (barra que se esconde, janelinha dos ícones ocultos), fica acima do mouse.
        /// </summary>
        internal static Point Spot(Rect work, Point at, Size size, double gap)
        {
            double left = work.Left + gap, top = work.Top + gap, right = Math.Max(left, work.Right - gap - size.Width), bottom = Math.Max(top, work.Bottom - gap - size.Height);
            double x = (at.X - size.Width / 2).Clamp(left, right), y = (at.Y - size.Height / 2).Clamp(top, bottom);
            if (at.Y >= work.Bottom) y = bottom;
            else if (at.Y <= work.Top) y = top;
            else if (at.X >= work.Right) x = right;
            else if (at.X <= work.Left) x = left;
            else y = at.Y - gap - size.Height >= top ? at.Y - gap - size.Height : (at.Y + gap).Clamp(top, bottom);
            return new Point(Math.Round(x), Math.Round(y));
        }

        // ---------- números ----------

        private void Later() => Dispatcher.BeginInvoke(new Action(() => { if (!_closing) { ShowNumbers(S.Live.LastMemory); ShowPlay(); } }));

        private void ShowNumbers(MemoryInfo m)
        {
            if (m.Total > 0)
            {
                MemoryNumber.Text = Fmt.Percent(m.UsedFraction);
                MemoryDetail.Text = $"{Fmt.Bytes(m.Used)} de {Fmt.Bytes(m.Total)}";
                MemoryBar.Value = m.UsedFraction;
            }
            var (cpu, gpu) = (S.Live.Cpu.Now, S.Live.Gpu.Now);
            CpuNumber.Text = cpu == null ? "..." : Fmt.Percent(cpu.Value);
            CpuBar.Value = cpu ?? 0;
            if (gpu != null) GpuBox.Visibility = Visibility.Visible;
            GpuNumber.Text = gpu == null ? "" : Fmt.Percent(gpu.Value);
            GpuBar.Value = gpu ?? 0;
            if (CpuDetail.Text.Length == 0) CpuDetail.Text = "Em uso agora";
            if (GpuDetail.Text.Length == 0) GpuDetail.Text = "Em uso agora";
        }

        private void ShowHeat()
        {
            var items = S.Heat.Items;
            string Of(HeatKind k) => items.Where(i => i.Kind == k && i.Now != null).OrderByDescending(i => i.Now).FirstOrDefault() is { } r ? HeatReading.Text(r.Now!.Value) + (r.Level is Level.Attention or Level.Critical ? ", " + r.State.ToLower(Fmt.Culture) : "") : "Em uso agora";
            CpuDetail.Text = Of(HeatKind.Cpu);
            GpuDetail.Text = Of(HeatKind.Gpu);
        }

        private void ShowNext()
        {
            NextText.Text = AppSettings.Current.MemoryEvery > 0 && S.Care.NextTimed is { } t ? "Próxima às " + t.ToString("HH:mm", Fmt.Culture) : "";
        }

        private void ShowPlay()
        {
            var g = S.Game.Now;
            PlayBox.Visibility = g == null ? Visibility.Collapsed : Visibility.Visible;
            if (g != null) PlayText.Text = (S.Game.Manual ? "Modo Jogo ligado" : g.Name) + " há " + Fmt.Duration(DateTime.Now - g.Date);
        }

        // ---------- ações ----------

        private int _said;

        /// <summary>O resultado aparece no próprio botão, por alguns segundos: nada do painel sai do lugar.</summary>
        private async void FreeClick(object sender, RoutedEventArgs e)
        {
            void Say(string text, string icon) { FreeButton.Content = text; Ui.SetIcon(FreeButton, icon); }
            FreeButton.IsEnabled = false;
            Say("Reduzindo...", "memory");
            try
            {
                var r = await Task.Run(() => BoostService.FreeMemory(AppSettings.Current, CancellationToken.None));
                Say(r.MemoryFreed > 50L << 20 ? Fmt.Bytes(r.MemoryFreed) + " liberados" : "A memória já estava em ordem", "check-circle.fill");
                ShowNumbers(r.After);
                Sounds.Play(Sounds.Done);
            }
            catch (Exception ex) { Log.Error("Reduzir memória", ex); Say("O Windows não deixou agora", "warning.fill"); }
            FreeButton.IsEnabled = true;
            int turn = ++_said;
            await Task.Delay(5000);
            if (turn == _said && FreeButton.IsEnabled) Say("Reduzir memória", "memory");
        }

        private void EveryChecked(object sender, RoutedEventArgs e)
        {
            if (_filling) return;
            var s = AppSettings.Current;
            s.MemoryEvery = int.Parse((string)((RadioButton)sender).CommandParameter);
            s.Save();
            _ = S.Care.Tick(s).ContinueWith(_ => Dispatcher.BeginInvoke(new Action(ShowNext)), TaskScheduler.Default); // a contagem começa agora
            App.Current.Shell?.CurrentPage?.OnShow(null);
        }

        private void CareClick(object sender, RoutedEventArgs e) => App.Current.Background.SetCare(CareSwitch.IsChecked == true);

        private void GameClick(object sender, RoutedEventArgs e) => App.Current.Background.SetGameMode(GameSwitch.IsChecked == true);

        private void BarClick(object sender, RoutedEventArgs e)
        {
            AppSettings.Current.DesktopBar = BarSwitch.IsChecked == true;
            AppSettings.Current.Save();
            App.Current.Background.SyncBar();
        }

        private async void PlayStopClick(object sender, RoutedEventArgs e) { PlayStop.IsEnabled = false; await Task.Run(S.Game.Stop); PlayStop.IsEnabled = true; }

        private void GoClick(object sender, RoutedEventArgs e)
        {
            var page = (string?)((Button)sender).CommandParameter;
            Leave();
            App.Current.ShowShell(page);
        }

        private void QuitClick(object sender, RoutedEventArgs e) { Leave(); App.Current.Quit(); }
    }
}
