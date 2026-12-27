using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using CMOptimizer.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views
{
    public partial class UpdatePage : PageBase
    {
        private readonly List<(CheckBox Box, UpdateItem Item, Row Row)> _items = new();
        private bool _busy;
        private Task _load = Task.CompletedTask;

        public UpdatePage() => InitializeComponent();

        public override void OnShow(string? argument) { if (!_busy) _load = Load(); }
        internal override Task Ready() => _load;

        private async Task Load()
        {
            var s = await WindowsUpdateService.Status();
            RebootBox.Visibility = s.RebootRequired ? Visibility.Visible : Visibility.Collapsed;
            if (_items.Count == 0)
            {
                StatusText.Text = s.Known ? "Clique em Procurar para ver se há novidades" : "O Windows Update não respondeu";
                StatusDetail.Text = s.Known
                    ? $"Última busca: {(s.LastSearch is { } a ? Fmt.When(a) : "nunca")}. Última instalação: {(s.LastInstall is { } b ? Fmt.When(b) : "nunca")}."
                    : "Se continuar assim, use Reparo, Windows Update travado.";
            }
            var history = await WindowsUpdateService.History(12);
            History.Children.Clear();
            for (int i = 0; i < history.Count; i++)
            {
                var h = history[i];
                var row = new Row { Title = h.Title, Description = Fmt.When(h.Date), Icon = h.Ok ? "check-circle.fill" : "x-circle.fill", Last = i == history.Count - 1, Content = new TextBlock { Text = h.Result, Style = (Style)FindResource("Muted") } };
                row.SetResourceReference(Row.IconBrushProperty, h.Ok ? "Ok" : "Critical");
                History.Children.Add(row);
            }
            HistoryBox.Visibility = history.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void SearchClick(object sender, RoutedEventArgs e) => await Do(SearchButton, async () =>
        {
            Work(true, "Procurando atualizações", "Costuma levar de alguns segundos a alguns minutos.");
            try
            {
                var found = await WindowsUpdateService.Search();
                Show(found);
                StatusText.Text = found.Count == 0 ? "O Windows está em dia" : $"{Fmt.Count(found.Count, "atualização disponível", "atualizações disponíveis")}";
                StatusDetail.Text = "Procurado " + Fmt.When(DateTime.Now) + ".";
            }
            catch { StatusText.Text = "Não deu para procurar"; StatusDetail.Text = ""; throw; }
            finally { Work(false); }
        });

        private void Work(bool on, string? text = null, string? detail = null)
        {
            _busy = on;
            Busy.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (text != null) StatusText.Text = text;
            if (detail != null) StatusDetail.Text = detail;
        }

        private void Show(List<UpdateItem> found)
        {
            _items.Clear();
            Items.Children.Clear();
            for (int i = 0; i < found.Count; i++)
            {
                var u = found[i];
                var facts = new List<string> { u.Kind };
                if (u.Kb.Length > 0 && !u.Title.Contains(u.Kb)) facts.Add(u.Kb);
                if (u.Size > 0) facts.Add("até " + Fmt.Bytes(u.Size));
                // Drivers começam desmarcados: o que já funciona não precisa trocar.
                var box = new CheckBox { IsChecked = !u.IsDriver };
                System.Windows.Automation.AutomationProperties.SetName(box, u.Title);
                box.Click += (_, _) => Count();
                var side = new StackPanel { Orientation = Orientation.Horizontal };
                if (!string.IsNullOrEmpty(u.Info) && u.Info!.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                {
                    var info = new Button { Content = "Detalhes", Style = (Style)FindResource("Quiet"), Margin = new Thickness(0, 0, 14, 0) };
                    info.Click += (_, _) => Runner.TryOpen(u.Info);
                    side.Children.Add(info);
                }
                side.Children.Add(box);
                var row = new Row { Title = u.Title, Description = string.Join(", ", facts), Icon = u.IsDriver ? "plug" : u.Kind == "Segurança" ? "shield-check" : "package", Content = side, Last = i == found.Count - 1 };
                _items.Add((box, u, row));
                Items.Children.Add(row);
            }
            ListBox.Visibility = found.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            Ui.SetAdmin(InstallButton, !Elevation.IsAdmin);
            Count();
        }

        private void Count()
        {
            var on = _items.Where(i => i.Box.IsChecked == true).ToList();
            ListTitle.Text = on.Count == 0 ? "Nenhuma marcada" : Fmt.Count(on.Count, "marcada", "marcadas");
            InstallButton.IsEnabled = on.Count > 0 && !_busy;
        }

        private async void InstallClick(object sender, RoutedEventArgs e)
        {
            if (!await NeedAdmin("Instalar atualizações", "atualizacoes")) return;
            var chosen = _items.Where(i => i.Box.IsChecked == true).ToList();
            if (!await Shell.Ask($"Instalar {Fmt.Count(chosen.Count, "atualização", "atualizações")}?", "Deixe o PC ligado e na tomada até terminar. Ao instalar, você aceita os termos da Microsoft para essas atualizações.", "Instalar")) return;
            await Do(InstallButton, async () =>
            {
                SearchButton.IsEnabled = false;
                int ok = 0; bool reboot = false;
                try
                {
                    for (int i = 0; i < chosen.Count; i++)
                    {
                        var (box, item, row) = chosen[i];
                        Work(true, $"Atualização {i + 1} de {chosen.Count}", item.Title);
                        Busy.Value = (double)i / chosen.Count;
                        var r = await WindowsUpdateService.Install(item, step => Dispatcher.BeginInvoke(new Action(() => row.Note = step)));
                        row.Note = r.Message;
                        row.Icon = r.Ok ? "check-circle.fill" : "x-circle.fill";
                        row.SetResourceReference(Row.IconBrushProperty, r.Ok ? "Ok" : "Critical");
                        if (r.Ok) { ok++; box.IsChecked = false; box.IsEnabled = false; }
                        reboot |= r.Reboot;
                    }
                }
                finally { Work(false); Busy.Value = null; SearchButton.IsEnabled = true; }
                StatusText.Text = ok == chosen.Count ? "Tudo instalado" : $"{ok} de {chosen.Count} instaladas";
                StatusDetail.Text = reboot ? "Reinicie o PC para concluir." : "";
                RebootBox.Visibility = reboot ? Visibility.Visible : RebootBox.Visibility;
                await Load();
            });
            Count();
        }

        private void SettingsClick(object sender, RoutedEventArgs e) => Runner.TryOpen("ms-settings:windowsupdate");

        private async void RebootClick(object sender, RoutedEventArgs e)
        {
            if (await Shell.Ask("Reiniciar o PC agora?", "Salve o que estiver aberto antes de continuar.", "Reiniciar")) Runner.TryOpen("shutdown.exe", "/r /t 3");
        }
    }
}
