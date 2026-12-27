using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views
{
    /// <summary>Barrinha sempre à vista na área de trabalho.</summary>
    public partial class DesktopBar : Window
    {
        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };

        public DesktopBar()
        {
            InitializeComponent();
            if (!WindowsVersion.Current.Is10) TextButton.Visibility = Visibility.Collapsed; // o leitor de texto vem do Windows 10
            _timer.Tick += (_, _) => Update();
            Loaded += (_, _) => { Place(); Update(); _timer.Start(); };
            Closed += (_, _) => _timer.Stop();
        }

        private void Place()
        {
            var s = AppSettings.Current;
            var area = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            // Se o monitor onde ela estava foi desligado, volta para o canto da tela principal.
            if (s.DesktopBarLeft is { } x && s.DesktopBarTop is { } y && area.Contains(new Point(x + 20, y + 20))) { Left = x; Top = y; }
            else { Left = SystemParameters.WorkArea.Right - ActualWidth - 16; Top = SystemParameters.WorkArea.Bottom - ActualHeight - 16; }
        }

        private void Update()
        {
            var m = MemoryInfo.Read();
            Text.Text = "Memória " + Fmt.Percent(m.UsedFraction);
            Usage.Value = m.UsedFraction;
            Usage.Fill = (Brush)FindResource(m.UsedFraction > 0.9 ? "Critical" : m.UsedFraction > 0.8 ? "Attention" : "Accent");
        }

        private void Drag(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState != MouseButtonState.Pressed) return;
            DragMove();
            AppSettings.Current.DesktopBarLeft = Left;
            AppSettings.Current.DesktopBarTop = Top;
            AppSettings.Current.Save();
        }

        private async void BoostClick(object sender, RoutedEventArgs e)
        {
            Boost.IsEnabled = false;
            try { var r = await BoostService.Run(AppSettings.Current); Update(); App.Current.Notify("Otimização concluída", HomePage.Describe(r)); }
            catch (Exception ex) { Log.Error("Otimizar pela barra", ex); }
            finally { Boost.IsEnabled = true; }
        }

        private void ShotClick(object sender, RoutedEventArgs e) => ToolsPage.OpenCapture();
        private async void TextClick(object sender, RoutedEventArgs e) => await ToolsPage.CopyScreenText();
        private void CalcClick(object sender, RoutedEventArgs e) => Runner.TryOpen("calc.exe");
        private void OpenClick(object sender, RoutedEventArgs e) => App.Current.ShowShell(null);

        private void CloseClick(object sender, RoutedEventArgs e)
        {
            AppSettings.Current.DesktopBar = false;
            AppSettings.Current.Save();
            App.Current.Background.SyncBar();
        }
    }
}
