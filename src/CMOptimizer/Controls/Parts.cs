using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CMOptimizer.Services;

namespace CMOptimizer.Controls
{
    /// <summary>Título da página, uma frase do que ela faz e os botões à direita.</summary>
    public sealed class PageHeader : ContentControl
    {
        public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(PageHeader), new PropertyMetadata(""));
        public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(nameof(Description), typeof(string), typeof(PageHeader), new PropertyMetadata(""));
        public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
        public string Description { get => (string)GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }
        public PageHeader() { Focusable = false; }
    }

    /// <summary>Linha de lista: ícone, título, explicação e um controle à direita.</summary>
    public sealed class Row : ContentControl
    {
        public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(Row), new PropertyMetadata(""));
        public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(nameof(Description), typeof(string), typeof(Row), new PropertyMetadata(""));
        public static readonly DependencyProperty IconProperty = DependencyProperty.Register(nameof(Icon), typeof(string), typeof(Row), new PropertyMetadata(null));
        public static readonly DependencyProperty IconBrushProperty = DependencyProperty.Register(nameof(IconBrush), typeof(Brush), typeof(Row), new PropertyMetadata(null));
        public static readonly DependencyProperty NoteProperty = DependencyProperty.Register(nameof(Note), typeof(string), typeof(Row), new PropertyMetadata(null));
        public static readonly DependencyProperty AdminProperty = DependencyProperty.Register(nameof(Admin), typeof(bool), typeof(Row), new PropertyMetadata(false));
        public static readonly DependencyProperty LastProperty = DependencyProperty.Register(nameof(Last), typeof(bool), typeof(Row), new PropertyMetadata(false));

        public static readonly DependencyProperty LeadProperty = DependencyProperty.Register(nameof(Lead), typeof(object), typeof(Row), new PropertyMetadata(null));
        /// <summary>Um controle no lugar do ícone, como a caixa de marcar.</summary>
        public object? Lead { get => GetValue(LeadProperty); set => SetValue(LeadProperty, value); }

        public static readonly DependencyProperty FooterProperty = DependencyProperty.Register(nameof(Footer), typeof(object), typeof(Row), new PropertyMetadata(null, (o, e) =>
        {
            // Entra na árvore lógica para os nomes e a herança funcionarem como no conteúdo.
            if (e.OldValue != null) ((Row)o).RemoveLogicalChild(e.OldValue);
            if (e.NewValue != null) ((Row)o).AddLogicalChild(e.NewValue);
            ((Row)o).HasFooter = e.NewValue != null;
        }));
        public static readonly DependencyProperty HasFooterProperty = DependencyProperty.Register(nameof(HasFooter), typeof(bool), typeof(Row), new PropertyMetadata(false));
        public bool HasFooter { get => (bool)GetValue(HasFooterProperty); private set => SetValue(HasFooterProperty, value); }

        public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
        public string Description { get => (string)GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }
        /// <summary>Algo que ocupa a largura toda, embaixo do texto e do controle.</summary>
        public object? Footer { get => GetValue(FooterProperty); set => SetValue(FooterProperty, value); }
        public string? Icon { get => (string?)GetValue(IconProperty); set => SetValue(IconProperty, value); }
        public Brush? IconBrush { get => (Brush?)GetValue(IconBrushProperty); set => SetValue(IconBrushProperty, value); }
        /// <summary>Observação curta, em cor mais apagada, embaixo da explicação.</summary>
        public string? Note { get => (string?)GetValue(NoteProperty); set => SetValue(NoteProperty, value); }
        public bool Admin { get => (bool)GetValue(AdminProperty); set => SetValue(AdminProperty, value); }
        /// <summary>Última da lista: sem a linha divisória embaixo.</summary>
        public bool Last { get => (bool)GetValue(LastProperty); set => SetValue(LastProperty, value); }
        public Row() { Focusable = false; }
    }

    /// <summary>Painel que abre e fecha pelo título: ícone, nome, um resumo à direita e, se for o caso, um botão que não abre o painel.</summary>
    public sealed class Fold : ContentControl
    {
        public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(Fold), new PropertyMetadata(""));
        public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(Fold), new PropertyMetadata(""));
        public static readonly DependencyProperty SideProperty = DependencyProperty.Register(nameof(Side), typeof(string), typeof(Fold), new PropertyMetadata(""));
        public static readonly DependencyProperty SideBrushProperty = DependencyProperty.Register(nameof(SideBrush), typeof(Brush), typeof(Fold), new PropertyMetadata(null));
        public static readonly DependencyProperty IconProperty = DependencyProperty.Register(nameof(Icon), typeof(string), typeof(Fold), new PropertyMetadata(null));
        public static readonly DependencyProperty ImageProperty = DependencyProperty.Register(nameof(Image), typeof(ImageSource), typeof(Fold), new PropertyMetadata(null));
        public static readonly DependencyProperty ExtraProperty = DependencyProperty.Register(nameof(Extra), typeof(object), typeof(Fold), new PropertyMetadata(null));
        public static readonly DependencyProperty IsOpenProperty = DependencyProperty.Register(nameof(IsOpen), typeof(bool), typeof(Fold), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (o, e) => ((Fold)o).Toggled?.Invoke((bool)e.NewValue)));
        public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
        /// <summary>Uma linha embaixo do título; vazia, some.</summary>
        public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
        public string Side { get => (string)GetValue(SideProperty); set => SetValue(SideProperty, value); }
        public Brush? SideBrush { get => (Brush?)GetValue(SideBrushProperty); set => SetValue(SideBrushProperty, value); }
        public string? Icon { get => (string?)GetValue(IconProperty); set => SetValue(IconProperty, value); }
        /// <summary>O ícone do próprio programa, no lugar do desenho.</summary>
        public ImageSource? Image { get => (ImageSource?)GetValue(ImageProperty); set => SetValue(ImageProperty, value); }
        public object? Extra { get => GetValue(ExtraProperty); set => SetValue(ExtraProperty, value); }
        public bool IsOpen { get => (bool)GetValue(IsOpenProperty); set => SetValue(IsOpenProperty, value); }
        public event Action<bool>? Toggled;
        public Fold() { Focusable = false; }
    }

    /// <summary>Mensagem para listas vazias: o que aconteceu e o que fazer.</summary>
    public sealed class EmptyState : ContentControl
    {
        public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(EmptyState), new PropertyMetadata(""));
        public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(nameof(Description), typeof(string), typeof(EmptyState), new PropertyMetadata(""));
        public static readonly DependencyProperty IconProperty = DependencyProperty.Register(nameof(Icon), typeof(string), typeof(EmptyState), new PropertyMetadata("check-circle"));
        public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
        public string Description { get => (string)GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }
        public string Icon { get => (string)GetValue(IconProperty); set => SetValue(IconProperty, value); }
        public EmptyState() { Focusable = false; }
    }

    /// <summary>Fileira de blocos do exame: um bloco por verificação, na cor do resultado.</summary>
    public sealed class CheckStrip : ThemedElement
    {
        private Level?[] _levels = new Level?[0];
        private string[] _names = new string[0];
        private readonly ToolTip _tip = new() { Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse };
        private int _hover = -1;

        /// <summary>Uma cor só para todos os prontos, em vez da cor do resultado.</summary>
        public string? Tone { get; set; }

        static CheckStrip() => HeightProperty.OverrideMetadata(typeof(CheckStrip), new FrameworkPropertyMetadata(28d));
        public CheckStrip() { ToolTip = _tip; ToolTipService.SetInitialShowDelay(this, 150); }

        /// <summary>Nulo é uma verificação que ainda não terminou.</summary>
        public void Show(IReadOnlyList<Level?> levels, IReadOnlyList<string> names)
        {
            _levels = new List<Level?>(levels).ToArray();
            _names = new List<string>(names).ToArray();
            InvalidateVisual();
        }

        public static string BrushOf(Level l) => l switch
        {
            Level.Ok => "OkFill", Level.Info => "InfoFill", Level.Attention => "AttentionFill", Level.Critical => "CriticalFill", _ => "Text3"
        };

        public static string IconOf(Level l) => l switch
        {
            Level.Ok => "check-circle.fill", Level.Info => "info.fill", Level.Attention => "warning.fill", Level.Critical => "x-circle.fill", _ => "question.fill"
        };

        private double Step => _levels.Length == 0 ? 0 : (ActualWidth + 4) / _levels.Length;

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            var pen = new Pen((Brush)FindResource("BlockEmpty"), 1); pen.Freeze();
            for (int i = 0; i < _levels.Length; i++)
            {
                double x = Math.Round(i * Step), w = Math.Max(2, Math.Round((i + 1) * Step) - x - 4);
                if (_levels[i] is { } l) dc.DrawRoundedRectangle((Brush)FindResource(Tone ?? BrushOf(l)), null, new Rect(x, 0, w, ActualHeight), 3, 3);
                else dc.DrawRoundedRectangle(null, pen, new Rect(x + .5, .5, w - 1, ActualHeight - 1), 3, 3);
            }
        }

        protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int i = Step > 0 ? (int)(e.GetPosition(this).X / Step) : -1;
            if (i == _hover) return;
            _hover = i;
            bool ok = i >= 0 && i < _names.Length;
            _tip.Visibility = ok ? Visibility.Visible : Visibility.Collapsed;
            if (ok) _tip.Content = _names[i];
        }
    }

    /// <summary>Fileira de blocos com um traço no limite: dá para ver quanto falta para ele agir.</summary>
    public sealed class LimitBar : ThemedElement
    {
        private const double Cell = 8, Gap = 3, Tall = 16;
        private double _value, _limit = 1;

        /// <summary>Os dois de 0 a 1.</summary>
        public void Show(double value, double limit) { _value = Math.Max(0, Math.Min(1, value)); _limit = Math.Max(0, Math.Min(1, limit)); InvalidateVisual(); }

        protected override Size MeasureOverride(Size a) => new(double.IsInfinity(a.Width) ? 200 : a.Width, Tall);

        protected override void OnRender(DrawingContext dc)
        {
            int n = Math.Max(1, (int)((ActualWidth + Gap) / (Cell + Gap)));
            double step = n > 1 ? (ActualWidth - Cell) / (n - 1) : Cell + Gap, top = (Tall - Cell) / 2;
            int lit = _value <= 0 ? 0 : Math.Max(1, (int)Math.Round(_value * n)), mark = Math.Max(1, Math.Min(n - 1, (int)Math.Round(_limit * n)));
            // Perto do traço o arredondamento engana: passou do limite, aparece passado; não passou, não aparece.
            lit = _value >= _limit ? Math.Max(lit, mark + 1) : Math.Min(lit, mark);
            var on = (Brush)FindResource("Accent");
            var over = (Brush)FindResource("Attention");
            var off = (Brush)FindResource("Raised");
            for (int i = 0; i < n; i++) dc.DrawRoundedRectangle(i >= lit ? off : i < mark ? on : over, null, new Rect(Math.Round(i * step), top, Cell, Cell), 2, 2);
            dc.DrawRectangle((Brush)FindResource("Text"), null, new Rect(Math.Round(mark * step - Gap), 0, 2, Tall));
        }
    }

    /// <summary>Termômetro em blocos, de 20 a 110 °C: aceso até a temperatura de agora, contorno na mais alta e um traço onde começa a ficar quente.</summary>
    public sealed class HeatBar : ThemedElement
    {
        private const double Cell = 8, Gap = 3, Tall = 16, From = 20, To = 110;
        private double _now, _peak, _warn = 85, _limit = 95;

        public void Show(double now, double peak, double warn, double limit) { (_now, _peak, _warn, _limit) = (now, peak, warn, limit); InvalidateVisual(); }

        protected override Size MeasureOverride(Size a) => new(double.IsInfinity(a.Width) ? 200 : a.Width, Tall);

        protected override void OnRender(DrawingContext dc)
        {
            int n = Math.Max(2, (int)((ActualWidth + Gap) / (Cell + Gap)));
            double step = (ActualWidth - Cell) / (n - 1), top = (Tall - Cell) / 2;
            int At(double t) => (int)Math.Round(Math.Max(0, Math.Min(1, (t - From) / (To - From))) * n);
            int warn = Math.Max(1, Math.Min(n - 1, At(_warn))), limit = Math.Max(warn + 1, At(_limit)), lit = Math.Max(1, At(_now)), peak = At(_peak);
            // Perto do traço o arredondamento engana: só passa dele quem passou mesmo.
            lit = _now >= _warn ? Math.Max(lit, warn + 1) : Math.Min(lit, warn);
            string Tone(int i) => i < warn ? "Accent" : i < limit ? "Attention" : "Critical";
            for (int i = 0; i < n; i++)
            {
                var r = new Rect(Math.Round(i * step), top, Cell, Cell);
                if (i < lit) dc.DrawRoundedRectangle((Brush)FindResource(Tone(i)), null, r, 2, 2);
                else if (i == peak - 1) { var pen = new Pen((Brush)FindResource(Tone(i)), 1); r.Inflate(-.5, -.5); dc.DrawRoundedRectangle((Brush)FindResource("Raised"), pen, r, 2, 2); }
                else dc.DrawRoundedRectangle((Brush)FindResource("Raised"), null, r, 2, 2);
            }
            dc.DrawRectangle((Brush)FindResource("Text"), null, new Rect(Math.Round(warn * step - Gap), 0, 2, Tall));
        }
    }

    /// <summary>Uma linha de blocos de uma cor só, para ligar duas coisas.</summary>
    public sealed class BlockLine : ThemedElement
    {
        private const double Cell = 8, Gap = 3;
        /// <summary>Nome do pincel do tema.</summary>
        public string Brush { get; set; } = "BlockEmpty";
        protected override Size MeasureOverride(Size a) => new(double.IsInfinity(a.Width) ? 60 : a.Width, Cell);
        protected override void OnRender(DrawingContext dc)
        {
            int n = Math.Max(1, (int)((ActualWidth + Gap) / (Cell + Gap)));
            double start = (ActualWidth - (n * (Cell + Gap) - Gap)) / 2;
            var fill = (Brush)FindResource(Brush);
            for (int i = 0; i < n; i++) dc.DrawRoundedRectangle(fill, null, new Rect(Math.Round(start + i * (Cell + Gap)), 0, Cell, Cell), 2, 2);
        }
    }

    /// <summary>Barra fina de uso (memória, disco) dentro das listas.</summary>
    public sealed class UsageBar : ThemedElement
    {
        public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(UsageBar), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(UsageBar), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
        public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }
        static UsageBar() => HeightProperty.OverrideMetadata(typeof(UsageBar), new FrameworkPropertyMetadata(6d));

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRoundedRectangle((Brush)FindResource("Raised"), null, new Rect(0, 0, ActualWidth, ActualHeight), 2, 2);
            var w = Math.Max(0, Math.Min(1, Value)) * ActualWidth;
            if (w > 0) dc.DrawRoundedRectangle(Fill ?? (Brush)FindResource("Accent"), null, new Rect(0, 0, Math.Max(3, w), ActualHeight), 2, 2);
        }
    }
}
