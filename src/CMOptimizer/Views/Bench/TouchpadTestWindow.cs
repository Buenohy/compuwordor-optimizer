using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CMOptimizer.Views.Bench
{
    /// <summary>
    /// A área de teste do touchpad (seção 13): rastro do movimento, contagem de cliques E/D e
    /// duplo, arrastar e rolagem de dois dedos (chega como roda). Funciona do Win7 em diante
    /// porque usa só eventos de mouse. Esc fecha; o resumo fica em <see cref="Result"/>.
    /// </summary>
    internal sealed class TouchpadTestWindow : Window
    {
        private readonly Canvas _canvas = new Canvas { Background = Brushes.Black };
        private readonly TextBlock _board;
        private int _left, _right, _doubles;
        private bool _rolou;
        private bool _dragged;
        private Point _last;
        private bool _hasLast;

        public string Result =>
            $"{_left}× esquerdo, {_right}× direito, {_doubles}× duplo, " +
            (_dragged ? "arrastou" : "não arrastou") + ", rolagem " + (_rolou ? "OK" : "não vista");

        public TouchpadTestWindow()
        {
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            // Maximizada só depois de nascer, no monitor onde a janela abriu (não no primário).
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Loaded += (_, _) => WindowState = WindowState.Maximized;
            ShowInTaskbar = false;
            _board = new TextBlock
            {
                Foreground = Brushes.Gray,
                FontSize = 16,
                Margin = new Thickness(24)
            };
            Canvas.SetLeft(_board, 0);
            Canvas.SetTop(_board, 0);
            _canvas.Children.Add(_board);
            Content = _canvas;
            Paint();

            MouseMove += (_, e) => Trail(e);
            MouseDown += (_, e) =>
            {
                if (e.ChangedButton == MouseButton.Left) { _left++; if (e.ClickCount == 2) _doubles++; }
                if (e.ChangedButton == MouseButton.Right) _right++;
                Paint();
            };
            // Soma de deltas se cancela em rolagens simétricas (sobe-e-desce = 0): basta ter rolado uma vez.
            MouseWheel += (_, e) => { if (e.Delta != 0) _rolou = true; Paint(); };
            KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        }

        private void Trail(MouseEventArgs e)
        {
            var p = e.GetPosition(_canvas);
            var dragging = e.LeftButton == MouseButtonState.Pressed;
            if (dragging) _dragged = true;
            if (_hasLast && (Math.Abs(p.X - _last.X) + Math.Abs(p.Y - _last.Y)) < 2) return;
            var line = new Line
            {
                X1 = _hasLast ? _last.X : p.X,
                Y1 = _hasLast ? _last.Y : p.Y,
                X2 = p.X,
                Y2 = p.Y,
                Stroke = dragging ? Brushes.Orange : Brushes.LimeGreen,
                StrokeThickness = dragging ? 4 : 2
            };
            _canvas.Children.Add(line);
            // O rastro não cresce sem limite: as linhas velhas saem (a etiqueta fica no índice 0).
            if (_canvas.Children.Count > 2500) _canvas.Children.RemoveAt(1);
            _last = p;
            _hasLast = true;
            Paint();
        }

        private void Paint() => _board.Text =
            "Deslize (rastro verde), arraste segurando (laranja), clique E/D, duplo e role com 2 dedos. Esc sai.\n" + Result;
    }
}
