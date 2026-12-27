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
    /// <summary>Temperatura do processador, da memória, da placa de vídeo e dos discos.</summary>
    public partial class HeatPage : PageBase
    {
        private sealed class Line
        {
            public string Key = "";
            public Row Row = null!;
            public TextBlock Number = null!, State = null!, Text = null!;
            public HeatBar Bar = null!;
        }

        private readonly List<Line> _lines = new();
        private bool _on, _installing;
        private Window? _window;
        private Task _load = Task.CompletedTask;

        public HeatPage() => InitializeComponent();

        public override void OnShow(string? argument)
        {
            if (_window != null) _window.StateChanged -= Follow;
            _window = Shell;
            _window.StateChanged += Follow;
            Read(true);
            Show();
            // Voltou como administrador depois de a pessoa aceitar a instalação.
            if (argument == "instalar" && Elevation.IsAdmin && S.Heat.Gap is HeatGap.None or HeatGap.NeedsReader) _load = Install();
        }

        public override void OnHide()
        {
            if (_window != null) _window.StateChanged -= Follow;
            _window = null;
            Read(false);
        }

        private void Read(bool on)
        {
            if (on == _on) return;
            _on = on;
            if (on) { S.Heat.Changed += Later; S.Heat.Start(); } else { S.Heat.Changed -= Later; S.Heat.Stop(); }
        }

        /// <summary>Minimizado, ninguém vê os números, e perguntar toda hora não deixaria a placa de vídeo descansar.</summary>
        private void Follow(object? sender, EventArgs e) => Read(_window?.WindowState != WindowState.Minimized);
        internal override Task Ready() => _load;

        private void Later() => Dispatcher.BeginInvoke(new Action(Show));

        private void Show()
        {
            var items = S.Heat.Items;
            Box.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (!_lines.Select(l => l.Key).SequenceEqual(items.Select(i => i.Key))) Build(items);
            for (int i = 0; i < items.Count; i++) Fill(_lines[i], items[i]);
            Foot.Visibility = items.Count == 0 || items.Any(i => i.Now != null) ? Visibility.Visible : Visibility.Collapsed;
            Foot.Text = items.Count == 0 ? "Lendo os sensores..." : "O traço marca onde a peça começa a ficar quente, e o bloco vazado, a temperatura mais alta desde que o app abriu.";
            if (!_installing) ShowGap(items.Count > 0 ? S.Heat.Gap : HeatGap.None);
        }

        private void Build(List<HeatReading> items)
        {
            _lines.Clear();
            Parts.Children.Clear();
            for (int i = 0; i < items.Count; i++)
            {
                var l = new Line { Key = items[i].Key, Bar = new HeatBar { Margin = new Thickness(0, 10, 0, 0) } };
                l.Number = new TextBlock { Style = (Style)FindResource("Number"), FontSize = 24, HorizontalAlignment = HorizontalAlignment.Right };
                l.State = new TextBlock { Style = (Style)FindResource("Muted"), HorizontalAlignment = HorizontalAlignment.Right };
                l.Text = new TextBlock { Style = (Style)FindResource("Faint"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 7, 0, 0) };
                l.Row = new Row
                {
                    Title = items[i].Title, Description = items[i].Name, Last = i == items.Count - 1,
                    Icon = items[i].Kind switch { HeatKind.Cpu => "cpu", HeatKind.Memory => "memory", HeatKind.Gpu => "graphics-card", _ => "hard-drive" },
                    Content = new StackPanel { Children = { l.Number, l.State }, MinWidth = 96 },
                    Footer = new StackPanel { Children = { l.Bar, l.Text } }
                };
                _lines.Add(l);
                Parts.Children.Add(l.Row);
            }
        }

        private static void Fill(Line l, HeatReading r)
        {
            bool read = r.Now != null;
            l.Row.Description = r.Name;
            l.Number.Text = read ? HeatReading.Text(r.Now!.Value) : "";
            l.Number.Visibility = read ? Visibility.Visible : Visibility.Collapsed;
            l.State.Text = r.State;
            string tone = r.Level switch { Level.Critical => "Critical", Level.Attention => "Attention", _ => "Text" };
            l.Number.SetResourceReference(TextBlock.ForegroundProperty, tone);
            l.State.SetResourceReference(TextBlock.ForegroundProperty, r.Level is Level.Critical or Level.Attention ? tone : "Text2");
            l.Bar.Visibility = read ? Visibility.Visible : Visibility.Collapsed;
            if (read) l.Bar.Show(r.Now!.Value, r.Peak ?? r.Now.Value, r.Warn, r.Limit);
            var advice = r.Level is Level.Ok or Level.Unknown ? "" : r.Kind switch
            {
                HeatKind.Cpu => "Confira a ventoinha e a poeira, e veja em Processos o que está pesando.", HeatKind.Gpu => "Confira as ventoinhas da placa e a poeira. Em jogos é normal esquentar mais.",
                HeatKind.Memory => "Confira se o ar circula dentro do gabinete.", _ => "Confira se o ar circula em volta dele."
            };
            l.Text.Text = read ? $"Máxima: {HeatReading.Text(r.Peak ?? r.Now!.Value)}. Quente a partir de {HeatReading.Text(r.Warn)}." + (r.Note.Length > 0 ? "\n" + r.Note : "") + (advice.Length > 0 ? "\n" + advice : "") : r.Note;
            l.Text.Visibility = l.Text.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowGap(HeatGap gap)
        {
            GapBox.Visibility = gap == HeatGap.None ? Visibility.Collapsed : Visibility.Visible;
            Busy.Visibility = Visibility.Collapsed;
            GapText.Text = gap switch
            {
                HeatGap.NeedsReader => "O Windows não informa a temperatura do processador nem da memória. Com um leitor de sensores gratuito, elas aparecem aqui.",
                HeatGap.NeedsAdmin => "O processador e a memória só podem ser lidos com o app aberto como administrador.",
                HeatGap.OldWindows => "Neste Windows não dá para ler o processador e a memória: o leitor de sensores pede o Windows 10 1809 ou mais novo, de 64 bits.",
                HeatGap.Silent => "O leitor de sensores está instalado, mas o processador não respondeu. Reinicie o PC. Se continuar assim, o modelo dele ainda não é reconhecido.",
                _ => ""
            };
            GapButton.Content = gap == HeatGap.NeedsReader ? "Instalar leitor" : "Abrir como administrador";
            GapButton.Visibility = gap is HeatGap.NeedsReader or HeatGap.NeedsAdmin ? Visibility.Visible : Visibility.Collapsed;
            Ui.SetAdmin(GapButton, !Elevation.IsAdmin);
        }

        private async void GapClick(object sender, RoutedEventArgs e)
        {
            if (S.Heat.Gap == HeatGap.NeedsAdmin) { Shell.Elevate("temperatura"); return; }
            if (!await Shell.Ask("Instalar o leitor de sensores?",
                "O CMOptimizer usa o PawnIO, um driver gratuito e de código aberto. A versão assinada é baixada do endereço oficial e conferida antes de instalar.\n\nEle fica instalado no Windows, só atende programas abertos como administrador e dá para remover quando quiser, em Aplicativos.",
                "Instalar")) return;
            if (!Elevation.IsAdmin) { Shell.Elevate("temperatura/instalar"); return; }
            await (_load = Install());
        }

        private async Task Install()
        {
            if (_installing || SensorDriver.Installed(S.Registry)) return;
            _installing = S.Heat.Hold = true;
            GapBox.Visibility = Busy.Visibility = Visibility.Visible;
            GapButton.Visibility = Visibility.Collapsed;
            try
            {
                await Do(GapButton, async () =>
                {
                    var r = await Task.Run(() => SensorDriver.Install(S.Registry, (text, part) => Dispatcher.BeginInvoke(new Action(() => { GapText.Text = text + (part is { } p ? ", " + Fmt.Percent(p) : "") + "."; Busy.Value = part; }))));
                    if (!r.Ok) Warn(r.Message); else if (r.Reboot) Warn(r.Message); else Toast("Leitor instalado. As temperaturas aparecem em alguns segundos.");
                });
            }
            finally { _installing = S.Heat.Hold = false; Busy.Value = null; Show(); }
        }
    }
}
