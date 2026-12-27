using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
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
    public sealed class VtRow : Observable
    {
        internal readonly VtProgram Program;
        private ImageSource? _image;
        internal VtRow(VtProgram p) { Program = p; }

        public string Title => Program.Title + (Program.Count > 1 ? $" ({Program.Count})" : "");
        public string Path => Program.Path;
        public string Signer => Program.Sign.State switch
        {
            SignState.Microsoft => Program.Sign.Signer.Or("Microsoft"), SignState.Signed => Program.Sign.Signer, SignState.Unsigned => "Sem assinatura", SignState.Broken => "Assinatura quebrada", _ => ""
        };
        public string Tone => Program.State == VtState.Trusted ? "None" : Program.Level?.ToString() ?? "None";
        public string Glyph => Program.State switch
        {
            VtState.Waiting => "clock", VtState.Checking => "hourglass", VtState.Trusted => "windows-logo", _ => CheckStrip.IconOf(Program.Level ?? Level.Unknown)
        };
        public string Result => Program.State switch
        {
            VtState.Waiting => "Na fila", VtState.Checking => "Consultando", VtState.Trusted => "Assinado pela Microsoft", VtState.NoAccess => "O Windows não deixou ler",
            VtState.Local => Program.Odd != null ? "Estranho" : Program.Sign.State is SignState.Signed or SignState.Microsoft ? "Nada estranho" : "Sem assinatura",
            _ => Program.Report is not { Known: true } r ? "Nunca enviado ao VirusTotal" : r.Hits == 0 ? $"Nenhum de {r.Engines} antivírus acusa" : $"{r.Hits} de {r.Engines} antivírus {(r.Hits == 1 ? "acusa" : "acusam")}"
        };
        /// <summary>O que há de estranho no nome, na pasta ou na assinatura.</summary>
        public string Reason => Program.Odd is { } odd && Program.Level is Level.Attention or Level.Critical ? odd.Text : "";
        public bool HasReason => Reason.Length > 0;
        public string Detail => Program.State != VtState.Done || Program.Report is not { } r ? ""
            : !r.Known ? "Comum em programas novos"
            : r.Hits == 0 ? "" : r.Label.Length > 0 ? r.Label : r.Hits <= 3 ? "Com tão poucos, pode ser engano" : "";
        public bool HasDetail => Detail.Length > 0;
        public bool NoIcon => _image == null;
        public ImageSource? Image { get => _image; set { if (Set(ref _image, value)) Raise(nameof(NoIcon)); } }

        internal string? Brush => Program.State switch { VtState.Waiting when Program.Odd == null => null, VtState.Checking => "Accent", VtState.Trusted => "Block5", _ => CheckStrip.BrushOf(Program.Level ?? Level.Unknown) };
        internal void Refresh() { foreach (var n in new[] { nameof(Tone), nameof(Glyph), nameof(Result), nameof(Detail), nameof(HasDetail), nameof(Signer), nameof(Reason), nameof(HasReason) }) Raise(n); }
    }

    /// <summary>Programas abertos conferidos no VirusTotal pela impressão digital, com a chave da própria pessoa.</summary>
    public partial class VirusTotalView : UserControl
    {
        private readonly ObservableCollection<VtRow> _rows = new();
        private List<VtRow> _order = new();
        private bool _changingKey;
        private static VirusTotalScan Scan => AppServices.Current.VirusTotal;
        private static AppSettings Settings => AppSettings.Current;

        public VirusTotalView()
        {
            InitializeComponent();
            List.ItemsSource = _rows;
            Blocks.Picked += i => { if (i < _order.Count) { List.SelectedItem = _order[i]; List.ScrollIntoView(_order[i]); } };
            Loaded += (_, _) => { Listen(false); Listen(true); Rebuild(); };
            Unloaded += (_, _) => Listen(false);
        }

        private void Listen(bool on)
        {
            if (on) { Scan.ListChanged += OnList; Scan.ProgramChanged += OnProgram; Scan.StateChanged += OnState; }
            else { Scan.ListChanged -= OnList; Scan.ProgramChanged -= OnProgram; Scan.StateChanged -= OnState; }
        }

        private void OnList() => Dispatcher.BeginInvoke(new Action(Rebuild));
        private void OnState() => Dispatcher.BeginInvoke(new Action(Refresh));
        private void OnProgram(VtProgram p) => Dispatcher.BeginInvoke(new Action(() =>
        {
            var row = _order.FirstOrDefault(r => r.Program == p);
            if (row == null) return;
            row.Refresh();
            Place(row);
            DrawBlocks();
        }));

        internal void Rebuild()
        {
            _rows.Clear();
            foreach (var p in Scan.Programs) { var r = new VtRow(p); _rows.Add(r); LoadIcon(r); }
            // Nos blocos, a fila vem na frente e se preenche da esquerda para a direita.
            _order = _rows.OrderBy(r => r.Program.State is VtState.Waiting or VtState.Checking ? 0 : r.Program.State == VtState.Trusted ? 2 : 1).ThenBy(r => VirusTotalScan.QueueRank(r.Program)).ThenBy(r => r.Program.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            Refresh();
        }

        private static async void LoadIcon(VtRow r) => r.Image = await Task.Run(() => AppIcons.Get(r.Path));

        /// <summary>Leva a linha para o grupo do resultado dela: o que merece atenção sobe.</summary>
        private void Place(VtRow row)
        {
            int from = _rows.IndexOf(row), rank = VirusTotalScan.Rank(row.Program), to = 0;
            foreach (var r in _rows)
            {
                if (r == row) continue;
                int other = VirusTotalScan.Rank(r.Program);
                if (other > rank || (other == rank && StringComparer.CurrentCultureIgnoreCase.Compare(r.Program.Title, row.Program.Title) > 0)) break;
                to++;
            }
            if (from >= 0 && from != to) _rows.Move(from, to);
        }

        private void DrawBlocks()
        {
            Blocks.Visibility = _order.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            Blocks.Show(_order.Select(r => (r.Brush, $"{r.Title}: {char.ToLower(r.Result[0], Fmt.Culture)}{r.Result.Substring(1)}")).ToList());

            var slices = new List<BlockSlice>();
            void Add(string name, string brush, Func<VtProgram, bool> which, bool empty = false) { var n = Scan.Programs.Count(which); if (n > 0) slices.Add(new BlockSlice(name, Fmt.Number(n), n, brush, empty)); }
            Add("Acusados", "CriticalFill", p => p.Report?.Hits > 3);
            Add("Muito estranhos", "CriticalFill", p => p.Level == Level.Critical && p.Report?.Hits is null or <= 3);
            Add("Para olhar", "AttentionFill", p => p.Level == Level.Attention);
            Add("Nada encontrado", "OkFill", p => p.State == VtState.Done && p.Level == Level.Ok);
            Add("Nada estranho", "OkFill", p => p.State == VtState.Local && p.Level == Level.Ok);
            Add("Sem assinatura", "InfoFill", p => p.State == VtState.Local && p.Level == Level.Info);
            Add("Nunca enviados", "InfoFill", p => p.State == VtState.Done && p.Level == Level.Info);
            Add("Assinados pela Microsoft", "Block5", p => p.State == VtState.Trusted);
            Add("Sem acesso", "Text3", p => p.State == VtState.NoAccess);
            Add("Na fila", "BlockEmpty", p => p.State is VtState.Waiting or VtState.Checking && p.Odd == null, true);
            // As fatias mudam de quantidade durante a conferência; a legenda precisa recomeçar.
            if (Legend.Tag as string != string.Join("|", slices.Select(s => s.Name))) Legend.Children.Clear();
            Legend.Tag = string.Join("|", slices.Select(s => s.Name));
            HomePage.FillLegend(Legend, slices, this);
        }

        private void Refresh()
        {
            bool has = Secret.Open(Settings.VirusTotalKey) != null;
            bool ask = _changingKey || Scan.KeyRefused;
            Setup.Visibility = ask ? Visibility.Visible : Visibility.Collapsed;
            Result.Visibility = ask ? Visibility.Collapsed : Visibility.Visible;
            KeyProblem.Visibility = Scan.KeyRefused ? Visibility.Visible : Visibility.Collapsed;
            KeyProblemText.Text = Scan.Problem ?? "";
            BackButton.Visibility = _changingKey && !Scan.KeyRefused ? Visibility.Visible : Visibility.Collapsed;
            BackButton.Content = has ? "Voltar sem trocar" : "Voltar";
            KeyBar.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
            KeyOptions.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            OptionsButton.Visibility = has ? Visibility.Visible : Visibility.Hidden;
            if (ask) return;

            bool reading = Scan.Phase == VtPhase.Reading, looking = Scan.Phase == VtPhase.Looking, idle = Scan.Phase == VtPhase.Idle;
            var all = Scan.Programs;
            int total = all.Count(p => p.State is VtState.Done or VtState.Waiting or VtState.Checking), done = all.Count(p => p.State is VtState.Done or VtState.Local);
            var worst = all.Select(p => p.Level).Where(l => l is Level.Attention or Level.Critical).DefaultIfEmpty(null).Max();

            HeadTitle.Text = reading ? "Lendo os processos em execução" : all.Count == 0 ? "Há algum processo estranho em execução?" : Scan.Summary();
            HeadText.Text = reading ? "Calculando a impressão digital e conferindo a assinatura de cada um."
                : looking ? $"Conferidos {done} de {total}. " + (Scan.Left <= 4 ? "Quase no fim." : $"Faltam cerca de {Fmt.Duration(Scan.TimeLeft)}; pode usar o PC e o app normalmente.")
                : Scan.Problem ?? (worst == Level.Critical ? "Se você não reconhece o programa, encerre e rode uma verificação completa do antivírus."
                : worst == Level.Attention ? "O motivo está em cada linha. Poucos sinais costumam ser engano; confira se você conhece o programa."
                : Scan.Finished is { } f ? $"Conferido {Fmt.When(f)}." + (has ? "" : " Falta comparar com o VirusTotal.")
                : has ? "O app calcula a impressão digital (hash) de cada processo e pergunta por ela ao VirusTotal. Nenhum arquivo é enviado." : "O app confere a assinatura, o nome e a pasta de cada processo e calcula a impressão digital (hash) dele.");
            HeadIcon.Kind = reading ? "hourglass" : worst is { } w ? CheckStrip.IconOf(w) : done > 0 && idle && Scan.Problem == null ? CheckStrip.IconOf(Level.Ok) : "scan";
            HeadIcon.SetResourceReference(Icon.ForegroundProperty, reading ? "Text3" : worst is { } b ? CheckStrip.BrushOf(b) : done > 0 && idle && Scan.Problem == null ? "OkFill" : "Accent");
            Reading.Visibility = reading ? Visibility.Visible : Visibility.Collapsed;
            StartButton.Visibility = idle ? Visibility.Visible : Visibility.Collapsed;
            StartButton.Content = all.Count == 0 ? "Conferir processos" : all.Any(p => p.State == VtState.Waiting) ? "Continuar" : "Conferir de novo";
            StopButton.Visibility = idle ? Visibility.Collapsed : Visibility.Visible;
            DefenderButton.Visibility = worst == Level.Critical ? Visibility.Visible : Visibility.Collapsed;
            Everything.IsEnabled = idle;
            Everything.IsChecked = Settings.VirusTotalAll;
            Empty.Visibility = _rows.Count == 0 && !reading ? Visibility.Visible : Visibility.Collapsed;
            AdminButton.Visibility = Scan.Hidden > 0 && !Elevation.IsAdmin && idle ? Visibility.Visible : Visibility.Collapsed;
            Foot.Text = (Scan.Hidden > 0 ? $"{Fmt.Count(Scan.Hidden, "processo protegido ficou", "processos protegidos ficaram")} de fora. " : "") +
                "A conferência olha o arquivo principal de cada programa. Ela não enxerga código escondido na memória e não substitui o antivírus.";
            DrawBlocks();
        }

        internal async Task Start()
        {
            await Scan.Run(Secret.Open(Settings.VirusTotalKey), Settings.VirusTotalAll);
        }

        private async void StartClick(object sender, RoutedEventArgs e) => await Start();
        private void StopClick(object sender, RoutedEventArgs e) => Scan.Stop();
        private void DefenderClick(object sender, RoutedEventArgs e) => App.Current.Shell!.Go("seguranca");
        private async void AdminClick(object sender, RoutedEventArgs e) => await App.Current.Shell!.NeedAdmin("Ler os processos protegidos", "virustotal/conferir");
        /// <summary>Na janela compacta, a caixa e o botão de baixo do painel viram este menu.</summary>
        private void OptionsClick(object sender, RoutedEventArgs e)
        {
            var b = (Button)sender;
            var menu = new ContextMenu { PlacementTarget = b, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            var all = new MenuItem { Header = Settings.VirusTotalAll ? "Conferir só os que não são da Microsoft" : "Conferir também os da Microsoft" };
            Ui.SetIcon(all, "windows-logo");
            all.Click += (_, _) => { Everything.IsChecked = !Settings.VirusTotalAll; EverythingClick(this, e); };
            var key = new MenuItem { Header = "Trocar chave" };
            Ui.SetIcon(key, "key");
            key.Click += ChangeKeyClick;
            menu.Items.Add(all);
            menu.Items.Add(key);
            menu.IsOpen = true;
        }

        private void EverythingClick(object sender, RoutedEventArgs e) { Settings.VirusTotalAll = Everything.IsChecked == true; Settings.Save(); }

        // ---------- chave ----------

        private void JoinClick(object sender, RoutedEventArgs e) => Core.Runner.TryOpen("https://www.virustotal.com/gui/join-us");
        private void KeyPageClick(object sender, RoutedEventArgs e) => Core.Runner.TryOpen("https://www.virustotal.com/gui/my-apikey");
        private void ChangeKeyClick(object sender, RoutedEventArgs e) { Scan.Stop(); _changingKey = true; Refresh(); Key.Focus(); }
        private void BackClick(object sender, RoutedEventArgs e) { _changingKey = false; Key.Clear(); Refresh(); }

        private async void SaveClick(object sender, RoutedEventArgs e)
        {
            var key = Key.Password.Trim();
            if (!VtClient.LooksLikeKey(key))
            {
                App.Current.Shell?.Toast("A chave do VirusTotal tem 64 letras e números. Confira se copiou inteira.", "warning.fill", "Attention");
                Key.Focus();
                return;
            }
            Settings.VirusTotalKey = Secret.Protect(key);
            Settings.Save();
            Key.Clear();
            _changingKey = false;
            await Start();
        }

        // ---------- cada programa ----------

        private void MoreClick(object sender, RoutedEventArgs e)
        {
            var b = (Button)sender;
            var r = (VtRow)b.DataContext;
            var menu = new ContextMenu { PlacementTarget = b, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            void Add(string text, string icon, Action run) { var i = new MenuItem { Header = text }; Ui.SetIcon(i, icon); i.Click += (_, _) => run(); menu.Items.Add(i); }
            var p = r.Program;
            if (p.Report is { Known: true }) Add("Ver o relatório no VirusTotal", "arrow-square-out", () => Core.Runner.TryOpen(p.Report.Page));
            else if (p.Report != null) Add("Enviar o arquivo pelo site", "arrow-square-out", () => { Core.Runner.TryOpen("https://www.virustotal.com/gui/home/upload"); Core.Runner.Reveal(p.Path); });
            else if (p.Hash.Length > 0) Add("Procurar no site do VirusTotal", "arrow-square-out", () => Core.Runner.TryOpen("https://www.virustotal.com/gui/file/" + p.Hash));
            if (p.Hash.Length > 0) Add("Copiar o hash SHA-256", "copy", () => { try { Clipboard.SetText(p.Hash); App.Current.Shell?.Toast("Hash copiado."); } catch (Exception ex) { Log.Warn("Área de transferência: " + ex.Message); } });
            Add("Abrir a pasta do programa", "folder-open", () => Core.Runner.Reveal(p.Path));
            if (p.State != VtState.Trusted) Add("Encerrar o processo", "x", async () => await End(p));
            menu.IsOpen = true;
        }

        private static async Task End(VtProgram p)
        {
            var shell = App.Current.Shell!;
            var g = await Task.Run(() => ProcessService.Read().FirstOrDefault(x => x.Path.Same(p.Path)));
            if (g == null) { shell.Toast($"{p.Title} já está fechado."); return; }
            if (!await shell.Ask($"Encerrar {p.Title}?", "O programa fecha agora. O arquivo dele continua no PC.", "Encerrar", true)) return;
            var errors = await Task.Run(() => ProcessService.End(g, false));
            if (errors.Count == 0) shell.Toast($"{p.Title} encerrado."); else shell.Toast(errors[0], "warning.fill", "Attention");
        }
    }
}
