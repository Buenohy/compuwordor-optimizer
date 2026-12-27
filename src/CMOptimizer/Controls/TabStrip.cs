using System;
using System.Windows;
using System.Windows.Controls;

namespace CMOptimizer.Controls
{
    /// <summary>Fileira de abas. Os nomes vêm num texto separado por barras verticais.</summary>
    public sealed class TabStrip : WrapPanel
    {
        private static int _next;
        private readonly string _group = "abas" + _next++;
        private string _items = "";

        public event Action<int>? Changed;
        public int Selected { get; private set; } = -1;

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
                    var b = new RadioButton { Content = name, GroupName = _group };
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

        public string NameOf(int index) => (string)((RadioButton)Children[index]).Content;

        /// <summary>Tira uma aba que não existe neste Windows, sem mudar o número das outras.</summary>
        public void Hide(int index) => Children[index].Visibility = Visibility.Collapsed;

        /// <summary>Atualiza o texto de uma aba, para mostrar quantidades.</summary>
        public void Rename(int index, string text) => ((RadioButton)Children[index]).Content = text;
    }
}
