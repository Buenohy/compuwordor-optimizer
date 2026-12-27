using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CMOptimizer.Controls
{
    /// <summary>
    /// O último minuto em colunas de blocos: cada coluna é um segundo, e a de agora fica na direita. Acima do limite, os
    /// blocos mudam de cor. É o mesmo desenho do mapa de memória, só que andando no tempo.
    /// </summary>
    public sealed class BlockWave : ThemedElement
    {
        private IReadOnlyList<double?> _values = new double?[0];
        private double? _warn;
        private Func<double, string> _text = v => (v * 100).ToString("0") + "%";
        private string _name = "";
        private readonly ToolTip _tip = new() { Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse, Visibility = Visibility.Collapsed };
        private int _hover = -1;

        public static readonly DependencyProperty RowsProperty = DependencyProperty.Register(nameof(Rows), typeof(int), typeof(BlockWave), new FrameworkPropertyMetadata(6, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty CellProperty = DependencyProperty.Register(nameof(Cell), typeof(double), typeof(BlockWave), new FrameworkPropertyMetadata(8d, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
        public int Rows { get => (int)GetValue(RowsProperty); set => SetValue(RowsProperty, value); }
        public double Cell { get => (double)GetValue(CellProperty); set => SetValue(CellProperty, value); }
        private double Gap => Cell >= 7 ? 3 : 2;

        public BlockWave() { ToolTip = _tip; ToolTipService.SetInitialShowDelay(this, 120); }

        /// <summary>Do mais antigo para o mais novo, de 0 a 1; nulo onde não houve leitura.</summary>
        public void Show(string name, IReadOnlyList<double?> values, double? warn = null, Func<double, string>? text = null)
        {
            (_name, _values, _warn) = (name, values, warn);
            if (text != null) _text = text;
            if (_hover >= 0) Tell(_hover);
            InvalidateVisual();
        }

        protected override Size MeasureOverride(Size a) => new(double.IsInfinity(a.Width) ? 200 : a.Width, Rows * (Cell + Gap) - Gap);

        private int Columns => Math.Max(1, (int)((ActualWidth + Gap) / (Cell + Gap)));
        private double Step => Columns > 1 ? (ActualWidth - Cell) / (Columns - 1) : Cell + Gap;
        /// <summary>O valor de uma coluna, contando da direita; nulo onde ainda não há leitura.</summary>
        private double? At(int column) { int i = _values.Count - Columns + column; return i >= 0 && i < _values.Count ? _values[i] : null; }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            Brush on = (Brush)FindResource("Accent"), over = (Brush)FindResource("Attention"), off = (Brush)FindResource("BlockOff");
            int cols = Columns;
            for (int c = 0; c < cols; c++)
            {
                double x = Math.Round(c * Step);
                var v = At(c);
                int lit = v is { } n ? n <= 0 ? 0 : Math.Max(1, (int)Math.Round(Math.Min(1, n) * Rows)) : 0;
                for (int r = 0; r < Rows; r++)
                {
                    // Os blocos apagados mostram a escala: dá para ver quanto falta para encher.
                    var brush = Rows - 1 - r >= lit ? off : v >= _warn ? over : on;
                    dc.DrawRoundedRectangle(brush, null, new Rect(x, r * (Cell + Gap), Cell, Cell), Cell >= 7 ? 2 : 1.5, Cell >= 7 ? 2 : 1.5);
                }
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int c = (int)(e.GetPosition(this).X / Step);
            if (c == _hover) return;
            _hover = c;
            Tell(c);
        }

        protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); _hover = -1; }

        private void Tell(int column)
        {
            var v = At(column);
            _tip.Visibility = v == null ? Visibility.Collapsed : Visibility.Visible;
            if (v == null) return;
            int ago = Columns - 1 - column;
            _tip.Content = $"{_text(v.Value)} {(ago <= 0 ? "agora" : ago == 1 ? "há 1 segundo" : $"há {ago} segundos")}";
        }

        protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new Peer(this);

        private sealed class Peer : System.Windows.Automation.Peers.FrameworkElementAutomationPeer
        {
            private readonly BlockWave _wave;
            public Peer(BlockWave w) : base(w) { _wave = w; }
            protected override string GetNameCore()
            {
                var known = _wave._values.Where(v => v != null).Select(v => v!.Value).ToList();
                return known.Count == 0 ? _wave._name + ": sem leitura" : $"{_wave._name}: {_wave._text(known[known.Count - 1])} agora, máximo de {_wave._text(known.Max())} no último minuto";
            }
            protected override System.Windows.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() => System.Windows.Automation.Peers.AutomationControlType.Image;
        }
    }
}
