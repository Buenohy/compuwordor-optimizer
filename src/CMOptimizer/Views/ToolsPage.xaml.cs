using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using CMOptimizer.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views
{
    public partial class ToolsPage : PageBase
    {
        public ToolsPage()
        {
            InitializeComponent();
            ShortHeader(Head);
            TabBar.Changed += i =>
            {
                ShortcutsTab.Visibility = BarBox.Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed;
                SystemTab.Visibility = i == 1 ? Visibility.Visible : Visibility.Collapsed;
            };
            foreach (var g in ToolCatalog.Build(S.Windows))
            {
                Groups.Children.Add(new TextBlock { Text = g.Title, Style = (Style)FindResource("H2"), Margin = new Thickness(0, 6, 0, 10) });
                var wrap = new Tiles { Margin = new Thickness(0, 0, 0, 14) };
                wrap.SetResourceReference(Tiles.MinProperty, "TileMin");
                foreach (var t in g.Items)
                {
                    var b = new Button { Content = t.Name, Style = (Style)FindResource("Tile"), ToolTip = t.Hint.Length > 0 ? t.Hint : null };
                    Ui.SetIcon(b, t.Icon);
                    b.Click += (_, _) => Open(t);
                    wrap.Children.Add(b);
                }
                Groups.Children.Add(wrap);
            }
        }

        public override void OnShow(string? argument)
        {
            BarSwitch.IsChecked = Settings.DesktopBar;
            ShowLinks();
            TabBar.Select(argument switch { "sistema" => 1, _ => Math.Max(0, TabBar.Selected) });
        }

        private static void Open(ToolItem t)
        {
            switch (t.BuiltIn)
            {
                case "ocr": _ = CopyScreenText(); return;
                case "capturas": Runner.TryOpen("explorer.exe", "\"" + ToolCatalog.ScreenshotsFolder() + "\""); return;
            }
            if (!t.Open()) Warn($"{t.Name} não está neste PC.");
        }

        /// <summary>Esconde a janela e abre a captura do Windows.</summary>
        internal static async void Capture()
        {
            var w = App.Current.Shell;
            if (w != null) w.WindowState = WindowState.Minimized;
            await Task.Delay(350);
            if (!OpenCapture()) Warn("A Ferramenta de Captura não está neste PC.");
        }

        internal static bool OpenCapture() => (S.Windows.Is10 && Runner.TryOpen("ms-screenclip:")) || Runner.TryOpen("SnippingTool.exe");

        internal static async Task CopyScreenText()
        {
            var w = App.Current.Shell;
            var old = w?.WindowState ?? WindowState.Normal;
            if (w != null) w.WindowState = WindowState.Minimized;
            await Task.Delay(350);
            try
            {
                var picture = RegionPicker.Pick();
                if (picture == null) return;
                var text = await ScreenText.Read(picture);
                if (text.Length == 0) { App.Current.Notify("Nenhum texto encontrado", "Selecione uma área com letras maiores ou mais nítidas."); return; }
                Clipboard.SetText(text);
                App.Current.Notify("Texto copiado", text.Length > 120 ? text.Substring(0, 120) + "..." : text);
            }
            catch (Exception ex) { Log.Error("Texto da tela", ex); App.Current.Notify("Não deu para ler o texto", ex.GetBaseException().Message); }
            finally { if (w != null) w.WindowState = old == WindowState.Minimized ? WindowState.Normal : old; }
        }

        private void BarClick(object sender, RoutedEventArgs e)
        {
            Settings.DesktopBar = BarSwitch.IsChecked == true;
            Settings.Save();
            App.Current.Background.SyncBar();
        }

        // ---------- links ----------

        private void ShowLinks()
        {
            Links.Children.Clear();
            foreach (var l in Settings.Links.ToList())
            {
                var b = new Button { Content = l.Name, Style = (Style)FindResource("Tile"), ToolTip = l.Target };
                Ui.SetIcon(b, l.Target.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? "globe" : System.IO.Directory.Exists(l.Target) ? "folder" : "link");
                b.Click += (_, _) => { if (!Runner.TryOpen(l.Target)) Warn("Não deu para abrir " + l.Target); };
                var menu = new ContextMenu();
                var edit = new MenuItem { Header = "Editar" }; Ui.SetIcon(edit, "pencil-simple"); edit.Click += async (_, _) => await Edit(l);
                var del = new MenuItem { Header = "Remover" }; Ui.SetIcon(del, "trash"); del.Click += (_, _) => { Settings.Links.Remove(l); Settings.Save(); ShowLinks(); };
                menu.Items.Add(edit); menu.Items.Add(del);
                b.ContextMenu = menu;
                Links.Children.Add(b);
            }
            LinksEmpty.Visibility = Settings.Links.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (Settings.Links.Count > 0) { LinksEmpty.Text = "Clique com o botão direito num link para editar ou remover."; LinksEmpty.Visibility = Visibility.Visible; }
        }

        private async void AddClick(object sender, RoutedEventArgs e) => await Edit(null);

        private async Task Edit(QuickLink? link)
        {
            var name = new TextBox { Text = link?.Name ?? "" }; Ui.SetPlaceholder(name, "Nome");
            var target = new TextBox { Text = link?.Target ?? "", Margin = new Thickness(0, 10, 0, 0) }; Ui.SetPlaceholder(target, "Site, pasta ou programa");
            var body = new StackPanel { Children = { name, target } };
            if (!await Shell.Ask(link == null ? "Adicionar link" : "Editar link", "", link == null ? "Adicionar" : "Salvar", false, body)) return;
            var t = ToolCatalog.NormalizeLink(target.Text);
            if (t == null) { Warn("Esse endereço não existe. Use um site, uma pasta ou o caminho de um programa."); return; }
            var n = name.Text.Trim();
            if (n.Length == 0) n = Uri.TryCreate(t, UriKind.Absolute, out var u) && u.Host.Length > 0 ? u.Host.Replace("www.", "") : System.IO.Path.GetFileNameWithoutExtension(t.TrimEnd('\\'));
            if (link == null) Settings.Links.Add(new QuickLink { Name = n, Target = t });
            else { link.Name = n; link.Target = t; }
            Settings.Save();
            ShowLinks();
        }
    }
}
