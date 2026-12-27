using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using CMOptimizer.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views
{
    public sealed class DriverRow : Observable
    {
        internal readonly DriverPack Pack;
        private string _work = "";
        private bool _free = true;
        internal DriverRow(DriverPack p) { Pack = p; }

        private static string Day(DateTime? d) => d is { Year: > 1999 } x ? x.ToString("dd/MM/yyyy", Fmt.Culture) : "";

        public string Title => Pack.Title;
        public string KindIcon => Pack.Kind.Icon;
        public string Detail => string.Join(", ", new[] { Pack.Kind.Name, Pack.Main.Provider, Pack.Others > 0 ? "mais " + Fmt.Count(Pack.Others, "dispositivo", "dispositivos") : "" }.Where(s => s.Length > 0));
        public string Tip => string.Join("\n", Pack.Devices.Take(12).Select(d => d.Name)) + (Pack.Devices.Count > 12 ? "\n..." : "");
        public string Now => Pack.Absent ? "Desligado" : Pack.Main.VersionText.Or(Pack.Missing ? "Nenhum" : "Sem número");
        public string NowDate => Day(Pack.Main.Date);
        public bool HasNowDate => NowDate.Length > 0;
        /// <summary>Sem driver, a linha do problema já diz tudo.</summary>
        public bool HasNow => !Pack.Missing || Pack.Main.VersionText.Length > 0;
        public string NowLine => Pack.Absent ? "O dispositivo não está ligado ao PC" : Pack.Main.VersionText.Length == 0 ? "Instalado, sem número de versão" : "Instalado " + Now + (NowDate.Length > 0 ? ", de " + NowDate : "");

        public string Tone => Pack.Level == Level.Unknown ? "None" : Pack.Level.ToString();
        public string Glyph => Pack.Gone ? "trash" : Pack.State switch
        {
            DriverState.Checking => "hourglass", DriverState.Waiting => "clock", DriverState.Unlisted => Pack.Level == Level.Critical ? "x-circle.fill" : "question.fill",
            _ => CheckStrip.IconOf(Pack.Level)
        };
        public string New => _work.Length > 0 ? _work : Pack.Gone ? "Removido" : Pack.State switch
        {
            DriverState.Checking => "Procurando", DriverState.Waiting => "Ainda não comparado", DriverState.Unlisted => "Fora do catálogo", DriverState.Updated => Pack.Result.Or("Atualizado"),
            DriverState.Outdated => Pack.Offer?.VersionText.Or("Há um mais novo") ?? "", _ => "Nada mais novo"
        };
        public string NewDate => Pack.Gone ? _work.Length > 0 ? "" : "Cópia da " + Pack.Removed!.Main.VersionText.Or("versão antiga") : _work.Length > 0 || Pack.State != DriverState.Outdated ? Pack.State == DriverState.Unlisted ? "Veja no site do fabricante" : "" : string.Join(", ", new[] { Day(Pack.Offer?.Date), Pack.Offer?.Size > 0 ? Fmt.Bytes(Pack.Offer.Size) : "" }.Where(s => s.Length > 0));
        public bool HasNewDate => NewDate.Length > 0;
        public string NewLine => _work.Length == 0 && Pack.Gone ? "Removido, com cópia da " + Pack.Removed!.Main.VersionText.Or("versão antiga") : _work.Length == 0 && Pack.State == DriverState.Outdated ? "Há " + (Pack.Offer?.VersionText.Or("um mais novo") ?? "") + (Day(Pack.Offer?.Date) is { Length: > 0 } d ? ", de " + d : "") : New;
        /// <summary>Problema do dispositivo ou motivo de a atualização não ter dado certo.</summary>
        public string Trouble => Pack.State != DriverState.Updated && Pack.Result.Length > 0 ? Pack.Result : Pack.ProblemText;
        public bool Troubled => Trouble.Length > 0;
        public bool CanUpdate => Pack.State == DriverState.Outdated && Pack.Offer != null && !Pack.Gone;
        /// <summary>Na janela compacta não cabe o botão com texto: ele vira um ícone.</summary>
        public bool CanUpdateHere => CanUpdate && !Controls.Layout.IsCompact;
        public bool CanUpdateIcon => CanUpdate && Controls.Layout.IsCompact;
        /// <summary>Na compacta, remover fica nos três pontos: ao lado de atualizar, um toque errado custaria caro.</summary>
        public bool CanRemoveHere => Pack.CanRemove && !Controls.Layout.IsCompact;
        public bool CanRestoreHere => Pack.Gone && !Controls.Layout.IsCompact;
        public bool CanRestoreIcon => Pack.Gone && Controls.Layout.IsCompact;
        /// <summary>Nenhuma outra tarefa em andamento.</summary>
        public bool Free { get => _free; internal set => Set(ref _free, value); }
        internal string Work { get => _work; set { if (_work != value) { _work = value; Refresh(); } } }

        internal string? Brush => Pack.Level switch { Level.Critical => "CriticalFill", Level.Attention => "AttentionFill", Level.Ok => "OkFill", _ => Pack.State switch { DriverState.Checking => "Accent", DriverState.Unlisted => "Text3", _ => null } };
        internal void Refresh() { foreach (var n in new[] { nameof(Tone), nameof(Glyph), nameof(New), nameof(NewDate), nameof(HasNewDate), nameof(NewLine), nameof(Trouble), nameof(Troubled), nameof(CanUpdate), nameof(CanUpdateHere), nameof(CanUpdateIcon), nameof(CanRemoveHere), nameof(CanRestoreHere), nameof(CanRestoreIcon) }) Raise(n); }
    }

    /// <summary>Drivers do PC: o que está instalado, o que há de mais novo na Microsoft, a troca e a remoção de cada um.</summary>
    public partial class DriversPage : PageBase
    {
        private readonly ObservableCollection<DriverRow> _rows = new();
        private Task _load = Task.CompletedTask;
        private bool _updating, _stop, _whole;
        private System.Threading.CancellationTokenSource? _cts;
        private static DriverCheck Check => S.Drivers;

        public DriversPage()
        {
            InitializeComponent();
            ShortHeader(Head);
            List.ItemsSource = _rows;
            Blocks.Picked += i => { if (i < _rows.Count) { List.SelectedItem = _rows[i]; List.ScrollIntoView(_rows[i]); } };
            // O cabeçalho das colunas some na janela compacta, e a lista precisa dos cantos e do respiro de cima.
            Loaded += (_, _) => { Controls.Layout.Changed -= Fit; Controls.Layout.Changed += Fit; Fit(); };
            Unloaded += (_, _) => Controls.Layout.Changed -= Fit;
        }

        private void Fit()
        {
            ListBox.CornerRadius = Controls.Layout.IsCompact ? new CornerRadius(6) : new CornerRadius(0, 0, 6, 6);
            ListBox.Margin = new Thickness(0, Controls.Layout.IsCompact ? 12 : 0, 0, 0);
            foreach (var r in _rows) r.Refresh();
        }

        public override void OnShow(string? argument)
        {
            Check.ListChanged -= OnList; Check.ListChanged += OnList;
            Check.PackChanged -= OnPack; Check.PackChanged += OnPack;
            Check.StateChanged -= OnState; Check.StateChanged += OnState;
            Rebuild();
            if (Check.Phase == DriverPhase.Idle && !_updating) _load = Start();
        }

        public override void OnHide() { Check.ListChanged -= OnList; Check.PackChanged -= OnPack; Check.StateChanged -= OnState; }
        internal override Task Ready() => _load;

        /// <summary>Lê os drivers e, se nunca comparou, faz mais de três dias ou algum mudou, já compara: é para isso que a pessoa veio.</summary>
        private async Task Start()
        {
            if (Check.Packs.Count == 0) await Check.Load();
            if (Check.Packs.Count > 0 && (Check.Checked == null || Check.Waiting > 0 || (DateTime.Now - Check.Checked.Value).TotalDays > 3) && Check.Note == null) await Check.Search();
        }

        private void OnList() => Dispatcher.BeginInvoke(new Action(Rebuild));
        private void OnState() => Dispatcher.BeginInvoke(new Action(ShowState));
        private void OnPack(DriverPack p) => Dispatcher.BeginInvoke(new Action(() => { _rows.FirstOrDefault(r => r.Pack == p)?.Refresh(); DrawBlocks(); }));

        private void Rebuild()
        {
            _rows.Clear();
            foreach (var p in Check.Packs) _rows.Add(new DriverRow(p) { Free = !_updating && Check.Phase == DriverPhase.Idle });
            ShowState();
        }

        private void DrawBlocks()
        {
            Blocks.Visibility = _rows.Count > 0 && !_updating ? Visibility.Visible : Visibility.Collapsed;
            Blocks.Show(_rows.Select(r => (r.Brush, r.Title + ": " + (r.Troubled ? r.Trouble : r.NewLine).ToLower(Fmt.Culture))).ToList());
            var slices = new List<BlockSlice>();
            void Add(string name, string brush, Func<DriverPack, bool> which, bool empty = false) { var n = Check.Packs.Count(which); if (n > 0) slices.Add(new BlockSlice(name, Fmt.Number(n), n, brush, empty)); }
            Add("Com problema", "CriticalFill", p => p.Level == Level.Critical);
            Add("Desatualizados", "AttentionFill", p => p.Level == Level.Attention);
            Add("Em dia", "OkFill", p => p.Level == Level.Ok);
            Add("Fora do catálogo", "Text3", p => p.Level == Level.Unknown && !p.Gone && p.State == DriverState.Unlisted);
            Add("Removidos", "BlockEmpty", p => p.Level == Level.Unknown && p.Gone, true);
            Add("Não comparados", "BlockEmpty", p => p.Level == Level.Unknown && !p.Gone && p.State is DriverState.Waiting or DriverState.Checking, true);
            if (Legend.Tag as string != string.Join("|", slices.Select(s => s.Name))) Legend.Children.Clear();
            Legend.Tag = string.Join("|", slices.Select(s => s.Name));
            HomePage.FillLegend(Legend, slices, this);
        }

        private void ShowState()
        {
            bool reading = Check.Phase == DriverPhase.Reading && !_updating, searching = Check.Phase == DriverPhase.Searching, idle = Check.Phase == DriverPhase.Idle && !_updating;
            int broken = Check.Broken, old = Check.Outdated;
            if (!_updating)
            {
                HeadTitle.Text = reading ? "Lendo os drivers deste PC" : searching ? "Comparando os drivers" : Check.Summary();
                HeadText.Text = reading ? "Leva alguns segundos."
                    : searching ? Check.Done < Check.Total ? $"{Check.Done} de {Check.Total} no catálogo da Microsoft." : "Falta a resposta do Windows Update, que pode demorar um minuto ou dois."
                    : string.Join(" ", new[] { Check.Note, Check.Checked is { } c ? $"Comparado {Fmt.When(c)}." : Check.Note == null ? "Clique em Comparar agora para saber quais têm versão mais nova." : null }.Where(s => s != null));
                Busy.Value = searching && Check.Total > 0 && Check.Done < Check.Total ? (double)Check.Done / Check.Total : null;
            }
            Busy.Visibility = reading || searching || _updating ? Visibility.Visible : Visibility.Collapsed;
            bool busy = reading || searching || _updating, known = Check.Checked != null && Check.Waiting == 0;
            HeadIcon.Kind = busy ? "hourglass" : broken > 0 ? "x-circle.fill" : old > 0 ? "warning.fill" : known ? "check-circle.fill" : "plug";
            HeadIcon.SetResourceReference(Icon.ForegroundProperty, busy ? "Text3" : broken > 0 ? "CriticalFill" : old > 0 ? "AttentionFill" : known ? "OkFill" : "Accent");
            SearchButton.Visibility = idle ? Visibility.Visible : Visibility.Collapsed;
            SearchButton.Content = Check.Checked == null ? "Comparar agora" : "Comparar de novo";
            var bulk = Bulk().Count;
            // Com algo para atualizar, essa é a ação principal da página.
            SearchButton.Style = (Style)FindResource(bulk > 1 ? typeof(Button) : "Primary");
            AllButton.Style = (Style)FindResource("Primary");
            AllButton.Visibility = idle && bulk > 1 ? Visibility.Visible : Visibility.Collapsed;
            AllButton.Content = $"Atualizar os {bulk}";
            Ui.SetAdmin(AllButton, !Elevation.IsAdmin);
            StopButton.Visibility = searching || _updating && !_whole ? Visibility.Visible : Visibility.Collapsed;
            Empty.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Empty.Title = reading ? "Lendo os drivers deste PC" : "Nenhum driver de fabricante";
            Empty.Description = reading ? "" : "Todos os dispositivos usam o driver do próprio Windows.";
            Foot.Text = (Check.WindowsDevices > 0 ? (Check.WindowsDevices == 1 ? "Outro dispositivo usa" : $"Outros {Fmt.Number(Check.WindowsDevices)} dispositivos usam") + " o driver do próprio Windows, que se atualiza com ele. " : "") +
                "Fabricantes de placa de vídeo costumam lançar antes no site deles; o endereço está nos três pontos da linha.";
            foreach (var r in _rows) r.Free = idle;
            DrawBlocks();
        }

        /// <summary>O que o botão de atualizar todos inclui. Firmware fica de fora: errar nele pode inutilizar a peça.</summary>
        private List<DriverRow> Bulk() => _rows.Where(r => r.CanUpdate && !r.Pack.Main.Class.Same("Firmware")).ToList();

        private async void SearchClick(object sender, RoutedEventArgs e) => await (_load = Check.Search());
        private void StopClick(object sender, RoutedEventArgs e)
        {
            _stop = true;
            _cts?.Cancel(); // vale enquanto baixa; uma instalação já começada vai até o fim
            Check.Stop();
            StopButton.Visibility = Visibility.Collapsed;
        }
        private void ManagerClick(object sender, RoutedEventArgs e) => Runner.TryOpen("devmgmt.msc");
        private async void UpdateClick(object sender, RoutedEventArgs e) => await Update(new List<DriverRow> { (DriverRow)((Button)sender).DataContext });
        private async void AllClick(object sender, RoutedEventArgs e) => await Update(Bulk());

        /// <param name="whole">Leva segundos e não dá para parar no meio, como uma remoção.</param>
        private void Begin(List<DriverRow> rows, bool whole = false)
        {
            _updating = true; _stop = false; _whole = whole;
            _cts = new System.Threading.CancellationTokenSource();
            foreach (var r in rows) { r.Pack.Result = ""; r.Work = "Na fila"; }
            ShowState();
        }

        private void End(List<DriverRow> rows)
        {
            foreach (var r in rows) r.Work = "";
            _updating = false;
            _cts?.Dispose(); _cts = null;
            Busy.Value = null;
            Rebuild();
        }

        /// <summary>Cria o ponto de restauração. Se não der, pergunta se segue assim mesmo; desistir liga o _stop.</summary>
        private async Task MakePoint(string wayBack)
        {
            HeadTitle.Text = "Criando um ponto de restauração";
            HeadText.Text = "Pode levar um minuto.";
            var error = await Task.Run(Check.Point);
            if (error == null || _stop) return;
            _stop = !await Shell.Ask("Seguir sem ponto de restauração?", error + " " + wayBack, "Seguir");
            Check.PointDone = !_stop;
        }

        // ---------- remoção ----------

        private async void RemoveClick(object sender, RoutedEventArgs e) => await Remove((DriverRow)((Button)sender).DataContext);
        private async void RestoreClick(object sender, RoutedEventArgs e) => await Restore((DriverRow)((Button)sender).DataContext);

        /// <summary>Pergunta se é isso mesmo, com o que vai acontecer com a peça, e só então tira o driver.</summary>
        internal async Task Remove(DriverRow r)
        {
            if (_updating || Check.Phase != DriverPhase.Idle) return;
            if (!await NeedAdmin("Remover um driver", "drivers")) return;
            bool point = Settings.RestorePointBeforeBulk && !Check.PointDone;
            var plan = await Task.Run(() => Check.Plan(r.Pack, point));
            if (plan.Blocked != null) { await Shell.Ask("Este driver não pode ser removido", plan.Blocked, "Entendi", false, null, null); return; }
            if (!await Shell.Ask($"Quer mesmo remover o driver de {r.Title}?", plan.Text, "Remover driver", true)) return;
            await Change(r, "Removendo o driver", point ? plan.Keeps ? "A cópia do driver é guardada do mesmo jeito." : "Este driver fica sem cópia: para voltar, só baixando de novo." : null, step => Check.Remove(r.Pack, plan, step), "Nada foi removido.");
        }

        internal async Task Restore(DriverRow r)
        {
            if (_updating || Check.Phase != DriverPhase.Idle) return;
            if (!await NeedAdmin("Devolver um driver", "drivers")) return;
            await Change(r, "Devolvendo o driver", null, step => Check.Restore(r.Pack, step), "");
        }

        /// <summary>Uma remoção ou devolução, com o andamento na linha e no topo da página.</summary>
        private async Task Change(DriverRow r, string title, string? wayBack, Func<Action<string, double?>, Task<InstallResult>> work, string given)
        {
            var one = new List<DriverRow> { r };
            Begin(one, true);
            InstallResult? result = null;
            try
            {
                if (wayBack != null) await MakePoint(wayBack);
                if (!_stop)
                {
                    HeadTitle.Text = title;
                    result = await Task.Run(() => work((what, _) => Dispatcher.BeginInvoke(new Action(() => { r.Work = what; HeadText.Text = r.Title + ": " + char.ToLower(what[0], Fmt.Culture) + what.Substring(1) + "."; }))));
                }
            }
            finally { End(one); }
            // A linha muda de lugar na lista: mostra onde ela ficou, que é onde está o Devolver.
            if (_rows.FirstOrDefault(x => x.Pack.Devices.Any(d => d.Id.Same(r.Pack.Main.Id))) is { } now) { List.SelectedItem = now; List.ScrollIntoView(now); }
            if (result == null) Toast(given, "info.fill", "Info");
            else if (result.Ok) Toast(result.Message);
            else Warn(result.Message);
        }

        private async Task Update(List<DriverRow> rows)
        {
            if (_updating || rows.Count == 0) return;
            if (!await NeedAdmin(rows.Count == 1 ? "Atualizar um driver" : "Atualizar drivers", "drivers")) return;
            // A rede por último: ela cai por alguns segundos, e os outros ainda precisam baixar.
            rows = rows.OrderBy(r => r.Pack.Devices.Any(d => d.Class.Same("Net"))).ToList();
            var size = rows.Sum(r => r.Pack.Offer?.Size ?? 0);
            bool firmware = rows.Any(r => r.Pack.Main.Class.Same("Firmware"));
            bool point = Settings.RestorePointBeforeBulk && !Check.PointDone;
            var text = (size > 0 ? $"São {Fmt.Bytes(size)} baixados da Microsoft. " : "") + (point ? "Antes, o app cria um ponto de restauração. " : "") +
                "A tela pode piscar e a rede ou o som podem parar por alguns segundos." + (firmware ? "\n\nEste é um firmware: deixe o PC na tomada e não desligue até terminar." : "");
            if (!await Shell.Ask(rows.Count == 1 ? $"Atualizar {rows[0].Title}?" : $"Atualizar {rows.Count} drivers?", text, "Atualizar")) return;

            Begin(rows);
            int ok = 0, tried = 0; bool reboot = false;
            try
            {
                if (point) await MakePoint("Se um driver novo der problema, o Gerenciador de Dispositivos ainda volta ao anterior, em Reverter Driver.");
                for (int i = 0; i < rows.Count && !_stop; i++)
                {
                    var r = rows[i];
                    HeadTitle.Text = rows.Count == 1 ? "Atualizando o driver" : $"Atualizando {i + 1} de {rows.Count}";
                    void Step(string what, double? part) => Dispatcher.BeginInvoke(new Action(() =>
                    {
                        var t = part is { } p ? $"{what}, {Fmt.Percent(p)}" : what;
                        r.Work = t;
                        HeadText.Text = r.Title + ": " + char.ToLower(t[0], Fmt.Culture) + t.Substring(1) + ".";
                        Busy.Value = (i + (part ?? 0)) / rows.Count is > 0 and var v ? v : null;
                    }));
                    Step("Preparando", null);
                    tried++;
                    var result = await Task.Run(() => Check.Update(r.Pack, Step, _cts!.Token));
                    r.Work = "";
                    if (result.Ok) { ok++; reboot |= result.Reboot; } else if (!result.Stopped) { r.Pack.Result = result.Message; r.Refresh(); }
                }
            }
            finally { End(rows); }
            if (ok == 0 && _stop) Toast("Atualização interrompida.");
            else if (ok == 0) Warn(rows.Count == 1 ? rows[0].Pack.Result.Or("O driver não foi atualizado.") : "Nenhum driver foi atualizado. O motivo está em cada linha.");
            else Toast((rows.Count == 1 ? "Driver atualizado." : $"{ok} de {tried} drivers atualizados.") + (reboot ? " Reinicie o PC para concluir." : ""));
        }

        /// <summary>Site de drivers do fabricante da placa de vídeo, pelo número dele no identificador.</summary>
        internal static (string Name, string Url)? Maker(DriverPack p)
        {
            if (!p.Main.Class.Same("Display")) return null;
            var id = string.Join("|", p.Main.Ids);
            return id.Has("VEN_10DE") ? ("NVIDIA", "https://www.nvidia.com/pt-br/drivers/") : id.Has("VEN_1002") ? ("AMD", "https://www.amd.com/pt/support")
                : id.Has("VEN_8086") ? ("Intel", "https://www.intel.com.br/content/www/br/pt/support/detect.html") : null;
        }

        private void MoreClick(object sender, RoutedEventArgs e)
        {
            var b = (Button)sender;
            var r = (DriverRow)b.DataContext;
            var menu = new ContextMenu { PlacementTarget = b, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            void Add(string text, string icon, Action run) { var i = new MenuItem { Header = text }; Ui.SetIcon(i, icon); i.Click += (_, _) => run(); menu.Items.Add(i); }
            var d = r.Pack.Main;
            if (Maker(r.Pack) is { } maker) Add("Abrir o site de drivers da " + maker.Name, "arrow-square-out", () => Runner.TryOpen(maker.Url));
            else Add("Procurar na internet", "magnifying-glass", () => Runner.TryOpen(WebSearch(d)));
            if (DriverCatalogLink(d) is { } link) Add("Ver no catálogo da Microsoft", "globe", () => Runner.TryOpen(link));
            Add("Propriedades do dispositivo", "gear-six", () => Runner.TryOpen("rundll32.exe", $"devmgr.dll,DeviceProperties_RunDLL /DeviceID \"{d.Id}\""));
            if (d.Ids.Length > 0) Add("Copiar o identificador", "copy", () => { try { Clipboard.SetText(d.Match.Or(d.Ids[0]).ToUpperInvariant()); Toast("Identificador copiado."); } catch (Exception ex) { Log.Warn("Área de transferência: " + ex.Message); } });
            var free = r.Free;
            void Act(string text, string icon, Func<Task> run) { Add(text, icon, async () => await run()); ((MenuItem)menu.Items[menu.Items.Count - 1]).IsEnabled = free; }
            if (r.Pack.Gone && r.Pack.State == DriverState.Outdated && r.Pack.Offer != null) Act("Instalar a versão " + r.Pack.Offer.VersionText.Or("mais nova"), "download-simple", () => Update(new List<DriverRow> { r }));
            if (r.Pack.Removed is { } copy)
            {
                Act("Devolver a versão " + copy.Main.VersionText.Or("removida"), "arrow-counter-clockwise", () => Restore(r));
                Act("Apagar a cópia guardada", "trash-simple", () => Forget(r));
            }
            if (r.Pack.CanRemove) { menu.Items.Add(new Separator()); Act("Remover driver", "trash", () => Remove(r)); }
            menu.IsOpen = true;
        }

        private async Task Forget(DriverRow r)
        {
            if (!await NeedAdmin("Apagar a cópia de um driver", "drivers")) return;
            var copy = r.Pack.Removed;
            if (copy == null || !await Shell.Ask("Apagar a cópia guardada?", $"A versão {copy.Main.VersionText} de {r.Title} ocupa {Fmt.Bytes(copy.Size)}. Sem a cópia, para ter esse driver de volta só baixando de novo.", "Apagar a cópia", true)) return;
            await Check.Forget(r.Pack);
            Toast("Cópia apagada.");
        }

        /// <summary>Busca comum com o nome da peça; sem driver, o identificador diz mais que "Controlador PCI".</summary>
        internal static string WebSearch(DriverDevice d)
        {
            var id = System.Text.RegularExpressions.Regex.Match(string.Join("|", d.Ids), @"(?:VEN|VID)_\w+&(?:DEV|PID)_\w+", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Value;
            var words = d.Missing && id.Length > 0 ? id : (d.Provider.Length > 0 && !d.Name.Has(d.Provider) ? d.Provider + " " : "") + d.Name;
            return "https://www.google.com/search?q=" + Uri.EscapeDataString("driver " + words);
        }

        private static string? DriverCatalogLink(DriverDevice d)
        {
            var (exact, broad) = CatalogClient.Queries(d);
            return (exact.LastOrDefault() ?? broad) is { } q ? CatalogClient.PageOf(q) : null;
        }
    }
}
