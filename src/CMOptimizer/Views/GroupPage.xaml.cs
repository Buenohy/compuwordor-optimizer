using System.Windows;
using System.Windows.Controls;
using CMOptimizer.Controls;

namespace CMOptimizer.Views
{
    /// <summary>Janela compacta: a lista das páginas de um grupo do menu.</summary>
    public partial class GroupPage : PageBase
    {
        private string? _shown;

        public GroupPage() => InitializeComponent();

        public override void OnShow(string? argument)
        {
            var g = PageGroups.Find(argument ?? "");
            if (g == null) return;
            Head.Title = g.Title;
            Head.Description = g.Text;
            Entries.Children.Clear();
            foreach (var e in g.Entries)
            {
                var b = new Button { Content = e.Title, Tag = e.Text, Style = (Style)FindResource("GroupEntry") };
                Ui.SetIcon(b, e.Icon);
                System.Windows.Automation.AutomationProperties.SetHelpText(b, e.Text);
                b.Click += (_, _) => Shell.Go(e.Address);
                Entries.Children.Add(b);
            }
            if (_shown != argument) Scroll.ScrollToTop();
            _shown = argument;
        }
    }
}
