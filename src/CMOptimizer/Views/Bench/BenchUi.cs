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
        public static void Copy(string text, string done) => TryCopy(() => Clipboard.SetText(text), done);

        private static bool TryCopy(Action set, string done)
        {
            try
            {
                set();
                App.Current.Shell?.Toast(done);
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn("Área de transferência: " + ex.Message);
                App.Current.Shell?.Toast("Outro programa está usando a área de transferência. Tente de novo.", "warning.fill", "Attention");
                return false;
            }
        }

        /// <summary>O último segredo copiado e ainda não limpo, para a varredura da saída do app.</summary>
        private static string? _secret;

        /// <summary>
        /// Copia um segredo (chave do BitLocker): fora do histórico do Windows (Win+V) e da área de
        /// transferência na nuvem, e some sozinho em 1 minuto se ninguém colou outra coisa por cima.
        /// </summary>
        public static void CopySecret(string text, string done)
        {
            var ok = TryCopy(() =>
            {
                var data = new DataObject();
                data.SetData(DataFormats.UnicodeText, text);
                // Pedidos padronizados do Windows: valor DWORD 0 = não pode (histórico e nuvem);
                // o terceiro, só por existir, tira o conteúdo dos monitores de área de transferência.
                data.SetData("CanIncludeInClipboardHistory", new System.IO.MemoryStream(new byte[4]));
                data.SetData("CanUploadToCloudClipboard", new System.IO.MemoryStream(new byte[4]));
                data.SetData("ExcludeClipboardContentFromMonitorProcessing", new System.IO.MemoryStream(new byte[4]));
                Clipboard.SetDataObject(data, true);
            }, done);
            if (!ok) return;
            _secret = text;
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                ClearSecret();
            };
            timer.Start();
        }

        /// <summary>Tira o segredo da área de transferência, se ele ainda estiver lá. Também na saída do app, quando o timer não chegou a correr.</summary>
        public static void ClearSecret()
        {
            if (_secret == null) return;
            try
            {
                if (Clipboard.ContainsText() && Clipboard.GetText() == _secret) Clipboard.Clear();
                _secret = null;
            }
            catch (Exception ex) { Log.Warn("Área de transferência: " + ex.Message); }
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
