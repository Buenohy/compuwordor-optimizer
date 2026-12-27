using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using CMOptimizer.Core;

namespace CMOptimizer.Controls
{
    /// <summary>Ícone vetorial do Phosphor. A cor padrão é a do texto em volta.</summary>
    public sealed class Icon : FrameworkElement
    {
        private static readonly Dictionary<string, Geometry> Cache = new();

        public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(string), typeof(Icon),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(nameof(Size), typeof(double), typeof(Icon),
            new FrameworkPropertyMetadata(18d, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(Icon),
            new FrameworkPropertyMetadata(SystemColors.ControlTextBrush, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

        public string? Kind { get => (string?)GetValue(KindProperty); set => SetValue(KindProperty, value); }
        public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
        public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

        static Icon()
        {
            // Como metadado, e não no construtor: assim um modelo ainda pode alinhar o ícone de outro jeito.
            IsHitTestVisibleProperty.OverrideMetadata(typeof(Icon), new UIPropertyMetadata(false));
            VerticalAlignmentProperty.OverrideMetadata(typeof(Icon), new FrameworkPropertyMetadata(VerticalAlignment.Center));
            HorizontalAlignmentProperty.OverrideMetadata(typeof(Icon), new FrameworkPropertyMetadata(HorizontalAlignment.Center));
        }

        internal static bool Exists(string kind) => IconData.Map.ContainsKey(kind);

        private static Geometry? Load(string kind)
        {
            if (Cache.TryGetValue(kind, out var g)) return g;
            if (!IconData.Map.TryGetValue(kind, out var data)) { Log.Warn("Ícone não encontrado: " + kind); return null; }
            g = Geometry.Parse(data);
            g.Freeze();
            return Cache[kind] = g;
        }

        protected override Size MeasureOverride(Size available) => new(Size, Size);

        protected override void OnRender(DrawingContext dc)
        {
            if (string.IsNullOrEmpty(Kind) || Load(Kind!) is not { } g) return;
            dc.PushTransform(new ScaleTransform(Size / 256, Size / 256));
            dc.DrawGeometry(Foreground, null, g);
            dc.Pop();
        }
    }

    /// <summary>Propriedades extras para os controles padrão do WPF.</summary>
    public static class Ui
    {
        public static readonly DependencyProperty IconProperty = DependencyProperty.RegisterAttached("Icon", typeof(string), typeof(Ui), new PropertyMetadata(null));
        public static string? GetIcon(DependencyObject o) => (string?)o.GetValue(IconProperty);
        public static void SetIcon(DependencyObject o, string? v) => o.SetValue(IconProperty, v);

        public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.RegisterAttached("Placeholder", typeof(string), typeof(Ui), new PropertyMetadata(null));
        public static string? GetPlaceholder(DependencyObject o) => (string?)o.GetValue(PlaceholderProperty);
        public static void SetPlaceholder(DependencyObject o, string? v) => o.SetValue(PlaceholderProperty, v);

        /// <summary>Texto pequeno em cima do número, nos cartões da tela inicial.</summary>
        public static readonly DependencyProperty CaptionProperty = DependencyProperty.RegisterAttached("Caption", typeof(string), typeof(Ui), new PropertyMetadata(null));
        public static string? GetCaption(DependencyObject o) => (string?)o.GetValue(CaptionProperty);
        public static void SetCaption(DependencyObject o, string? v) => o.SetValue(CaptionProperty, v);

        /// <summary>A janela está no modo compacto. Vale para tudo que está dentro dela.</summary>
        public static readonly DependencyProperty CompactProperty = DependencyProperty.RegisterAttached("Compact", typeof(bool), typeof(Ui),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));
        public static bool GetCompact(DependencyObject o) => (bool)o.GetValue(CompactProperty);
        public static void SetCompact(DependencyObject o, bool v) => o.SetValue(CompactProperty, v);

        /// <summary>Há uma página anterior: o título mostra a seta de voltar (só na janela compacta).</summary>
        public static readonly DependencyProperty CanBackProperty = DependencyProperty.RegisterAttached("CanBack", typeof(bool), typeof(Ui),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));
        public static bool GetCanBack(DependencyObject o) => (bool)o.GetValue(CanBackProperty);
        public static void SetCanBack(DependencyObject o, bool v) => o.SetValue(CanBackProperty, v);
        public static readonly System.Windows.Input.RoutedCommand Back = new("Voltar", typeof(Ui));

        /// <summary>Mostra o escudo de "precisa de administrador" no botão.</summary>
        public static readonly DependencyProperty AdminProperty = DependencyProperty.RegisterAttached("Admin", typeof(bool), typeof(Ui), new PropertyMetadata(false));
        public static bool GetAdmin(DependencyObject o) => (bool)o.GetValue(AdminProperty);
        public static void SetAdmin(DependencyObject o, bool v) => o.SetValue(AdminProperty, v);
    }

    /// <summary>Verdadeiro quando há um valor. Para os gatilhos dos estilos.</summary>
    public sealed class HasValue : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => value != null;
        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();
    }
}
