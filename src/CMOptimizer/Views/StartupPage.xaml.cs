using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CMOptimizer.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views
{
    public sealed class StartupRow : Observable
    {
        internal readonly StartupItem Item;
        private ImageSource? _image;
        internal StartupRow(StartupItem i) { Item = i; }

        public string Title => Item.Name;
        public string Detail => Item.Company.Length > 0 ? Item.Company : Item.Exe ?? Item.Command;
        public string Command => Item.Command;
        public string Where => Item.Where;
        public bool Broken => Item.Broken;
        public string Glyph => Item.Kind switch { StartupKind.Task => "calendar-blank", StartupKind.Service => "gear-six", _ => "app-window" };
        public string Impact => Item.Impact switch { StartupImpact.High => "Impacto alto", StartupImpact.Medium => "Impacto médio", StartupImpact.Low => "Impacto baixo", _ => "" };
        public bool HasImpact => Impact.Length > 0;
        public bool Enabled => Item.Enabled;
        public bool NoIcon => _image == null;
        public ImageSource? Image { get => _image; set { if (Set(ref _image, value)) Raise(nameof(NoIcon)); } }
        internal void Changed() { Raise(nameof(Enabled)); Raise(nameof(Where)); }
    }

    public partial class StartupPage : PageBase
    {
        private readonly List<StartupRow>?[] _data = new List<StartupRow>?[3];
        private readonly string?[] _failed = new string?[3];
        private Task _load = Task.CompletedTask;

        public StartupPage()
        {
            InitializeComponent();
            TabBar.Changed += i => _load = Load(i, false);
        }

        public override void OnShow(string? argument)
        {
            Array.Clear(_data, 0, 3); // pode ter mudado por fora
            TabBar.Select(argument == "servicos" ? 2 : argument == "tarefas" ? 1 : Math.Max(0, TabBar.Selected));
        }

        internal override Task Ready() => _load;

        private async Task Load(int tab, bool force)
        {
            Note.Text = tab switch
            {
                0 when !S.Windows.Is8 => "A mudança vale na próxima vez que você entrar no Windows. O que você desliga fica guardado e volta igual quando ligar.",
                0 => "A mudança é a mesma do Gerenciador de Tarefas e vale na próxima vez que você entrar no Windows." + (Elevation.IsAdmin ? "" : " Abra como administrador para ver o impacto que o Windows mediu em cada app."),
                1 => "Tarefas que rodam quando você liga o PC ou entra na conta. As de manutenção do próprio Windows ficam de fora.",
                _ => "Serviços de outros fabricantes que ligam junto com o PC. Desligado aqui, o serviço passa para manual: só roda quando algum programa pedir."
            };
            if (_data[tab] == null || force)
            {
                List.ItemsSource = null;
                Empty.Visibility = Visibility.Collapsed;
                Loading.Visibility = Visibility.Visible;
                _failed[tab] = null;
                try
                {
                    var items = await Task.Run(() => tab switch { 0 => S.Startup.Apps(), 1 => S.Startup.Tasks(), _ => S.Startup.Services() });
                    _data[tab] = items.Select(i => new StartupRow(i)).ToList();
                }
                catch (Exception ex) { Log.Error("Inicialização", ex); _data[tab] = new List<StartupRow>(); _failed[tab] = ex.Message; }
                Loading.Visibility = Visibility.Collapsed;
                foreach (var r in _data[tab]!) LoadIcon(r);
            }
            if (TabBar.Selected == tab) Show();
        }

        private static async void LoadIcon(StartupRow r) => r.Image = await Task.Run(() => AppIcons.Get(r.Item.Exe));

        private void Show()
        {
            var all = _data[Math.Max(0, TabBar.Selected)];
            if (all == null) return;
            var text = Search.Text.Trim();
            var rows = all.Where(r => text.Length == 0 || r.Title.Has(text) || r.Detail.Has(text)).ToList();
            List.ItemsSource = rows;
            Empty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            var failed = _failed[Math.Max(0, TabBar.Selected)];
            Empty.Title = failed != null ? "Não deu para ler esta lista" : all.Count == 0 ? "Nada abre junto com o Windows aqui" : "Nenhum item encontrado";
            Empty.Description = failed ?? (all.Count == 0 ? "Quando um programa se colocar na inicialização, ele aparece nesta lista." : "Tente outro nome.");
        }

        private void SearchChanged(object sender, TextChangedEventArgs e) { if (IsLoaded) Show(); }

        private async void SwitchClick(object sender, RoutedEventArgs e)
        {
            var box = (CheckBox)sender;
            var row = (StartupRow)box.DataContext;
            bool on = box.IsChecked == true;
            void Sync() => box.GetBindingExpression(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty)?.UpdateTarget();
            Sync(); // só muda de verdade se o Windows aceitar
            if (row.Item.NeedsAdmin && !await NeedAdmin((on ? "Ligar " : "Desligar ") + row.Title, "inicializacao" + (TabBar.Selected == 1 ? "/tarefas" : TabBar.Selected == 2 ? "/servicos" : ""))) return;
            await Do(box, async () =>
            {
                await Task.Run(() => S.Startup.SetEnabled(row.Item, on));
                Toast(on ? $"{row.Title} volta a abrir com o Windows." : row.Item.Kind == StartupKind.Service ? $"{row.Title} passou para manual." : $"{row.Title} não abre mais com o Windows.");
            });
            row.Changed();
            Sync();
        }

        private void MoreClick(object sender, RoutedEventArgs e)
        {
            var b = (Button)sender;
            var r = (StartupRow)b.DataContext;
            var menu = new ContextMenu { PlacementTarget = b, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            void Add(string text, string icon, Action run) { var i = new MenuItem { Header = text }; Ui.SetIcon(i, icon); i.Click += (_, _) => run(); menu.Items.Add(i); }
            if (r.Item.Exe != null && !r.Broken) Add("Abrir a pasta do programa", "folder-open", () => Runner.Reveal(r.Item.Exe));
            Add("O que é isto? (pesquisar na web)", "question", () => Runner.TryOpen("https://www.google.com/search?q=" + Uri.EscapeDataString($"{r.Title} {r.Item.Company} inicialização Windows")));
            if (r.Item.Command.Length > 0) Add("Copiar o comando", "copy", () => { try { Clipboard.SetText(r.Item.Command); Toast("Comando copiado."); } catch (Exception ex) { Log.Warn(ex.Message); } });
            menu.IsOpen = true;
        }
    }
}
