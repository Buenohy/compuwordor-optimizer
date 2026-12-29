using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CMOptimizer.Views.Bench
{
    /// <summary>
    /// O teste de tela da seção 13: janela cheia ciclando cores para caçar pixel morto, mancha e
    /// risco. Clique ou espaço avança, Esc fecha. Quem julga é o olho do técnico.
    /// </summary>
    internal sealed class ScreenTestWindow : Window
    {
        private static readonly (Brush Fill, string Name)[] Stages =
        {
            (Brushes.Red, "vermelho"),
            (Brushes.Lime, "verde"),
            (Brushes.Blue, "azul"),
            (Brushes.White, "branco"),
            (Brushes.Black, "preto"),
            (Gradient(), "gradiente (faixas denunciam banding)"),
            (Grid(), "grade (geometria e bordas)")
        };

        private readonly TextBlock _hint;
        private int _stage = -1;

        public ScreenTestWindow()
        {
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            // Maximizada só depois de nascer: no ctor, o WPF maximiza no monitor primário, e o teste
            // precisa encher o monitor onde a janela abrir (notebook com monitor da bancada plugado).
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Loaded += (_, _) => WindowState = WindowState.Maximized;
            ShowInTaskbar = false;
            Cursor = Cursors.None;
            _hint = new TextBlock
            {
                Foreground = Brushes.Gray,
                FontSize = 16,
                Margin = new Thickness(24),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom
            };
            Content = _hint;
            MouseDown += (_, _) => Next();
            KeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) Close();
                else Next();
            };
            Next();
        }

        private void Next()
        {
            _stage++;
            if (_stage >= Stages.Length) { Close(); return; }
            Background = Stages[_stage].Fill;
            _hint.Text = $"{_stage + 1}/{Stages.Length} — {Stages[_stage].Name} · clique avança, Esc sai";
            // No branco a dica cinza some de propósito? Não: troca para escuro onde o fundo é claro.
            _hint.Foreground = _stage is 3 or 5 ? Brushes.DimGray : Brushes.Gray;
        }

        private static Brush Gradient() =>
            new LinearGradientBrush(Colors.Black, Colors.White, 0) { Opacity = 1 };

        private static Brush Grid()
        {
            var cell = new DrawingBrush
            {
                TileMode = TileMode.Tile,
                Viewport = new Rect(0, 0, 32, 32),
                ViewportUnits = BrushMappingMode.Absolute,
                Drawing = new GeometryDrawing
                {
                    Brush = Brushes.Black,
                    Pen = new Pen(Brushes.White, 1),
                    Geometry = new RectangleGeometry(new Rect(0, 0, 32, 32))
                }
            };
            cell.Freeze();
            return cell;
        }
    }
}
