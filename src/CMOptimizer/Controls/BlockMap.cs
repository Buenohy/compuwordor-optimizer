using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CMOptimizer.Controls
{
    /// <summary>Uma fatia do mapa: quanto do total e com que cor.</summary>
    public sealed class BlockSlice
    {
        public string Name { get; }
        public string Text { get; }
        public double Fraction { get; }
        /// <summary>Nome do pincel do tema, para acompanhar claro e escuro.</summary>
        public string Brush { get; }
        public bool Empty { get; }
        public BlockSlice(string name, string text, double fraction, string brush, bool empty = false) { Name = name; Text = text; Fraction = fraction; Brush = brush; Empty = empty; }
    }

    /// <summary>
    /// Mapa de blocos, no espírito do antigo Desfragmentador do Windows: cada bloco é uma parte igual
    /// da memória ou do disco. Quando os números mudam por uma ação da pessoa, os blocos trocam numa varredura.
    /// </summary>
    public sealed class BlockMap : ThemedElement
    {
        private const double Cell = 11, Gap = 3, Radius = 2;
        private IReadOnlyList<BlockSlice> _slices = new BlockSlice[0];
        private int[] _shown = new int[0], _target = new int[0];
        private IReadOnlyList<BlockSlice> _oldSlices = new BlockSlice[0];
        private double _front = double.PositiveInfinity;
        private TimeSpan? _start;
        private int _cols;
        private readonly ToolTip _tip = new();
        private int _hover = -1;

        public static readonly DependencyProperty RowsProperty = DependencyProperty.Register(nameof(Rows), typeof(int), typeof(BlockMap),
            new FrameworkPropertyMetadata(6, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
        public int Rows { get => (int)GetValue(RowsProperty); set => SetValue(RowsProperty, value); }

        public BlockMap()
        {
            _tip.Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse;
            ToolTip = _tip;
            ToolTipService.SetInitialShowDelay(this, 150);
            Unloaded += (_, _) => Stop();
        }

        /// <summary>Troca os dados. Com <paramref name="sweep"/>, a mudança passa pelos blocos da direita para a esquerda.</summary>
        public void Show(IReadOnlyList<BlockSlice> slices, bool sweep = false)
        {
            Stop();
            _oldSlices = _slices;
            _slices = slices;
            _shown = _target;
            _target = Assign(slices, _cols * Rows);
            if (sweep && _shown.Length == _target.Length && _target.Length > 0 && SystemParameters.ClientAreaAnimation && IsVisible)
            {
                _front = _target.Length;
                CompositionTarget.Rendering += Tick;
            }
            else { _shown = _target; _oldSlices = _slices; }
            InvalidateVisual();
        }

        private void Stop()
        {
            CompositionTarget.Rendering -= Tick;
            _start = null;
            _front = double.PositiveInfinity;
            _shown = _target;
            _oldSlices = _slices;
        }

        private void Tick(object? sender, EventArgs e)
        {
            var now = ((RenderingEventArgs)e).RenderingTime;
            _start ??= now;
            var t = (now - _start.Value).TotalMilliseconds / 900;
            if (t >= 1) { Stop(); InvalidateVisual(); return; }
            _front = _target.Length * (1 - t * t * (3 - 2 * t)); // suaviza o começo e o fim
            InvalidateVisual();
        }

        /// <summary>Divide os blocos entre as fatias. Fatia pequena, mas maior que zero, ganha pelo menos um.</summary>
        internal static int[] Assign(IReadOnlyList<BlockSlice> slices, int total)
        {
            var cells = new int[Math.Max(0, total)];
            if (total <= 0 || slices.Count == 0) return cells;
            var sum = slices.Sum(s => Math.Max(0, s.Fraction));
            if (sum <= 0) { for (int i = 0; i < cells.Length; i++) cells[i] = slices.Count - 1; return cells; }
            var counts = slices.Select(s => s.Fraction <= 0 ? 0 : Math.Max(1, (int)Math.Round(s.Fraction / sum * total))).ToArray();
            // Acerta a sobra ou a falta na maior fatia.
            int biggest = Array.IndexOf(counts, counts.Max());
            counts[biggest] += total - counts.Sum();
            int at = 0;
            for (int s = 0; s < counts.Length; s++)
                for (int n = 0; n < counts[s] && at < total; n++) cells[at++] = s;
            return cells;
        }

        protected override Size MeasureOverride(Size available)
        {
            var w = double.IsInfinity(available.Width) ? 600 : available.Width;
            return new Size(w, Rows * (Cell + Gap) - Gap);
        }

        protected override Size ArrangeOverride(Size final)
        {
            var cols = Math.Max(1, (int)((final.Width + Gap) / (Cell + Gap)));
            if (cols != _cols)
            {
                _cols = cols;
                Stop();
                _target = _shown = Assign(_slices, _cols * Rows);
                InvalidateVisual();
            }
            return final;
        }

        // Estica o vão para o mapa terminar alinhado à direita.
        private double Step => _cols > 1 ? (ActualWidth - Cell) / (_cols - 1) : Cell + Gap;

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // para o mouse passar por cima dos vãos também
            if (_target.Length == 0 || _slices.Count == 0) return;
            var line = (Brush)FindResource("BlockEmpty");
            var glow = (Brush)FindResource("Text");
            var pen = new Pen(line, 1); pen.Freeze();
            Brush[] now = _slices.Select(s => (Brush)FindResource(s.Brush)).ToArray();
            Brush[] old = _oldSlices.Select(s => (Brush)FindResource(s.Brush)).ToArray();
            for (int i = 0; i < _target.Length; i++)
            {
                int col = i % _cols, row = i / _cols;
                var r = new Rect(Math.Round(col * Step), row * (Cell + Gap), Cell, Cell);
                bool done = i >= _front;
                var slices = done ? _slices : _oldSlices;
                var index = done ? _target[i] : i < _shown.Length ? _shown[i] : 0;
                if (index >= slices.Count) continue;
                var s = slices[index];
                // O bloco que está sendo trocado agora acende.
                if (!double.IsPositiveInfinity(_front) && i < _front && i > _front - 14 && _target[i] != index) { dc.DrawRoundedRectangle(glow, null, r, Radius, Radius); continue; }
                if (s.Empty) dc.DrawRoundedRectangle(null, pen, new Rect(r.X + .5, r.Y + .5, r.Width - 1, r.Height - 1), Radius, Radius);
                else dc.DrawRoundedRectangle((done ? now : old)[index], null, r, Radius, Radius);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var p = e.GetPosition(this);
            int col = (int)(p.X / Step), row = (int)(p.Y / (Cell + Gap)), i = row * _cols + col;
            int s = i >= 0 && i < _target.Length ? _target[i] : -1;
            if (s == _hover) return;
            _hover = s;
            if (s < 0 || s >= _slices.Count) { _tip.IsOpen = false; _tip.Visibility = Visibility.Collapsed; return; }
            _tip.Visibility = Visibility.Visible;
            _tip.Content = $"{_slices[s].Name}: {_slices[s].Text}";
        }

        protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new Peer(this);

        private sealed class Peer : System.Windows.Automation.Peers.FrameworkElementAutomationPeer
        {
            private readonly BlockMap _map;
            public Peer(BlockMap m) : base(m) { _map = m; }
            protected override string GetNameCore() => string.Join("; ", _map._slices.Select(s => $"{s.Name}: {s.Text}"));
            protected override System.Windows.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() => System.Windows.Automation.Peers.AutomationControlType.Image;
        }
    }

    /// <summary>Barra de progresso em blocos. Sem valor, um grupo de blocos corre de um lado ao outro.</summary>
    public sealed class BlockProgress : ThemedElement
    {
        private const double Cell = 8, Gap = 3;
        private readonly System.Windows.Threading.DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(70) };
        private int _step;

        public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double?), typeof(BlockProgress),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (o, _) => ((BlockProgress)o).Update()));
        /// <summary>De 0 a 1, ou nulo quando não dá para saber.</summary>
        public double? Value { get => (double?)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

        static BlockProgress() => HeightProperty.OverrideMetadata(typeof(BlockProgress), new FrameworkPropertyMetadata(Cell));

        public BlockProgress()
        {
            _timer.Tick += (_, _) => { _step++; InvalidateVisual(); };
            IsVisibleChanged += (_, _) => Update();
            Unloaded += (_, _) => _timer.Stop();
        }

        private void Update() { if (IsVisible && Value == null) _timer.Start(); else _timer.Stop(); InvalidateVisual(); }

        protected override Size MeasureOverride(Size a) => new(double.IsInfinity(a.Width) ? 200 : a.Width, Cell);

        protected override void OnRender(DrawingContext dc)
        {
            int n = Math.Max(1, (int)((ActualWidth + Gap) / (Cell + Gap)));
            var on = (Brush)FindResource("Accent");
            var off = (Brush)FindResource("Raised");
            int filled = Value is { } v ? (int)Math.Round(Math.Max(0, Math.Min(1, v)) * n) : 0;
            int head = _step % (n + 6);
            for (int i = 0; i < n; i++)
            {
                bool lit = Value != null ? i < filled : i <= head && i > head - 6;
                dc.DrawRoundedRectangle(lit ? on : off, null, new Rect(i * (Cell + Gap), 0, Cell, Cell), 2, 2);
            }
        }
    }
}
