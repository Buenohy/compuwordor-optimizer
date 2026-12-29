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
    public sealed class BigRow { public string Path { get; set; } = ""; public string Size { get; set; } = ""; }

    public sealed class CleanRow : Observable
    {
        internal readonly CleanTarget Target;
        private bool _selected, _open;

        internal CleanRow(CleanTarget t, bool selected) { Target = t; _selected = selected; }

        public string Name => Target.Name;
        public string Note => Target.Note;
        public bool Admin => Target.NeedsAdmin && !Elevation.IsAdmin;
        public bool Last { get; set; }
        public bool Possible => Target.BlockedReason == null && !Target.InUse;
        public bool Selected { get => _selected; set { if (Set(ref _selected, value)) Picked?.Invoke(this); } }
        public bool HasBlock => Block != null;
        public string? Block => Target.BlockedReason ?? (Target.InUse ? "Aberto agora: feche para limpar" : null);
        public string Size => !Target.Scanned ? "..." : Target.Bytes == 0 ? (Target.NeedsAdmin && !Elevation.IsAdmin ? "Sem acesso" : "Limpo") : Fmt.Bytes(Target.Bytes);
        /// <summary>Nada para apagar: a linha fica apagada para o olho ir no que importa.</summary>
        public double Strength => Target.Scanned && Target.Bytes == 0 && !HasBlock && !Admin ? .5 : 1;
        public bool HasFiles => Target.Biggest.Count > 0;
        public bool Open { get => _open; set { if (Set(ref _open, value)) Raise(nameof(Caret)); } }
        public string Caret => _open ? "caret-down" : "caret-right";
        public string CountText => Fmt.Count(Target.Files, "arquivo", "arquivos") + (Target.Files > Target.Biggest.Count ? ". Os maiores:" : ":");
        public List<BigRow> Biggest => Target.Biggest.Select(f => new BigRow { Path = f.Path, Size = Fmt.Bytes(f.Size) }).ToList();
        internal event Action<CleanRow>? Picked;
        internal void Refresh() { foreach (var n in new[] { nameof(Size), nameof(HasFiles), nameof(Block), nameof(HasBlock), nameof(Possible), nameof(Biggest), nameof(CountText), nameof(Strength) }) Raise(n); }
    }

    public sealed class CleanGroup : Observable
    {
        public string Title { get; internal set; } = "";
        public List<CleanRow> Items { get; internal set; } = new();
        public string Total => Items.Sum(i => i.Target.Bytes) is var b && b > 0 ? Fmt.Bytes(b) : "";
        public bool? All
        {
            get { var on = Items.Count(i => i.Selected); return on == 0 ? false : on == Items.Count ? true : null; }
            set { }
        }
        internal void Refresh() { Raise(nameof(Total)); Raise(nameof(All)); }
    }

    public partial class CleanupPage : PageBase
    {
        private List<CleanGroup> _groups = new();
        private CancellationTokenSource? _cts;
        private bool _cleaning;
        private Task _load = Task.CompletedTask;

        public CleanupPage() => InitializeComponent();

        public override void OnShow(string? argument) { if (!_cleaning) _load = Scan(); }
        public override void OnHide() { if (!_cleaning) _cts?.Cancel(); }
        internal override Task Ready() => _load;

        private IEnumerable<CleanRow> Rows => _groups.SelectMany(g => g.Items);
        /// <summary>O que dá para apagar agora, com o acesso que o app tem.</summary>
        private List<CleanRow> Chosen => Rows.Where(r => r.Selected && r.Possible && !r.Admin && r.Target.Bytes > 0).ToList();
        /// <summary>Marcados que só um administrador limpa; o tamanho deles pode nem estar visível.</summary>
        private bool WantsAdmin => Rows.Any(r => r.Selected && r.Possible && r.Admin);

        private async Task Scan()
        {
            var ct = Tasks.Restart(ref _cts);
            ScanButton.IsEnabled = false;
            var open = new HashSet<string>(Rows.Where(r => r.Open).Select(r => r.Target.Id));
            try
            {
                var targets = await Task.Run(() => CleanCatalog.Build(), ct);
                _groups = targets.GroupBy(t => t.Group).Select(g => new CleanGroup
                {
                    Title = g.Key,
                    Items = g.Select(t => new CleanRow(t, Settings.CleanSelection.TryGetValue(t.Id, out var on) ? on : t.Default) { Open = open.Contains(t.Id) }).ToList()
                }).ToList();
                foreach (var g in _groups)
                {
                    g.Items[g.Items.Count - 1].Last = true;
                    foreach (var r in g.Items) r.Picked += Picked;
                }
                Groups.ItemsSource = _groups;
                UpdateButton();
                // Quatro medições por vez: rápido em SSD sem engasgar um HD.
                using var gate = new SemaphoreSlim(4);
                await Task.WhenAll(Rows.ToList().Select(async r =>
                {
                    await gate.WaitAsync(ct);
                    try { await Task.Run(() => Cleaner.Scan(r.Target, ct), ct); } finally { gate.Release(); }
                    r.Refresh();
                    foreach (var g in _groups) g.Refresh();
                    UpdateButton();
                }));
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Log.Error("Medir limpeza", ex); Warn("Não deu para medir tudo: " + ex.Message); }
            finally { ScanButton.IsEnabled = true; }
        }

        private void Picked(CleanRow r)
        {
            Settings.CleanSelection[r.Target.Id] = r.Selected;
            Settings.Save();
            foreach (var g in _groups) g.Refresh();
            UpdateButton();
        }

        private void GroupClick(object sender, RoutedEventArgs e)
        {
            var g = (CleanGroup)((CheckBox)sender).DataContext;
            bool on = g.Items.Any(i => !i.Selected);
            foreach (var i in g.Items) i.Selected = on;
            g.Refresh();
            ((CheckBox)sender).GetBindingExpression(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty)?.UpdateTarget();
        }

        private void UpdateButton()
        {
            var total = Chosen.Sum(r => r.Target.Bytes);
            CleanButton.IsEnabled = (total > 0 || WantsAdmin) && !_cleaning;
            CleanButton.Content = total > 0 ? "Limpar " + Fmt.Bytes(total) : "Limpar";
        }

        private void DetailClick(object sender, RoutedEventArgs e) { var r = (CleanRow)((Button)sender).DataContext; r.Open = !r.Open; }
        private async void ScanClick(object sender, RoutedEventArgs e) => await (_load = Scan());

        private async void CleanClick(object sender, RoutedEventArgs e)
        {
            var chosen = Chosen;
            if (WantsAdmin)
            {
                if (chosen.Count == 0) { await NeedAdmin("Limpar os arquivos do Windows", "limpeza"); return; }
                if (await Shell.Ask("Parte da limpeza precisa de administrador", $"Sem ser administrador dá para limpar {Fmt.Bytes(chosen.Sum(r => r.Target.Bytes))}. Reabrindo como administrador, os itens com o escudo entram também.", "Reabrir como administrador", false, null, "Limpar só o que dá"))
                {
                    if (!Elevation.RestartAsAdmin("--pagina limpeza")) Toast("O Compuword Optimizer continua no modo comum.", "info.fill", "Info");
                    else App.Current.Quit();
                    return;
                }
            }
            if (chosen.Any(r => r.Target.IsRecycleBin) && !await Shell.Ask("Esvaziar também a Lixeira?", $"São {Fmt.Bytes(chosen.First(r => r.Target.IsRecycleBin).Target.Bytes)} que não dá para recuperar depois.", "Limpar e esvaziar", true)) return;

            await Do(CleanButton, async () =>
            {
                _cleaning = true;
                ScanButton.IsEnabled = false;
                ProgressBox.Visibility = Visibility.Visible;
                var total = new CleanOutcome();
                long all = Math.Max(1, chosen.Sum(r => r.Target.Bytes)), done = 0;
                try
                {
                    foreach (var r in chosen)
                    {
                        ProgressText.Text = "Limpando: " + r.Name;
                        var o = await Task.Run(() => Cleaner.Clean(r.Target, freed => Dispatcher.BeginInvoke(new Action(() => Progress.Value = (double)(done + freed) / all)), CancellationToken.None));
                        total.Add(o);
                        done += r.Target.Bytes;
                        Progress.Value = (double)done / all;
                    }
                }
                finally { _cleaning = false; ProgressBox.Visibility = Visibility.Collapsed; Progress.Value = 0; ScanButton.IsEnabled = true; }
                Settings.TotalFreed += total.Freed;
                Settings.Save();
                FirstSteps.Done("limpeza");
                Toast($"{Fmt.Bytes(total.Freed)} liberados." + (total.Skipped > 0 ? $" {Fmt.Count(total.Skipped, "arquivo em uso ficou", "arquivos em uso ficaram")}." : ""));
                await Scan();
            });
            UpdateButton();
        }
    }
}
