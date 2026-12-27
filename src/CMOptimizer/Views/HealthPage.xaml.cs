using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using CMOptimizer.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views
{
    public partial class HealthPage : PageBase
    {
        public HealthPage() => InitializeComponent();

        public override void OnShow(string? argument)
        {
            var last = HealthReport.Last();
            Show(last);
            if (last == null) _ = Run();
        }

        private void Show(HealthReport? r)
        {
            Problems.Children.Clear();
            Good.Children.Clear();
            Unknown.Children.Clear();
            if (r == null || r.Items.Count == 0)
            {
                Summary.Text = "Este PC ainda não foi examinado";
                Strip.Show(Enumerable.Repeat<Level?>(null, S.Health.CheckCount).ToList(), new string[0]);
                ProblemBox.Visibility = GoodBox.Visibility = UnknownBox.Visibility = Visibility.Collapsed;
                return;
            }
            Strip.Show(r.Items.Select(i => (Level?)i.Value).ToList(), r.Items.Select(i => i.Title).ToList());
            var bad = r.Problems;
            var unknown = r.Items.Where(i => i.Value == Level.Unknown).ToList();
            var good = r.Items.Except(bad).Except(unknown).ToList();
            Summary.Text = r.Headline + $" (examinado {Fmt.When(r.Date)})";
            Fill(Problems, bad);
            Fill(Good, good);
            Fill(Unknown, unknown);
            UnknownBox.Visibility = unknown.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            ProblemBox.Visibility = bad.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            GoodBox.Visibility = good.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Fill(Panel panel, List<HealthItem> items)
        {
            for (int i = 0; i < items.Count; i++)
            {
                var row = ProblemRow(items[i], this, compact: false);
                ((Row)row).Last = i == items.Count - 1;
                panel.Children.Add(row);
            }
        }

        /// <summary>Uma verificação com o botão que leva à solução.</summary>
        internal static FrameworkElement ProblemRow(HealthItem item, FrameworkElement owner, bool compact)
        {
            Button? button = null;
            if (item.Action != null && (item.Page != null || item.Uri != null))
            {
                button = new Button { Content = item.Action, Style = (Style)owner.FindResource(item.Value is Level.Attention or Level.Critical && !compact ? typeof(Button) : "Quiet") };
                button.Click += (_, _) => Open(item);
            }
            if (!compact)
            {
                var row = new Row { Title = item.Title, Description = item.Detail, Icon = CheckStrip.IconOf(item.Value), Content = button };
                row.SetResourceReference(Row.IconBrushProperty, CheckStrip.BrushOf(item.Value));
                return row;
            }
            var grid = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            var icon = new Icon { Kind = CheckStrip.IconOf(item.Value), Size = 18, Margin = new Thickness(0, 1, 12, 0), VerticalAlignment = VerticalAlignment.Top };
            icon.SetResourceReference(Icon.ForegroundProperty, CheckStrip.BrushOf(item.Value));
            DockPanel.SetDock(icon, Dock.Left);
            grid.Children.Add(icon);
            if (button != null) { DockPanel.SetDock(button, Dock.Right); button.Height = 28; button.Margin = new Thickness(10, 0, -10, 0); button.VerticalAlignment = VerticalAlignment.Top; grid.Children.Add(button); }
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = item.Title, Style = (Style)owner.FindResource("Body") });
            text.Children.Add(new TextBlock { Text = item.Detail, Style = (Style)owner.FindResource("Muted") });
            grid.Children.Add(text);
            return grid;
        }

        private static void Open(HealthItem item)
        {
            if (item.Page != null) { Shell.Go(item.Page); return; }
            var p = item.Uri!.Split(new[] { '|' }, 2);
            if (!Runner.TryOpen(p[0], p.Length > 1 ? p[1] : null)) Warn("O Windows não abriu essa tela.");
        }

        private async void RunClick(object sender, RoutedEventArgs e) => await Run();

        private Task Run() => Do(RunButton, async () =>
        {
            RunButton.Content = "Examinando...";
            Summary.Text = "Examinando";
            ProblemBox.Visibility = GoodBox.Visibility = UnknownBox.Visibility = Visibility.Collapsed;
            var levels = new Level?[S.Health.CheckCount];
            var names = new string[levels.Length];
            Strip.Show(levels, new string[0]);
            int done = 0;
            try
            {
                var r = await S.Health.Run((i, item) => Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (i >= levels.Length) return;
                    levels[i] = item.Value;
                    names[i] = item.Title;
                    Summary.Text = $"Examinando: {++done} de {levels.Length}";
                    Strip.Show(levels, names);
                })), CancellationToken.None);
                await Dispatcher.InvokeAsync(() => Show(r), System.Windows.Threading.DispatcherPriority.Background);
            }
            finally { RunButton.Content = "Examinar agora"; }
        });
    }
}
