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
    /// <summary>Este PC: a ficha do computador, o que dá para melhorar nas peças e a entrada na BIOS.</summary>
    public partial class PcPage : PageBase
    {
        private Task _load = Task.CompletedTask;
        private bool _shown;

        public PcPage()
        {
            InitializeComponent();
            ShortHeader(Head);
            Ui.SetAdmin(BiosButton, !Elevation.IsAdmin);
        }

        public override void OnShow(string? argument) { if (!_shown && _load.IsCompleted) _load = Load(false); }
        internal override Task Ready() => _load;

        private async Task Load(bool again)
        {
            Reading.Visibility = Visibility.Visible;
            AgainButton.IsEnabled = CopyButton.IsEnabled = false;
            try
            {
                var pc = await Task.Run(() => PcInfo.Read(S, again, step => Dispatcher.BeginInvoke(new Action(() => ReadingText.Text = "Lendo: " + step.ToLower(Fmt.Culture)))));
                Show(pc);
                _shown = true;
            }
            catch (Exception ex) { Log.Error("Ficha do PC", ex); Warn("Não deu para ler as peças: " + ex.GetBaseException().Message); }
            finally { Reading.Visibility = Visibility.Collapsed; AgainButton.IsEnabled = CopyButton.IsEnabled = true; }
        }

        private void Show(PcInfo pc)
        {
            Main.Children.Clear();
            void Part(string icon, string kind, string name, string detail) { if (name.Length > 0) Main.Children.Add(PartCard(this, icon, kind, name, detail)); }
            Part("cpu", "Processador", pc.CpuName, pc.Cores > 0 ? $"{pc.Cores} núcleos, {pc.Threads} linhas de execução" : "");
            Part("graphics-card", "Placa de vídeo", pc.GpuName, pc.HasOwnGpu && pc.GpuMemory > 0 ? Fmt.Whole(pc.GpuMemory) + " de memória própria" : pc.HasOwnGpu ? "" : "Dentro do processador, usa a memória do PC");
            Part("memory", "Memória", pc.Ram > 0 ? (Fmt.Whole(pc.Ram) + " " + pc.RamType).Trim() : "", string.Join(", ", new[] { pc.RamSpeed > 0 ? Fmt.Number(pc.RamSpeed) + " MHz" : "", pc.RamModules > 0 ? Fmt.Count(pc.RamModules, "pente", "pentes") : "" }.Where(x => x.Length > 0)));
            Part("hard-drives", "Disco", pc.DiskName, pc.DiskSize > 0 ? Fmt.Whole(pc.DiskSize) : "");

            var tips = pc.Tips();
            TipBox.Visibility = tips.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            Tips.Children.Clear();
            for (int i = 0; i < tips.Count; i++) Tips.Children.Add(TurboPage.TipRow(tips[i], i == tips.Count - 1, this));

            // Cada grupo vai para a coluna mais curta até ali: as duas terminam quase juntas.
            Left.Children.Clear();
            Right.Children.Clear();
            int left = 0, right = 0;
            foreach (var g in pc.Groups)
            {
                bool first = left <= right;
                (first ? Left : Right).Children.Add(Group(g));
                if (first) left += g.Lines.Count + 3; else right += g.Lines.Count + 3;
            }
            Details.Visibility = Visibility.Visible;

            BiosRow.Description = pc.Uefi ? "O PC reinicia e já abre a tela da BIOS (UEFI), sem precisar acertar a tecla na hora de ligar."
                : "Este PC usa a BIOS antiga, que o Windows não consegue abrir. Reinicie e aperte Del, F2 ou F10 várias vezes logo ao ligar.";
            BiosButton.IsEnabled = pc.Uefi;
        }

        /// <summary>Uma peça em destaque: ícone, tipo, modelo e um detalhe. Também aparece na primeira abertura.</summary>
        internal static Border PartCard(FrameworkElement owner, string icon, string kind, string name, string detail)
        {
            var ic = new Icon { Kind = icon, Size = 26, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 14, 0) };
            ic.SetResourceReference(Controls.Icon.ForegroundProperty, "Accent");
            DockPanel.SetDock(ic, Dock.Left);
            var texts = new StackPanel();
            texts.Children.Add(new TextBlock { Style = (Style)owner.FindResource("Muted"), Text = kind });
            texts.Children.Add(new TextBlock { Style = (Style)owner.FindResource("Strong"), Text = name });
            if (detail.Length > 0) texts.Children.Add(new TextBlock { Style = (Style)owner.FindResource("Muted"), Text = detail, Margin = new Thickness(0, 1, 0, 0) });
            var row = new DockPanel();
            row.Children.Add(ic);
            row.Children.Add(texts);
            return new Border { Style = (Style)owner.FindResource("Panel"), Padding = new Thickness(16, 13, 16, 14), Child = row };
        }

        private Border Group(InfoGroup g)
        {
            var body = new StackPanel();
            var icon = new Icon { Kind = g.Icon, Size = 20, Margin = new Thickness(0, 0, 11, 0) };
            icon.SetResourceReference(Controls.Icon.ForegroundProperty, "Text2");
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 7) };
            head.Children.Add(icon);
            head.Children.Add(new TextBlock { Style = (Style)FindResource("H2"), Text = g.Title });
            body.Children.Add(head);
            foreach (var (name, value) in g.Lines)
            {
                var line = new Grid { Margin = new Thickness(0, 4, 0, 4) };
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(.72, GridUnitType.Star) });
                line.ColumnDefinitions.Add(new ColumnDefinition());
                var a = new TextBlock { Style = (Style)FindResource("Muted"), Text = name, Margin = new Thickness(0, 0, 12, 0) };
                var b = new TextBlock { Style = (Style)FindResource("Body"), FontSize = 13, Text = value };
                Grid.SetColumn(b, 1);
                line.Children.Add(a);
                line.Children.Add(b);
                body.Children.Add(line);
            }
            var box = new Border { Style = (Style)FindResource("Panel"), Child = body, Margin = new Thickness(0, 0, 0, 12) };
            box.SetResourceReference(Border.PaddingProperty, "CardPad");
            return box;
        }

        private void AgainClick(object sender, RoutedEventArgs e) => _load = Load(true);

        private void CopyClick(object sender, RoutedEventArgs e)
        {
            if (PcInfo.Known is not { } pc) return;
            try { Clipboard.SetText(pc.AsText()); Toast("Ficha copiada. É só colar."); }
            catch (Exception ex) { Log.Warn("Copiar ficha: " + ex.Message); Warn("Outro programa está usando a área de transferência. Tente de novo."); }
        }

        private async void BiosClick(object sender, RoutedEventArgs e)
        {
            if (!await NeedAdmin("Reiniciar na BIOS", "pc")) return;
            if (!await Shell.Ask("Reiniciar o PC na BIOS?", "Salve o que estiver aberto antes de continuar. Se o disco usa BitLocker, tenha a chave de recuperação à mão: mudar algumas opções da BIOS faz o Windows pedir por ela.\n\nPara sair sem mudar nada, escolha Exit ou aperte Esc.", "Reiniciar na BIOS")) return;
            await Do(BiosButton, async () =>
            {
                const string args = "/r /fw /t 3";
                var exe = System.IO.Path.Combine(Runner.System32, "shutdown.exe");
                var r = await Runner.Run(exe, args, timeoutMs: 20000);
                if (r.ExitCode == 203) r = await Runner.Run(exe, args, timeoutMs: 20000); // na primeira vez, algumas placas dizem que a opção não existe
                if (!r.Ok) Warn("O Windows recusou: " + (r.Error + r.Output).Trim().Or("código " + Fmt.Code(r.ExitCode)));
            });
        }
    }
}
