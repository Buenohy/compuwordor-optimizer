using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using CMOptimizer.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views
{
    public sealed class AppRow : Observable
    {
        internal readonly InstalledApp App;
        private ImageSource? _image;
        private bool _idle = true;
        internal AppRow(InstalledApp a) { App = a; }

        public string Name => App.Name;
        public string Detail => string.Join(", ", new[] { App.Company, App.Version, App.IsStore ? "Microsoft Store" : "" }.Where(x => x.Length > 0));
        public string Date => App.Installed is { } d ? d.ToString("dd/MM/yyyy", Fmt.Culture) : "";
        public string Size => App.Size > 0 ? Fmt.Bytes(App.Size) : "";
        /// <summary>O que cabe na janela compacta: tamanho e data ou, sem eles, o fabricante.</summary>
        public string Short => string.Join(", ", new[] { Size, Date }.Where(x => x.Length > 0)) is { Length: > 0 } t ? t : Detail;
        public string Glyph => App.IsStore ? "storefront" : "app-window";
        public bool NoIcon => _image == null;
        public bool Idle { get => _idle; set { if (Set(ref _idle, value)) Raise(nameof(ButtonText)); } }
        public string ButtonText => _idle ? "Desinstalar" : "Removendo...";
        public ImageSource? Image { get => _image; set { if (Set(ref _image, value)) Raise(nameof(NoIcon)); } }
    }

    public partial class AppsPage : PageBase
    {
        private List<AppRow> _desktop = new(), _store = new();
        private bool _storeLoaded;
        private Task _load = Task.CompletedTask;

        public AppsPage()
        {
            InitializeComponent();
            TabBar.Changed += i =>
            {
                UninstallTab.Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed;
                BundledTab.Visibility = i == 1 ? Visibility.Visible : Visibility.Collapsed;
                DefaultsTab.Visibility = i == 2 ? Visibility.Visible : Visibility.Collapsed;
                if (i == 1) _load = LoadBundled();
                if (i == 2) _load = LoadDefaults();
            };
            TabBar.Select(0);
            if (!S.Windows.Is10)
            {
                TabBar.Hide(1); // os apps que vêm com o Windows começaram no 10
                Source.Visibility = Visibility.Collapsed; // sem apps da Store para separar
                Order.Margin = new Thickness(0);
                Head.Description = "Desinstale programas, procure o que sobrou deles e escolha quem abre cada tipo de arquivo.";
            }
            TitleFromTabs(Head, TabBar, "Desinstalar", "Vieram com o Windows", "Aplicativos padrão");
        }

        public override void OnShow(string? argument)
        {
            if (argument == "padrao") TabBar.Select(2);
            else if (argument == "windows" && S.Windows.Is10) TabBar.Select(1);
            else if (argument == "desinstalar") TabBar.Select(0);
            else if (TabBar.Selected == 1) _load = LoadBundled();
            if (TabBar.Selected == 0) _load = Load();
        }

        internal override Task Ready() => _load;

        private async Task Load()
        {
            _desktop = (await Task.Run(() => S.Apps.Desktop())).Select(a => new AppRow(a)).ToList();
            Show();
            foreach (var r in _desktop) LoadIcon(r);
            if (_storeLoaded) return;
            _storeLoaded = true;
            _store = (await S.Apps.Store()).Select(a => new AppRow(a)).ToList();
            Show();
        }

        private static async void LoadIcon(AppRow r) => r.Image = await Task.Run(() => AppIcons.Get(r.App.Icon));

        private void FilterChanged(object sender, RoutedEventArgs e) { if (IsLoaded) Show(); }

        private void Show()
        {
            var text = Search.Text.Trim();
            var rows = (Source.SelectedIndex switch { 1 => _desktop, 2 => _store, _ => _desktop.Concat(_store) })
                .Where(r => text.Length == 0 || r.Name.Has(text) || r.App.Company.Has(text));
            var list = (Order.SelectedIndex switch
            {
                1 => rows.OrderByDescending(r => r.App.Size).ThenBy(r => r.Name),
                2 => rows.OrderByDescending(r => r.App.Installed ?? DateTime.MinValue).ThenBy(r => r.Name),
                _ => rows.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
            }).ToList();
            List.ItemsSource = list;
            CountText.Text = Fmt.Count(list.Count, "aplicativo", "aplicativos");
            Empty.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void RemoveClick(object sender, RoutedEventArgs e)
        {
            var row = (AppRow)((Button)sender).DataContext;
            var app = row.App;
            if (!await Shell.Ask($"Desinstalar {app.Name}?", app.IsStore ? "O app sai do seu usuário. Dá para instalar de novo pela Microsoft Store." : "O desinstalador do próprio programa vai abrir. Siga os passos dele até o fim.", "Desinstalar", true)) return;
            row.Idle = false;
            await Do(null, async () =>
            {
                try
                {
                    var before = app.IsStore ? new List<Leftover>() : null;
                    bool gone = await S.Apps.Remove(app, CancellationToken.None);
                    if (!gone) { Toast($"{app.Name} continua instalado.", "info.fill", "Info"); return; }
                    if (app.IsStore) _store.Remove(row); else _desktop.Remove(row);
                    Show();
                    if (before == null) await OfferLeftovers(app);
                    else Toast($"{app.Name} foi removido.");
                }
                finally { row.Idle = true; }
            });
        }

        /// <summary>Desinstalação profunda: mostra as pastas que ficaram e manda as escolhidas para a Lixeira.</summary>
        private async Task OfferLeftovers(InstalledApp app)
        {
            var found = await S.Apps.FindLeftovers(app, CancellationToken.None);
            if (found.Count == 0) { Toast($"{app.Name} foi removido e não deixou pastas para trás."); return; }
            var body = new StackPanel();
            foreach (var l in found)
            {
                var c = new CheckBox { IsChecked = true, Margin = new Thickness(0, 5, 0, 5), Content = new TextBlock { Text = $"{l.Path} ({Fmt.Bytes(l.Size)})", TextWrapping = TextWrapping.Wrap, MaxWidth = 380 } };
                c.Click += (_, _) => l.Selected = c.IsChecked == true;
                body.Children.Add(c);
            }
            if (!await Shell.Ask($"Sobraram pastas de {app.Name}", "Podem ter configurações e arquivos seus, como saves de jogos. Confira antes de mandar para a Lixeira.", "Mandar para a Lixeira", true, body, "Deixar como está")) return;
            var chosen = found.Where(l => l.Selected).ToList();
            if (chosen.Count == 0) return;
            var hwnd = new WindowInteropHelper(Shell).Handle;
            var left = await Sta.Run(() => RecycleBin.Send(chosen.Select(l => l.Path), hwnd));
            if (left.Count == 0) Toast($"{Fmt.Bytes(chosen.Sum(l => l.Size))} de sobras foram para a Lixeira.");
            else Warn($"{Fmt.Count(left.Count, "pasta não saiu", "pastas não saíram")}. Abra o app como administrador e tente de novo.");
        }

        // ---------- vieram com o Windows ----------

        private List<BundledApp> _bundled = new();
        private readonly Dictionary<string, bool> _picked = new();
        private bool _removing;

        private async Task LoadBundled()
        {
            if (_removing) return;
            BundledReading.Visibility = Visibility.Visible;
            try { _bundled = Debloat.Find(await S.Apps.Store()); }
            catch (Exception ex) { Log.Error("Apps do Windows", ex); Warn("Não deu para ler os apps: " + ex.GetBaseException().Message); }
            finally { BundledReading.Visibility = Visibility.Collapsed; }
            Bundled.Children.Clear();
            for (int i = 0; i < _bundled.Count; i++) Bundled.Children.Add(BundledRow(_bundled[i], i == _bundled.Count - 1));
            BundledBox.Visibility = _bundled.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            BundledEmpty.Visibility = _bundled.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ShowBundledBar();
            ShowRemoved();
        }

        private bool IsPicked(BundledApp a) => _picked.TryGetValue(a.App.Id, out var on) ? on : a.Suggested;

        private Row BundledRow(BundledApp a, bool last)
        {
            var row = new Row { Icon = "package", Title = a.Title, Description = a.Text, Note = a.Suggested ? null : "Pode fazer falta: só marque se você não usa.", Last = last };
            var box = new CheckBox { IsChecked = IsPicked(a) };
            System.Windows.Automation.AutomationProperties.SetName(box, "Remover " + a.Title);
            box.Click += (_, _) => { _picked[a.App.Id] = box.IsChecked == true; ShowBundledBar(); };
            row.Content = box;
            return row;
        }

        private void ShowBundledBar()
        {
            if (_removing) return;
            int n = _bundled.Count(IsPicked);
            BundledBar.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
            BundledText.Text = (n == 1 ? "1 app marcado" : n + " apps marcados") + " de " + _bundled.Count + ".";
            BundledButton.Content = n == 1 ? "Remover 1 app" : $"Remover {n} apps";
        }

        private void ShowRemoved()
        {
            // Quem já voltou não precisa mais do atalho.
            var here = new HashSet<string>(_bundled.Select(b => Debloat.Family(b.App.PackageFullName)), StringComparer.OrdinalIgnoreCase);
            var list = Settings.RemovedApps.Where(r => !here.Contains(r.Target)).ToList();
            RemovedBox.Visibility = list.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            Removed.Children.Clear();
            for (int i = 0; i < list.Count; i++)
            {
                var r = list[i];
                var b = new Button { Content = "Instalar de novo" };
                Ui.SetIcon(b, "arrow-square-out");
                b.Click += (_, _) => { if (!Debloat.OpenStore(r.Target)) Warn("A Microsoft Store não abriu."); };
                Removed.Children.Add(new Row { Icon = "storefront", Title = r.Name, Description = "Abre a página do app na Microsoft Store.", Last = i == list.Count - 1, Content = b });
            }
        }

        private async void BundledClick(object sender, RoutedEventArgs e)
        {
            var chosen = _bundled.Where(IsPicked).ToList();
            if (chosen.Count == 0) return;
            if (!await Shell.Ask(chosen.Count == 1 ? $"Remover {chosen[0].Title}?" : $"Remover {chosen.Count} apps?", string.Join(", ", chosen.Select(c => c.Title)) + ".\n\nDá para instalar de novo pela Microsoft Store.", "Remover", true)) return;
            await Do(BundledButton, async () =>
            {
                _removing = true;
                BundledProgress.Visibility = Visibility.Visible;
                try
                {
                    var failed = await Debloat.Remove(S.Apps, Settings, chosen, i => Dispatcher.BeginInvoke(new Action(() => { BundledText.Text = "Removendo " + chosen[i].Title; BundledProgress.Value = (double)i / chosen.Count; })), CancellationToken.None);
                    FirstSteps.Done("windows");
                    Sounds.Play(failed.Count == 0 ? Sounds.Done : Sounds.Alert);
                    if (failed.Count == 0) Toast(Fmt.Count(chosen.Count, "app removido.", "apps removidos."));
                    else await Shell.Ask($"{chosen.Count - failed.Count} de {chosen.Count} apps removidos", string.Join("\n", failed.Take(8).Select(f => f.App.Title + ": " + f.Error)), "Entendi", false, null, null);
                }
                finally { _removing = false; BundledProgress.Visibility = Visibility.Collapsed; _storeLoaded = false; }
            });
            await LoadBundled();
        }

        // ---------- aplicativos padrão ----------

        private async Task LoadDefaults()
        {
            var items = await Task.Run(() => DefaultApps.Read());
            Defaults.Children.Clear();
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                var row = new Row { Title = it.Type, Icon = it.Icon, Last = i == items.Count - 1 };
                row.Content = new TextBlock { Style = (Style)FindResource(it.Missing ? "Muted" : "Body"), Text = it.App };
                Defaults.Children.Add(row);
            }
            var apps = await Task.Run(() => DefaultApps.Registered(S.Registry));
            Registered.Children.Clear();
            foreach (var a in apps)
            {
                var b = new Button { Content = a.Title, Margin = new Thickness(0, 0, 10, 10) };
                b.Click += (_, _) => DefaultApps.OpenSettings(a);
                Registered.Children.Add(b);
            }
            var all = new Button { Content = "Ver todos nas Configurações", Style = (Style)FindResource("Quiet"), Margin = new Thickness(0, 0, 0, 10) };
            Ui.SetIcon(all, "arrow-square-out");
            all.Click += (_, _) => DefaultApps.OpenSettings();
            Registered.Children.Add(all);
        }
    }
}
