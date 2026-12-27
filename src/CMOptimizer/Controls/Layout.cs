using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace CMOptimizer.Controls
{
    /// <summary>
    /// Troca entre a janela completa e a compacta. As medidas (margens, letras, colunas) ficam em
    /// Themes/Full.xaml e Themes/Compact.xaml; as páginas são as mesmas nas duas.
    /// </summary>
    public static class Layout
    {
        public static bool IsCompact { get; private set; }
        public static event Action? Changed;
        private static ResourceDictionary? _sizes;

        public static void Apply(bool compact)
        {
            var res = Application.Current.Resources.MergedDictionaries;
            var next = new ResourceDictionary { Source = new Uri($"/CMOptimizer;component/Themes/{(compact ? "Compact" : "Full")}.xaml", UriKind.Relative) };
            // Entram as medidas novas antes de sair as antigas, como no tema.
            res.Insert(0, next);
            if (_sizes != null) res.Remove(_sizes);
            _sizes = next;
            IsCompact = compact;
            Changed?.Invoke();
        }
    }

    /// <summary>Base dos painéis que mudam de forma na janela compacta.</summary>
    public abstract class FlexPanel : Panel
    {
        public static readonly DependencyProperty GapProperty = DependencyProperty.Register(nameof(Gap), typeof(double), typeof(FlexPanel),
            new FrameworkPropertyMetadata(16d, FrameworkPropertyMetadataOptions.AffectsMeasure));
        /// <summary>Espaço entre as partes.</summary>
        public double Gap { get => (double)GetValue(GapProperty); set => SetValue(GapProperty, value); }

        protected bool Compact => Ui.GetCompact(this);
        protected List<UIElement> Shown => InternalChildren.Cast<UIElement>().Where(c => c.Visibility != Visibility.Collapsed).ToList();
        protected static Size Open(double width) => new(width, double.PositiveInfinity);
    }

    /// <summary>
    /// Duas partes: a principal à esquerda e a de lado (botões, chave) à direita. Quando a principal ficaria
    /// estreita demais, a de lado desce para baixo dela.
    /// </summary>
    public sealed class Split : FlexPanel
    {
        public static readonly DependencyProperty MinMainProperty = DependencyProperty.Register(nameof(MinMain), typeof(double), typeof(Split),
            new FrameworkPropertyMetadata(170d, FrameworkPropertyMetadataOptions.AffectsMeasure));
        public static readonly DependencyProperty StackProperty = DependencyProperty.Register(nameof(Stack), typeof(bool), typeof(Split),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsMeasure));
        public static readonly DependencyProperty BelowProperty = DependencyProperty.Register(nameof(Below), typeof(double), typeof(Split),
            new FrameworkPropertyMetadata(10d, FrameworkPropertyMetadataOptions.AffectsMeasure));

        /// <summary>Menor largura aceitável para a parte principal.</summary>
        public double MinMain { get => (double)GetValue(MinMainProperty); set => SetValue(MinMainProperty, value); }
        /// <summary>Na janela compacta, sempre uma embaixo da outra.</summary>
        public bool Stack { get => (bool)GetValue(StackProperty); set => SetValue(StackProperty, value); }
        /// <summary>Espaço quando a parte de lado desce.</summary>
        public double Below { get => (double)GetValue(BelowProperty); set => SetValue(BelowProperty, value); }

        private bool _stacked;

        private (UIElement? Main, UIElement? Side) Parts()
        {
            UIElement? At(int i) => InternalChildren.Count > i && InternalChildren[i].Visibility != Visibility.Collapsed ? InternalChildren[i] : null;
            return (At(0), At(1));
        }

        protected override Size MeasureOverride(Size a)
        {
            var (main, side) = Parts();
            foreach (UIElement c in InternalChildren) if (c != main && c != side) c.Measure(default);
            side?.Measure(Open(a.Width));
            var s = side?.DesiredSize ?? default;
            if (s.Width <= 0) { _stacked = false; main?.Measure(a); return main?.DesiredSize ?? default; }
            if (main == null) { _stacked = false; return s; }
            var left = a.Width - s.Width - Gap;
            _stacked = !double.IsInfinity(a.Width) && ((Stack && Compact) || left < MinMain);
            main.Measure(Open(_stacked ? a.Width : Math.Max(0, left)));
            var m = main.DesiredSize;
            return _stacked ? new Size(Math.Max(m.Width, s.Width), m.Height + (m.Height > 0 ? Below : 0) + s.Height) : new Size(m.Width + Gap + s.Width, Math.Max(m.Height, s.Height));
        }

        protected override Size ArrangeOverride(Size f)
        {
            var (main, side) = Parts();
            foreach (UIElement c in InternalChildren) if (c != main && c != side) c.Arrange(default);
            var s = side?.DesiredSize ?? default;
            if (side == null || s.Width <= 0) { side?.Arrange(default); main?.Arrange(new Rect(f)); }
            else if (main == null) side.Arrange(new Rect(f));
            else if (_stacked)
            {
                var top = Math.Max(0, f.Height - s.Height);
                main.Arrange(new Rect(0, 0, f.Width, Math.Min(main.DesiredSize.Height, top)));
                side.Arrange(new Rect(0, top, f.Width, s.Height));
            }
            else
            {
                main.Arrange(new Rect(0, 0, Math.Max(0, f.Width - s.Width - Gap), f.Height));
                side.Arrange(new Rect(Math.Max(0, f.Width - s.Width), 0, s.Width, f.Height));
            }
            return f;
        }
    }

    /// <summary>Botões e filtros lado a lado. Na janela compacta ocupam a largura toda e passam para a linha de baixo quando não cabem.</summary>
    public sealed class Actions : FlexPanel
    {
        /// <summary>Quem fica com a largura que sobra. Sem ninguém marcado, todos crescem igual.</summary>
        public static readonly DependencyProperty GrowProperty = DependencyProperty.RegisterAttached("Grow", typeof(bool), typeof(Actions), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentArrange));
        public static bool GetGrow(DependencyObject o) => (bool)o.GetValue(GrowProperty);
        public static void SetGrow(DependencyObject o, bool v) => o.SetValue(GrowProperty, v);

        private readonly List<List<UIElement>> _rows = new();
        private bool _fill;

        static Actions() => GapProperty.OverrideMetadata(typeof(Actions), new FrameworkPropertyMetadata(10d, FrameworkPropertyMetadataOptions.AffectsMeasure));

        protected override void OnVisualChildrenChanged(DependencyObject added, DependencyObject removed)
        {
            base.OnVisualChildrenChanged(added, removed);
            if (added is FrameworkElement e) e.HorizontalAlignment = HorizontalAlignment.Stretch; // a largura quem decide é este painel
        }

        protected override Size MeasureOverride(Size a)
        {
            _rows.Clear();
            _fill = Compact && !double.IsInfinity(a.Width);
            double used = 0, width = 0, height = 0;
            foreach (var c in Shown)
            {
                c.Measure(Open(a.Width));
                var w = c.DesiredSize.Width;
                if (w <= 0) continue;
                if (_rows.Count == 0 || (_fill && used + Gap + w > a.Width)) { _rows.Add(new List<UIElement>()); used = w; }
                else used += Gap + w;
                _rows[_rows.Count - 1].Add(c);
                width = Math.Max(width, used);
            }
            foreach (var r in _rows) height += r.Max(c => c.DesiredSize.Height);
            return new Size(_fill && _rows.Count > 0 ? a.Width : width, height + Math.Max(0, _rows.Count - 1) * 8);
        }

        protected override Size ArrangeOverride(Size f)
        {
            double y = 0;
            foreach (var row in _rows)
            {
                var h = row.Max(c => c.DesiredSize.Height);
                var spare = _fill ? Math.Max(0, f.Width - row.Sum(c => c.DesiredSize.Width) - Gap * (row.Count - 1)) : 0;
                var growers = row.Where(GetGrow).ToList();
                if (growers.Count == 0) growers = row;
                double x = 0;
                foreach (var c in row)
                {
                    var w = c.DesiredSize.Width + (growers.Contains(c) ? spare / growers.Count : 0);
                    c.Arrange(new Rect(x, _rows.Count == 1 ? 0 : y, w, _rows.Count == 1 ? f.Height : h));
                    x += w + Gap;
                }
                y += h + 8;
            }
            return f;
        }
    }

    /// <summary>Grade de cartões iguais: quantos couberem por linha, esticados até a borda.</summary>
    public sealed class Tiles : FlexPanel
    {
        public static readonly DependencyProperty MinProperty = DependencyProperty.Register(nameof(Min), typeof(double), typeof(Tiles), new FrameworkPropertyMetadata(200d, FrameworkPropertyMetadataOptions.AffectsMeasure));
        /// <summary>Menor largura de um cartão.</summary>
        public double Min { get => (double)GetValue(MinProperty); set => SetValue(MinProperty, value); }

        static Tiles() => GapProperty.OverrideMetadata(typeof(Tiles), new FrameworkPropertyMetadata(8d, FrameworkPropertyMetadataOptions.AffectsMeasure));

        private int Columns(double width) => Math.Max(1, (int)((width + Gap) / (Min + Gap)));

        protected override Size MeasureOverride(Size a)
        {
            var list = Shown;
            var width = double.IsInfinity(a.Width) ? 600 : a.Width;
            int n = Columns(width);
            var w = Math.Max(0, (width - Gap * (n - 1)) / n);
            foreach (var c in list) c.Measure(Open(w));
            double height = 0;
            for (int i = 0; i < list.Count; i += n) height += list.Skip(i).Take(n).Max(c => c.DesiredSize.Height) + Gap;
            return new Size(width, Math.Max(0, height - Gap));
        }

        protected override Size ArrangeOverride(Size f)
        {
            var list = Shown;
            int n = Columns(f.Width);
            var w = Math.Max(0, (f.Width - Gap * (n - 1)) / n);
            double y = 0;
            for (int i = 0; i < list.Count; i += n)
            {
                var row = list.Skip(i).Take(n).ToList();
                var h = row.Max(c => c.DesiredSize.Height);
                for (int k = 0; k < row.Count; k++) row[k].Arrange(new Rect(k * (w + Gap), y, w, h));
                y += h + Gap;
            }
            return f;
        }
    }

    /// <summary>Duas colunas na janela completa; na compacta, uma embaixo da outra.</summary>
    public sealed class Columns : FlexPanel
    {
        /// <summary>Parte da largura que fica com a primeira coluna, de 0 a 1.</summary>
        public double First { get; set; } = .5;
        public double MaxFirst { get; set; } = double.PositiveInfinity;

        private double Left(double width) => Math.Min(MaxFirst, Math.Max(0, (width - Gap) * First));

        protected override Size MeasureOverride(Size a)
        {
            var list = Shown;
            if (list.Count == 0) return default;
            if (Compact || double.IsInfinity(a.Width))
            {
                double h = 0;
                foreach (var c in list) { c.Measure(Open(a.Width)); h += c.DesiredSize.Height; }
                return new Size(list.Max(c => c.DesiredSize.Width), h + 12 * (list.Count - 1));
            }
            var left = Left(a.Width);
            list[0].Measure(Open(left));
            foreach (var c in list.Skip(1)) c.Measure(Open(Math.Max(0, a.Width - Gap - left)));
            return new Size(a.Width, list.Max(c => c.DesiredSize.Height));
        }

        protected override Size ArrangeOverride(Size f)
        {
            var list = Shown;
            if (list.Count == 0) return f;
            if (Compact)
            {
                double y = 0;
                foreach (var c in list) { c.Arrange(new Rect(0, y, f.Width, c.DesiredSize.Height)); y += c.DesiredSize.Height + 12; }
                return f;
            }
            var left = Left(f.Width);
            list[0].Arrange(new Rect(0, 0, left, f.Height));
            foreach (var c in list.Skip(1)) c.Arrange(new Rect(left + Gap, 0, Math.Max(0, f.Width - Gap - left), f.Height));
            return f;
        }
    }
}
