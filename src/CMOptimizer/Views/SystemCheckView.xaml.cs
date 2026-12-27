using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using CMOptimizer.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views
{
    /// <summary>DISM e SFC em modo de leitura: mostra se o Windows precisa de reparo, sem mudar nada.</summary>
    public partial class SystemCheckView : UserControl
    {
        private readonly Dictionary<string, (Row Row, Button Run, Button See)> _rows = new();
        private static SystemCheckRunner Runner => AppServices.Current.SystemCheck;
        /// <summary>De qual verificação é a saída na tela.</summary>
        private string? _seen;

        public SystemCheckView()
        {
            InitializeComponent();
            var all = SystemChecks.All;
            for (int i = 0; i < all.Length; i++)
            {
                var c = all[i];
                var see = new Button { Content = "Ver saída", Style = (Style)FindResource("Quiet"), Margin = new Thickness(0, 0, 8, 0) };
                see.Click += (_, _) => { _seen = c.Id; Refresh(); OutputBox.BringIntoView(); };
                var run = new Button { Content = "Verificar" };
                run.Click += async (_, _) => await Start(c);
                var row = new Row
                {
                    Icon = c.Icon, Title = c.Title, Description = c.Description, Admin = !Elevation.IsAdmin, Last = i == all.Length - 1,
                    Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { see, run } }
                };
                _rows[c.Id] = (row, run, see);
                Rows.Children.Add(row);
            }
            Loaded += (_, _) => { Runner.Changed -= Later; Runner.Changed += Later; Refresh(); };
            Unloaded += (_, _) => Runner.Changed -= Later;
        }

        private void Later() => Dispatcher.BeginInvoke(new Action(Refresh));

        private async System.Threading.Tasks.Task Start(params SystemCheck[] checks)
        {
            if (Runner.Busy || !await App.Current.Shell!.NeedAdmin("Verificar o Windows com o DISM e o SFC", "ferramentas/sistema")) return;
            _seen = null;
            await Runner.Run(checks);
            if (Runner.Problem == null && App.Current.Shell?.IsActive != true)
                App.Current.Notify("Verificação do Windows terminada", Runner.Verdict().Text);
        }

        internal void Refresh()
        {
            var now = Runner.Running;
            bool busy = now != null;
            var (level, text) = Runner.Verdict();

            VerdictIcon.Kind = busy ? "hourglass" : CheckStrip.IconOf(level);
            VerdictIcon.SetResourceReference(Icon.ForegroundProperty, busy ? "Text3" : CheckStrip.BrushOf(level));
            VerdictText.Text = busy ? $"{now!.Title}: " + (Runner.Progress is { } p ? Fmt.Percent(p) + " concluído" : "trabalhando") + ". Pode usar o PC normalmente." : Runner.Problem ?? text;
            Busy.Visibility = StopButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            Busy.Value = Runner.Progress;
            AllButton.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
            bool broken = level is Level.Attention or Level.Critical;
            RepairButton.Visibility = !busy && broken ? Visibility.Visible : Visibility.Collapsed;
            AllButton.Style = (Style)FindResource(broken ? typeof(Button) : "Primary");
            Ui.SetAdmin(AllButton, !Elevation.IsAdmin);

            foreach (var c in SystemChecks.All)
            {
                var (row, run, see) = _rows[c.Id];
                var last = Runner.Last(c.Id);
                run.IsEnabled = !busy;
                see.Visibility = last?.Output.Length > 0 && !busy ? Visibility.Visible : Visibility.Collapsed;
                row.Note = c == now ? "Verificando agora" : last == null ? c.Command : $"{last.Text} ({Fmt.When(last.Date)})";
                row.Icon = c == now ? "hourglass" : last == null ? c.Icon : CheckStrip.IconOf(last.Value);
                if (c == now || last == null) row.ClearValue(Row.IconBrushProperty);
                else row.SetResourceReference(Row.IconBrushProperty, CheckStrip.BrushOf(last.Value));
            }

            var shown = busy ? null : _seen ?? SystemChecks.All.Where(c => Runner.Last(c.Id)?.Output.Length > 0).OrderByDescending(c => Runner.Last(c.Id)!.Date).FirstOrDefault()?.Id;
            var body = busy ? Runner.Live : shown == null ? "" : "> " + SystemChecks.All.First(c => c.Id == shown).Command + "\r\n\r\n" + Runner.Last(shown)!.Output;
            OutputBox.Visibility = body.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            OutputTitle.Text = "Saída: " + (busy ? now!.Title : shown == null ? "" : SystemChecks.All.First(c => c.Id == shown).Title);
            if (Output.Text != body) { Output.Text = body; if (busy) Output.ScrollToEnd(); else Output.ScrollToHome(); }
        }

        private async void AllClick(object sender, RoutedEventArgs e) => await Start(SystemChecks.All);
        private void StopClick(object sender, RoutedEventArgs e) => Runner.Stop();
        private void RepairClick(object sender, RoutedEventArgs e) => App.Current.Shell!.Go("reparo/sistema");

        private void CopyClick(object sender, RoutedEventArgs e)
        {
            try { Clipboard.SetText(Output.Text); App.Current.Shell?.Toast("Saída copiada."); }
            catch (Exception ex) { Log.Warn("Área de transferência: " + ex.Message); }
        }
    }
}
