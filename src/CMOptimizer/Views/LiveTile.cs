using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using CMOptimizer.Controls;

namespace CMOptimizer.Views
{
    /// <summary>Uma medida ao vivo na tela inicial: nome, número de agora, o último minuto em blocos e um detalhe. Clicar leva à página dela.</summary>
    public sealed class LiveTile : Button
    {
        public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(LiveTile), new PropertyMetadata(""));
        public static readonly DependencyProperty NumberProperty = DependencyProperty.Register(nameof(Number), typeof(string), typeof(LiveTile), new PropertyMetadata("..."));
        public static readonly DependencyProperty DetailProperty = DependencyProperty.Register(nameof(Detail), typeof(string), typeof(LiveTile), new PropertyMetadata(""));
        public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
        public string Number { get => (string)GetValue(NumberProperty); set => SetValue(NumberProperty, value); }
        public string Detail { get => (string)GetValue(DetailProperty); set => SetValue(DetailProperty, value); }

        private BlockWave? _wave;
        private Action? _draw;

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            _wave = GetTemplateChild("Wave") as BlockWave;
            _draw?.Invoke();
        }

        public void Show(IReadOnlyList<double?> history, double? warn, Func<double, string> text)
        {
            _draw = () => _wave?.Show(Title, history, warn, text);
            _draw();
            System.Windows.Automation.AutomationProperties.SetName(this, $"{Title}: {Number}. {Detail}");
        }
    }
}
