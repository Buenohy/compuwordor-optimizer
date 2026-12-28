using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace CMOptimizer.Views.Bench
{
    /// <summary>Peças de tela que as abas da bancada repetem: campo com rótulo, linha de situação e trava de botão.</summary>
    internal static class BenchUi
    {
        /// <summary>Um campo com o rótulo em cima, para alinhar lado a lado nas fileiras.</summary>
        public static StackPanel Field(string label, FrameworkElement input)
        {
            var title = new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 4) };
            title.SetResourceReference(FrameworkElement.StyleProperty, "Muted");
            var box = new StackPanel { Margin = new Thickness(0, 0, 12, 10) };
            box.Children.Add(title);
            box.Children.Add(input);
            return box;
        }

        /// <summary>O texto que conta ao técnico o que a aba está fazendo.</summary>
        public static TextBlock Status()
        {
            var t = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
            t.SetResourceReference(FrameworkElement.StyleProperty, "Body");
            return t;
        }

        /// <summary>Roda o trabalho com os botões travados; o primeiro deles serve de trava contra clique duplo.</summary>
        public static async Task Guard(Func<Task> work, params Control[] busy)
        {
            if (busy.Length == 0 || !busy[0].IsEnabled) return;
            foreach (var b in busy) b.IsEnabled = false;
            try { await work(); }
            finally { foreach (var b in busy) b.IsEnabled = true; }
        }
    }
}
