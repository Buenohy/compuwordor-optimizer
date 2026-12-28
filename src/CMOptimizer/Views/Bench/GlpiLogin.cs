using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using CMOptimizer.Services;

namespace CMOptimizer.Views.Bench
{
    /// <summary>
    /// Pede a credencial da conta "bancada" do GLPI e abre a sessão. A senha vive nos campos e na
    /// chamada, nunca em disco, registro ou log; cancelar devolve nulo e limpa os campos.
    /// </summary>
    internal static class GlpiLogin
    {
        public static async Task<GlpiSession?> Ask(CancellationToken ct = default)
        {
            var shell = App.Current.Shell;
            if (shell == null) return null;

            var user = new TextBox();
            var pass = new PasswordBox();
            var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
            error.SetResourceReference(TextBlock.ForegroundProperty, "Critical");
            var panel = new StackPanel { MinWidth = 300 };
            panel.Children.Add(Label("Usuário", first: true));
            panel.Children.Add(user);
            panel.Children.Add(Label("Senha"));
            panel.Children.Add(pass);
            panel.Children.Add(error);

            try
            {
                while (true)
                {
                    if (!await shell.Ask("Entrar no GLPI",
                        "Use a conta da bancada. A senha fica só na memória e a sessão fecha sozinha no fim do atendimento.",
                        "Entrar", body: panel)) return null;
                    if (user.Text.Trim().Length == 0 || pass.Password.Length == 0)
                    {
                        Show(error, "Preencha o usuário e a senha.");
                        continue;
                    }
                    try
                    {
                        return await GlpiSession.Open(Compuword.GlpiApiUrl, user.Text.Trim(), pass.Password, null, ct);
                    }
                    catch (GlpiException ex)
                    {
                        Show(error, ex.Message);
                        if (ex.Problem == GlpiProblem.BadLogin) pass.Clear();
                    }
                }
            }
            finally
            {
                // Sucesso ou cancelamento, a credencial não fica pendurada no painel.
                pass.Clear();
                user.Clear();
            }
        }

        private static TextBlock Label(string text, bool first = false)
        {
            var label = new TextBlock { Text = text, Margin = new Thickness(0, first ? 0 : 10, 0, 4) };
            label.SetResourceReference(FrameworkElement.StyleProperty, "Muted");
            return label;
        }

        private static void Show(TextBlock error, string text)
        {
            error.Text = text;
            error.Visibility = Visibility.Visible;
        }
    }
}
