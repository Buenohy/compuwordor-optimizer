using System;
using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CMOptimizer.Core;
using Forms = System.Windows.Forms;

namespace CMOptimizer.Views
{
    /// <summary>Escurece a tela para a pessoa arrastar e escolher uma área. Esc cancela.</summary>
    internal sealed class RegionPicker : Window
    {
        private readonly Bitmap _shot;
        private readonly System.Windows.Shapes.Rectangle _frame;
        private readonly RectangleGeometry _hole = new();
        private System.Windows.Point _from;
        private bool _drag;
        private Rectangle? _result;

        private RegionPicker(Bitmap shot, Rectangle screen)
        {
            _shot = shot;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            Cursor = Cursors.Cross;
            Left = Top = 0; Width = Height = 100; // a posição certa, em pixels, é aplicada quando a janela existir
            WindowStartupLocation = WindowStartupLocation.Manual;

            var h = shot.GetHbitmap();
            BitmapSource source;
            try { source = Imaging.CreateBitmapSourceFromHBitmap(h, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); }
            finally { DeleteObject(h); }
            var full = new RectangleGeometry();
            var dim = new System.Windows.Shapes.Path { Fill = new SolidColorBrush(System.Windows.Media.Color.FromArgb(150, 5, 13, 24)), Data = new CombinedGeometry(GeometryCombineMode.Exclude, full, _hole) };
            _frame = new System.Windows.Shapes.Rectangle { Stroke = new SolidColorBrush(System.Windows.Media.Color.FromRgb(89, 201, 220)), StrokeThickness = 2, Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            var tip = new Border
            {
                Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(24, 43, 68)), CornerRadius = new CornerRadius(6), Padding = new Thickness(16, 10, 16, 10), Margin = new Thickness(0, 40, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
                Child = new TextBlock { Text = "Arraste sobre o texto que você quer copiar. Esc cancela.", Foreground = System.Windows.Media.Brushes.White, FontSize = 14 }
            };
            Content = new Grid { Children = { new System.Windows.Controls.Image { Source = source, Stretch = Stretch.Fill }, dim, _frame, tip } };
            SizeChanged += (_, _) => full.Rect = new Rect(0, 0, ActualWidth, ActualHeight);
            SourceInitialized += (_, _) => SetWindowPos(new WindowInteropHelper(this).Handle, new IntPtr(-1), screen.X, screen.Y, screen.Width, screen.Height, 0);
            KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
            MouseRightButtonDown += (_, _) => Close();
            MouseLeftButtonDown += (_, e) => { _from = e.GetPosition(this); _drag = true; tip.Visibility = Visibility.Collapsed; CaptureMouse(); };
            MouseMove += (_, e) => { if (_drag) Draw(new Rect(_from, e.GetPosition(this))); };
            MouseLeftButtonUp += (_, e) =>
            {
                if (!_drag) return;
                _drag = false;
                ReleaseMouseCapture();
                var r = new Rect(_from, e.GetPosition(this));
                double kx = _shot.Width / ActualWidth, ky = _shot.Height / ActualHeight;
                if (r.Width > 4 && r.Height > 4) _result = Rectangle.Intersect(new Rectangle((int)(r.X * kx), (int)(r.Y * ky), (int)(r.Width * kx), (int)(r.Height * ky)), new Rectangle(0, 0, _shot.Width, _shot.Height));
                Close();
            };
        }

        private void Draw(Rect r)
        {
            _hole.Rect = r;
            _frame.Visibility = Visibility.Visible;
            _frame.Margin = new Thickness(r.X, r.Y, 0, 0);
            _frame.Width = r.Width;
            _frame.Height = r.Height;
        }

        /// <summary>Fotografa todas as telas, espera a escolha e devolve só o pedaço escolhido.</summary>
        public static Bitmap? Pick()
        {
            var screen = Forms.SystemInformation.VirtualScreen;
            using var shot = new Bitmap(screen.Width, screen.Height);
            using (var g = Graphics.FromImage(shot)) g.CopyFromScreen(screen.Location, System.Drawing.Point.Empty, screen.Size);
            var w = new RegionPicker(shot, screen);
            w.Loaded += (_, _) => w.Activate();
            w.ShowDialog();
            return w._result is { Width: > 0, Height: > 0 } r ? shot.Clone(r, shot.PixelFormat) : null;
        }

        [System.Runtime.InteropServices.DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr o);
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    }
}
