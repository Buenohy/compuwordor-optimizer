using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CMOptimizer.Controls
{
    /// <summary>Um bloco por item, na cor do resultado de cada um. Sem cor: ainda na fila.</summary>
    public sealed class BlockGrid : ThemedElement
    {
        private const double Cell = 11, Gap = 3, Radius = 2;
        private IReadOnlyList<(string? Brush, string Text)> _items = new (string?, string)[0];
        private readonly ToolTip _tip = new() { Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse };
        private int _hover = -1;

        /// <summary>Clique num bloco: devolve a posição dele.</summary>
        public event Action<int>? Picked;

        public BlockGrid() { ToolTip = _tip; ToolTipService.SetInitialShowDelay(this, 100); }

        public void Show(IReadOnlyList<(string? Brush, string Text)> items)
        {
            bool resize = items.Count != _items.Count;
            _items = items;
            if (resize) InvalidateMeasure();
            InvalidateVisual();
        }

        private static int Columns(double width) => Math.Max(1, (int)((width + Gap) / (Cell + Gap)));

        protected override Size MeasureOverride(Size a)
        {
            var w = double.IsInfinity(a.Width) ? 600 : a.Width;
            int rows = (_items.Count + Columns(w) - 1) / Columns(w);
            return new Size(w, Math.Max(0, rows * (Cell + Gap) - Gap));
        }

        private int At(Point p)
        {
            int col = (int)(p.X / (Cell + Gap)), i = (int)(p.Y / (Cell + Gap)) * Columns(ActualWidth) + col;
            return col < Columns(ActualWidth) && i >= 0 && i < _items.Count ? i : -1;
        }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            var pen = new Pen((Brush)FindResource("LineStrong"), 1); pen.Freeze();
            int cols = Columns(ActualWidth);
            for (int i = 0; i < _items.Count; i++)
            {
                double x = i % cols * (Cell + Gap), y = i / cols * (Cell + Gap);
                if (_items[i].Brush is { } b) dc.DrawRoundedRectangle((Brush)FindResource(b), null, new Rect(x, y, Cell, Cell), Radius, Radius);
                else dc.DrawRoundedRectangle(null, pen, new Rect(x + .5, y + .5, Cell - 1, Cell - 1), Radius, Radius);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int i = At(e.GetPosition(this));
            if (i == _hover) return;
            _hover = i;
            Cursor = i >= 0 && Picked != null ? Cursors.Hand : null;
            _tip.Visibility = i >= 0 ? Visibility.Visible : Visibility.Collapsed;
            if (i >= 0) _tip.Content = _items[i].Text;
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            int i = At(e.GetPosition(this));
            if (i >= 0) Picked?.Invoke(i);
        }

        protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new Peer(this);

        private sealed class Peer : System.Windows.Automation.Peers.FrameworkElementAutomationPeer
        {
            private readonly BlockGrid _grid;
            public Peer(BlockGrid g) : base(g) { _grid = g; }
            protected override string GetNameCore() => $"{_grid._items.Count(i => i.Brush != null)} de {_grid._items.Count} conferidos";
            protected override System.Windows.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() => System.Windows.Automation.Peers.AutomationControlType.Image;
        }
    }
}
