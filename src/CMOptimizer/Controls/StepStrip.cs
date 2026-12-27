using System;
using System.Windows;
using System.Windows.Controls;

namespace CMOptimizer.Controls
{
    /// <summary>
    /// Fileira de abas com um ícone de estado em cada uma: a Bancada mostra nela, de uma olhada,
    /// o que já foi feito (verde), o que roda agora (laranja), o que falhou (vermelho) e o que
    /// falta (cinza). O ícone existe além da cor para quem não distingue as cores.
    /// </summary>
    public sealed class StepStrip : WrapPanel
    {
        private static int _next;
        private readonly string _group = "etapas" + _next++;
        private string _items = "";

        public event Action<int>? Changed;
        public int Selected { get; private set; } = -1;

        /// <summary>Os nomes das etapas, separados por barras verticais, na ordem do trabalho.</summary>
        public string Items
        {
            get => _items;
            set
            {
                _items = value;
                Children.Clear();
                foreach (var name in value.Split('|'))
                {
                    int index = Children.Count;
                    var mark = new Icon { Size = 14, Margin = new Thickness(0, 1, 7, 0) };
                    mark.SetResourceReference(Icon.ForegroundProperty, "Text3");
                    var row = new StackPanel { Orientation = Orientation.Horizontal };
                    row.Children.Add(mark);
                    row.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
                    var b = new RadioButton { Content = row, GroupName = _group };
                    b.SetResourceReference(StyleProperty, "Tab");
                    b.Checked += (_, _) => { Selected = index; Changed?.Invoke(index); };
                    Children.Add(b);
                }
            }
        }

        public void Select(int index)
        {
            if (index < 0 || index >= Children.Count) return;
            var b = (RadioButton)Children[index];
            if (b.IsChecked == true) Changed?.Invoke(index);
            else b.IsChecked = true;
        }

        public string NameOf(int index) => ((TextBlock)Row(index).Children[1]).Text;

        /// <summary>Troca o ícone e a cor de uma etapa; a dica conta o estado (o motivo do erro, por exemplo).</summary>
        public void SetState(int index, string icon, string brush, string? tip = null)
        {
            var mark = (Icon)Row(index).Children[0];
            mark.Kind = icon;
            mark.SetResourceReference(Icon.ForegroundProperty, brush);
            ((RadioButton)Children[index]).ToolTip = tip;
        }

        private StackPanel Row(int index) => (StackPanel)((RadioButton)Children[index]).Content;
    }
}
