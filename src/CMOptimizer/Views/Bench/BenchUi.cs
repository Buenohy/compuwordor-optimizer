using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using CMOptimizer.Core;

namespace CMOptimizer.Views.Bench
{
    /// <summary>Peças de tela que as abas da bancada repetem: campo com rótulo, linha de situação e trava de botão.</summary>
    internal static class BenchUi
    {
        /// <summary>Um TextBlock com o estilo da casa; quem precisa ajusta peso, margem ou cor no retorno.</summary>
        public static TextBlock Text(string style, string text)
        {
            var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
            t.SetResourceReference(FrameworkElement.StyleProperty, style);
            return t;
        }

        /// <summary>Copia com aviso: outro programa pode estar segurando a área de transferência.</summary>
        public static void Copy(string text, string done)
        {
            try
            {
                Clipboard.SetText(text);
                App.Current.Shell?.Toast(done);
            }
            catch (Exception ex)
            {
                Log.Warn("Área de transferência: " + ex.Message);
                App.Current.Shell?.Toast("Outro programa está usando a área de transferência. Tente de novo.", "warning.fill", "Attention");
            }
        }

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

        /// <summary>
        /// Roda o trabalho com os botões travados; o primeiro deles serve de trava contra clique duplo.
        /// Ao soltar, cada botão volta ao estado em que estava: um que a aba mantinha desabilitado
        /// (ex.: Copiar antes de haver ficha) não pode ser armado por engano.
        /// </summary>
        public static async Task Guard(Func<Task> work, params Control[] busy)
        {
            if (busy.Length == 0 || !busy[0].IsEnabled) return;
            var antes = Array.ConvertAll(busy, b => b.IsEnabled);
            foreach (var b in busy) b.IsEnabled = false;
            using var cursor = Controls.BusyCursor.Show();
            try { await work(); }
            finally
            {
                // O |= preserva quem o trabalho habilitou de propósito (ex.: Copiar após montar a ficha).
                for (int i = 0; i < busy.Length; i++) busy[i].IsEnabled |= antes[i];
            }
        }
    }
}
