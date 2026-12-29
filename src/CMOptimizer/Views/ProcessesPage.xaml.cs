using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CMOptimizer.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views
{
    public sealed class ProcessRow : Observable
    {
        internal ProcGroup Group;
        private bool _selected;
        private string _cpu = "", _memory = "", _count = "";
        private ImageSource? _image;

        internal ProcessRow(ProcGroup g) { Group = g; Update(g); }

        public string Title => Group.Title;
        public string Detail
        {
            get
            {
                if (Group.Kind == ProcKind.Background && Group.Hint is { Length: > 1 } h) return "Ao encerrar: " + char.ToLower(h[0], Fmt.Culture) + h.Substring(1);
                return Group.Company.Length > 0 ? Group.Company : Group.Path ?? "Processo do sistema";
            }
        }
        public bool CanEnd => !Group.Protected;
        public bool Protected => Group.Protected;
        public bool NoIcon => Image == null;
        public bool Selected { get => _selected; set => Set(ref _selected, value); }
        public string Cpu { get => _cpu; private set { if (Set(ref _cpu, value)) Raise(nameof(CpuText)); } }
        /// <summary>Na janela compacta a CPU vai embaixo da memória e precisa dizer o que é.</summary>
        public string CpuText => "CPU " + _cpu;
        public string Memory { get => _memory; private set => Set(ref _memory, value); }
        public string CountText { get => _count; private set => Set(ref _count, value); }
        public ImageSource? Image { get => _image; set { if (Set(ref _image, value)) Raise(nameof(NoIcon)); } }
        internal double CpuValue; internal long MemoryValue;

        // ---------- conferência de processo estranho ----------
        private VtRow? _check;
        private string _verdict = "";
        /// <summary>O que a conferência achou deste programa. Vazio enquanto ela não rodou.</summary>
        public string Verdict { get => _verdict; private set { if (Set(ref _verdict, value)) foreach (var n in new[] { nameof(VerdictIcon), nameof(VerdictTone), nameof(HasVerdict), nameof(Flagged), nameof(VerdictTip) }) Raise(n); } }
        public string VerdictIcon => _check?.Glyph ?? "clock";
        public string VerdictTone => _check?.Tone ?? "None";
        public string VerdictTip => _check == null ? "" : _check.HasReason ? _check.Reason : _check.HasDetail ? _check.Detail : _check.Result;
        public bool HasVerdict => _verdict.Length > 0;
        /// <summary>Na janela compacta só aparece quando há algo a dizer.</summary>
        public bool Flagged => Controls.Layout.IsCompact && VerdictTone is "Attention" or "Critical";
        internal void Judge(VtProgram? p)
        {
            _check = p == null ? null : new VtRow(p);
            Verdict = p == null ? "" : p.State switch
            {
                VtState.Trusted => "Microsoft", VtState.Done when p.Report is { Known: true } r => r.Hits == 0 ? p.Level == Level.Ok ? "Nada encontrado" : "Estranho" : $"{r.Hits} de {r.Engines} acusam",
                VtState.Done => "Nunca enviado", _ => _check!.Result
            };
        }

        internal void Update(ProcGroup g)
        {
            Group = g;
            CpuValue = g.Cpu;
            MemoryValue = g.Memory;
            Cpu = CpuValue < 0.05 ? "0%" : CpuValue.ToString(CpuValue < 10 ? "0.0" : "0", Fmt.Culture) + "%";
            Memory = Fmt.Bytes(MemoryValue);
            CountText = g.Items.Count > 1 ? $"  ({g.Items.Count})" : "";
        }
    }

    public partial class ProcessesPage : PageBase
    {
        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
        private readonly ObservableCollection<ProcessRow> _rows = new();
        private readonly Dictionary<string, ProcessRow> _byKey = new(StringComparer.OrdinalIgnoreCase);
        private List<ProcGroup> _groups = new();
        private bool _reading;
        private string _sort = nameof(ByMemory);
        private Task _load = Task.CompletedTask;

        public ProcessesPage()
        {
            InitializeComponent();
            List.ItemsSource = _rows;
            // Na janela compacta, o nome curto deixa os dois botões na mesma linha.
            void Name() => ScanButton.Content = Controls.Layout.IsCompact ? "VirusTotal" : "Conferir no VirusTotal";
            Loaded += (_, _) => { Controls.Layout.Changed -= Name; Controls.Layout.Changed += Name; Name(); };
            Unloaded += (_, _) => Controls.Layout.Changed -= Name;
            TabBar.Changed += _ => { _rows.Clear(); Show(true); };
            TabBar.Select(0);
            _timer.Tick += (_, _) => _load = Refresh();
        }

        public override void OnShow(string? argument)
        {
            if (argument == "segundo") TabBar.Select(1);
            _timer.Start();
            _load = Refresh();
        }

        public override void OnHide() => _timer.Stop();
        internal override Task Ready() => _load;

        private async Task Refresh()
        {
            if (_reading) return;
            _reading = true;
            try
            {
                _groups = await Task.Run(() => ProcessService.Read());
                Show(false);
            }
            catch (Exception ex) { Log.Error("Listar processos", ex); }
            finally { _reading = false; }
        }

        private ProcKind Kind => TabBar.Selected switch { 1 => ProcKind.Background, 2 => ProcKind.Windows, _ => ProcKind.App };

        private void Show(bool reorder)
        {
            var text = Search.Text.Trim();
            var want = _groups.Where(g => g.Kind == Kind && (text.Length == 0 || g.Title.Has(text) || g.Items[0].Name.Has(text) || g.Company.Has(text))).ToList();
            var keys = new HashSet<string>(want.Select(g => g.Key), StringComparer.OrdinalIgnoreCase);
            for (int i = _rows.Count - 1; i >= 0; i--) if (!keys.Contains(_rows[i].Group.Key)) _rows.RemoveAt(i);
            foreach (var k in _byKey.Keys.Where(k => _groups.All(g => !g.Key.Same(k))).ToList()) _byKey.Remove(k);

            var present = new HashSet<ProcessRow>(_rows);
            var rows = want.Select(g =>
            {
                if (_byKey.TryGetValue(g.Key, out var r)) { r.Update(g); r.Judge(S.VirusTotal.Find(g.Path)); return r; }
                r = new ProcessRow(g);
                r.Judge(S.VirusTotal.Find(g.Path));
                r.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ProcessRow.Selected)) CountSelected(); };
                _byKey[g.Key] = r;
                LoadIcon(r);
                return r;
            }).ToList();

            var sorted = (_sort switch
            {
                nameof(ByName) => rows.OrderBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase),
                nameof(ByCpu) => rows.OrderByDescending(r => Math.Round(r.CpuValue, 1)).ThenByDescending(r => r.MemoryValue),
                _ => rows.OrderByDescending(r => r.MemoryValue).ThenBy(r => r.Title)
            }).ToList();
            // Com o mouse em cima da lista, as linhas não mudam de lugar: evita encerrar o programa errado.
            bool move = reorder || !List.IsMouseOver;
            for (int i = 0; i < sorted.Count; i++)
            {
                var r = sorted[i];
                if (!present.Contains(r)) { _rows.Insert(Math.Min(i, _rows.Count), r); continue; }
                if (!move) continue;
                var at = _rows.IndexOf(r);
                if (at != i && i < _rows.Count) _rows.Move(at, i);
            }

            TabBar.Rename(0, $"Aplicativos ({_groups.Count(g => g.Kind == ProcKind.App)})");
            TabBar.Rename(1, $"Segundo plano ({_groups.Count(g => g.Kind == ProcKind.Background)})");
            TabBar.Rename(2, $"Windows ({_groups.Count(g => g.Kind == ProcKind.Windows)})");
            Empty.Visibility = _rows.Count == 0 && _groups.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            CountSelected();
        }

        private static async void LoadIcon(ProcessRow r) => r.Image = await Task.Run(() => AppIcons.Get(r.Group.Path));

        private List<ProcessRow> Selected => _byKey.Values.Where(r => r.Selected && r.CanEnd).ToList();

        private void CountSelected()
        {
            var n = Selected.Count;
            EndButton.IsEnabled = n > 0;
            EndButton.Content = n == 0 ? "Encerrar selecionados" : $"Encerrar {Fmt.Count(n, "programa", "programas")}";
        }

        private void SearchChanged(object sender, TextChangedEventArgs e) { if (IsLoaded) Show(true); }

        private void ScanClick(object sender, RoutedEventArgs e) => Shell.Go("virustotal/conferir");

        private void SortClick(object sender, RoutedEventArgs e) { _sort = ((Button)sender).Name; Show(true); }

        private async void EndClick(object sender, RoutedEventArgs e) => await End(new List<ProcessRow> { (ProcessRow)((Button)sender).DataContext });
        private async void EndSelectedClick(object sender, RoutedEventArgs e) => await End(Selected);
        private async void ListKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Delete && List.SelectedItem is ProcessRow { CanEnd: true } r) await End(new List<ProcessRow> { r }); }

        private async Task End(List<ProcessRow> rows)
        {
            if (rows.Count == 0) return;
            var windows = rows.Where(r => r.Group.Items.Any(i => i.HasWindow)).ToList();
            if (windows.Count > 0)
            {
                var text = rows.Count == 1
                    ? "O programa recebe o pedido para fechar e pode perguntar se você quer salvar." + (rows[0].Group.Hint is { } h ? " " + h : "")
                    : string.Join(", ", rows.Select(r => r.Title)) + ". Cada um recebe o pedido para fechar e pode perguntar se você quer salvar.";
                if (!await Shell.Ask(rows.Count == 1 ? $"Encerrar {rows[0].Title}?" : $"Encerrar {rows.Count} programas?", text, "Encerrar", true)) return;
            }
            await Do(EndButton, async () =>
            {
                long before = rows.Sum(r => r.MemoryValue);
                var errors = await Task.Run(() => rows.SelectMany(r => ProcessService.End(r.Group, false).Select(m => (r, m))).ToList());
                foreach (var r in rows) r.Selected = false;
                await Refresh();
                var stuck = errors.Where(x => x.m.Contains("não fechou")).Select(x => x.r).ToList();
                if (stuck.Count > 0)
                {
                    if (await Shell.Ask($"{stuck[0].Title} não fechou", "Pode haver um documento aberto esperando você salvar. Encerrar à força perde o que não foi salvo.", "Encerrar à força", true, null, "Deixar aberto"))
                    {
                        errors = await Task.Run(() => stuck.SelectMany(r => ProcessService.End(r.Group, true).Select(m => (r, m))).ToList());
                        await Refresh();
                    }
                    else return;
                }
                if (errors.Count > 0) Warn(errors[0].m);
                else Toast($"{(rows.Count == 1 ? rows[0].Title + " encerrado" : rows.Count + " programas encerrados")}, {Fmt.Bytes(before)} de memória liberados.");
            });
        }

        private void MoreClick(object sender, RoutedEventArgs e)
        {
            var b = (Button)sender;
            var r = (ProcessRow)b.DataContext;
            var menu = new ContextMenu { PlacementTarget = b, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            void Add(string text, string? icon, Action run, bool on = true)
            {
                var i = new MenuItem { Header = text, IsEnabled = on };
                Ui.SetIcon(i, icon);
                i.Click += (_, _) => run();
                menu.Items.Add(i);
            }
            if (Controls.Layout.IsCompact && r.CanEnd) Add("Encerrar", "x-circle", async () => await End(new List<ProcessRow> { r }));
            if (r.Group.Path != null) Add("Abrir a pasta do programa", "folder-open", () => Runner.Reveal(r.Group.Path));
            if (r.Group.Path is { } file) Add("Ver no VirusTotal", "scan", async () => await Do(null, async () => Runner.TryOpen("https://www.virustotal.com/gui/file/" + await Task.Run(() => FileHash.Sha256(file)))));
            Add("O que é isto? (pesquisar na web)", "question", () => Runner.TryOpen("https://www.google.com/search?q=" + Uri.EscapeDataString($"o que é {r.Group.Items[0].Name}.exe no Windows")));
            if (r.CanEnd)
            {
                if (S.Windows.Build >= 16299) Add("Modo de eficiência", "leaf", () => Tell(ProcessService.SetEfficiency(r.Group, true), $"{r.Title} agora gasta menos CPU e energia."));
                Add("Prioridade alta", "arrow-up", () => Tell(ProcessService.SetPriority(r.Group, ProcessService.Priority.High), $"Prioridade alta para {r.Title} até ele fechar."));
                Add("Prioridade normal", "minus", () => { ProcessService.SetEfficiency(r.Group, false); Tell(ProcessService.SetPriority(r.Group, ProcessService.Priority.Normal), $"Prioridade normal para {r.Title}."); });
                var name = r.Group.Items[0].Name;
                bool kept = Settings.BoostIgnore.Contains(name, StringComparer.OrdinalIgnoreCase);
                Add(kept ? "Voltar a otimizar este programa" : "Nunca otimizar este programa", kept ? "lightning" : "push-pin", () =>
                {
                    if (kept) Settings.BoostIgnore.RemoveAll(x => x.Same(name)); else Settings.BoostIgnore.Add(name);
                    Settings.Save();
                    Toast(kept ? $"{r.Title} volta a entrar na otimização." : $"A otimização não vai mais tocar em {r.Title}.");
                });
            }
            menu.IsOpen = true;

            void Tell(int ok, string text) { if (ok > 0) Toast(text); else Warn(Elevation.IsAdmin ? "O Windows não deixou mudar este programa." : "Este programa só pode ser mudado com o Compuword Optimizer aberto como administrador."); }
        }
    }
}
