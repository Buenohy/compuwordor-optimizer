using System;
using System.Collections.Generic;
using System.IO;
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
    public sealed class FolderRow
    {
        internal FolderNode Node = null!;
        public string Name => Node.Name;
        public string Size => Fmt.Bytes(Node.Bytes);
        public double Share { get; internal set; }
        public bool HasChildren => Node.Children.Count > 0;
        public string Glyph => HasChildren ? "folder" : "folder-simple";
    }

    public partial class StoragePage : PageBase
    {
        private List<VolumeInfo> _volumes = new();
        private readonly Dictionary<string, DiskScanResult> _scans = new(StringComparer.OrdinalIgnoreCase);
        private CancellationTokenSource? _cts;
        private FolderNode? _folder;
        private bool _filling;
        private List<FileRow> _downloads = new();
        private Task _load = Task.CompletedTask;

        private static readonly long[] BigSizes = { 100L << 20, 500L << 20, 1L << 30, 5L << 30 };
        private static readonly int[] DownDays = { 0, 30, 182, 365 };

        public StoragePage()
        {
            InitializeComponent();
            _filling = true;
            foreach (var box in new[] { BigKind, DownKind })
            {
                box.Items.Add("Todos os tipos");
                foreach (FileKind k in Enum.GetValues(typeof(FileKind))) box.Items.Add(DiskScanner.KindName(k));
                box.SelectedIndex = 0;
            }
            _filling = false;
            TabBar.Changed += ShowTab;
            TitleFromTabs(Head, TabBar);
            BigList.Trashed += Forget;
            DownList.Trashed += Forget;
            TabBar.Select(0);
        }

        public override void OnShow(string? argument)
        {
            var tab = argument switch { "geral" => 0, "grandes" => 1, "duplicados" => 2, "downloads" => 3, _ => -1 };
            if (tab >= 0) TabBar.Select(tab);
            _load = LoadVolumes();
        }

        internal override Task Ready() => _load;

        private VolumeInfo? Current => Drives.SelectedIndex >= 0 && Drives.SelectedIndex < _volumes.Count ? _volumes[Drives.SelectedIndex] : null;
        private DiskScanResult? Scan => Current is { } v && _scans.TryGetValue(v.Root, out var r) ? r : null;

        private async Task LoadVolumes()
        {
            var keep = Current?.Root;
            _volumes = await Task.Run(() => DiskInfo.Volumes());
            _filling = true;
            Drives.Items.Clear();
            foreach (var v in _volumes) Drives.Items.Add(v.Title);
            Drives.SelectedIndex = Math.Max(0, _volumes.FindIndex(v => v.Root.Same(keep)));
            _filling = false;
            ShowDrive(false);
            var disks = await Task.Run(() => DiskInfo.Physical());
            ShowDisks(disks);
        }

        private void ShowTab(int i)
        {
            OverviewTab.Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed;
            BigTab.Visibility = i == 1 ? Visibility.Visible : Visibility.Collapsed;
            DuplicatesTab.Visibility = i == 2 ? Visibility.Visible : Visibility.Collapsed;
            DownloadsTab.Visibility = i == 3 ? Visibility.Visible : Visibility.Collapsed;
            // A unidade e o botão Analisar só servem para as duas primeiras abas.
            Drives.Visibility = ScanButton.Visibility = i <= 1 ? Visibility.Visible : Controls.Layout.IsCompact ? Visibility.Collapsed : Visibility.Hidden;
            if (i == 1) ShowBig();
            if (i == 3) _load = LoadDownloads();
        }

        // ---------- visão geral ----------

        private void ShowDrive(bool sweep)
        {
            var v = Current;
            if (v == null) return;
            DriveTitle.Text = v.Title;
            DriveSpace.Text = $"{Fmt.Bytes(v.Free)} livres de {Fmt.Bytes(v.Total)}";
            var slices = new List<BlockSlice>();
            var scan = Scan;
            if (scan == null) slices.Add(new BlockSlice("Em uso", Fmt.Bytes(v.Used), v.Used, "Block1"));
            else
            {
                long known = 0;
                foreach (var (area, brush) in new[] { (DiskArea.Windows, "Block1"), (DiskArea.Programs, "Block2"), (DiskArea.AppData, "Block3"), (DiskArea.Personal, "Block4") })
                {
                    var b = scan.ByArea[area];
                    known += b;
                    if (b > 0) slices.Add(new BlockSlice(DiskScanner.AreaName(area), Fmt.Bytes(b), b, brush));
                }
                // O que a análise não consegue ler (pastas protegidas, cópias de sombra) entra em "Outros".
                var other = Math.Max(0, v.Used - known);
                if (other > 0) slices.Add(new BlockSlice("Outras pastas e sistema", Fmt.Bytes(other), other, "Block5"));
            }
            slices.Add(new BlockSlice("Livre", Fmt.Bytes(v.Free), v.Free, "BlockEmpty", true));
            Map.Show(slices, sweep);
            HomePage.FillLegend(Legend, slices, this);
            OpenFolder(scan?.Tree);
        }

        private void OpenFolder(FolderNode? node)
        {
            _folder = node;
            FolderBox.Visibility = node == null ? Visibility.Collapsed : Visibility.Visible;
            if (node == null) return;
            FolderTitle.Text = node.Parent == null ? "Maiores pastas em " + node.Path : node.Path;
            UpButton.Visibility = node.Parent == null ? Visibility.Collapsed : Visibility.Visible;
            var kids = node.Children.Take(14).ToList();
            var top = kids.Count > 0 ? Math.Max(1, kids[0].Bytes) : 1;
            Folders.ItemsSource = kids.Select(k => new FolderRow { Node = k, Share = (double)k.Bytes / top }).ToList();
        }

        private void FolderClick(object sender, RoutedEventArgs e)
        {
            var r = (FolderRow)((Button)sender).DataContext;
            if (r.HasChildren) OpenFolder(r.Node); else Runner.TryOpen("explorer.exe", "\"" + r.Node.Path + "\"");
        }

        private void UpClick(object sender, RoutedEventArgs e) { if (_folder?.Parent != null) OpenFolder(_folder.Parent); }

        private void DriveChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_filling) return;
            ShowDrive(false);
            if (TabBar.Selected == 1) ShowBig();
        }

        private void ShowDisks(List<PhysicalDisk> disks)
        {
            DiskList.Children.Clear();
            if (disks.Count == 0)
            {
                DiskList.Children.Add(new Row { Title = "O Windows não informou os discos deste PC", Icon = "hard-drive", Last = true });
                return;
            }
            for (int i = 0; i < disks.Count; i++)
            {
                var d = disks[i];
                var level = d.Health switch { 0 => Level.Ok, 1 => Level.Attention, 2 => Level.Critical, _ => Level.Unknown };
                var facts = new List<string> { d.Media, Fmt.Bytes(d.Size) };
                if (d.Temperature is { } t) facts.Add(t + " °C");
                if (d.WearPercent is { } w) facts.Add(w + "% da vida útil usada");
                if (d.Hours is { } h) facts.Add(Fmt.Count(h, "hora ligado", "horas ligado"));
                var row = new Row
                {
                    Title = d.Name, Description = string.Join(", ", facts), Icon = CheckStrip.IconOf(level), Last = i == disks.Count - 1,
                    Content = new TextBlock { Style = (Style)FindResource("Muted"), Text = d.Health switch { 0 => "Saudável", 1 => "Atenção", 2 => "Com defeito: copie seus arquivos", _ => "Sem informação" } }
                };
                row.SetResourceReference(Row.IconBrushProperty, CheckStrip.BrushOf(level));
                DiskList.Children.Add(row);
            }
        }

        // ---------- análise ----------

        private async void ScanClick(object sender, RoutedEventArgs e)
        {
            var v = Current;
            if (v == null) return;
            await Do(ScanButton, async () =>
            {
                var ct = Tasks.Restart(ref _cts);
                bool wasBig = TabBar.Selected == 1;
                if (wasBig) TabBar.Select(0);
                ScanBox.Visibility = Visibility.Visible;
                ScanProgress.Value = 0;
                try
                {
                    var progress = new Progress<(long Files, long Bytes, string Where)>(p =>
                    {
                        ScanProgress.Value = v.Used > 0 ? Math.Min(0.99, (double)p.Bytes / v.Used) : null;
                        ScanText.Text = $"{Fmt.Count(p.Files, "arquivo", "arquivos")}, {Fmt.Bytes(p.Bytes)}. Lendo {p.Where}";
                    });
                    var r = await DiskScanner.Scan(v.Root, progress, ct);
                    _scans[v.Root] = r;
                    if (Current == v) ShowDrive(true);
                    if (wasBig) TabBar.Select(1);
                    Toast($"{Fmt.Count(r.Files, "arquivo analisado", "arquivos analisados")} em {Fmt.Duration(r.Took)}.");
                }
                finally { ScanBox.Visibility = Visibility.Collapsed; }
            });
        }

        private void StopClick(object sender, RoutedEventArgs e) => _cts?.Cancel();

        /// <summary>Depois de apagar, tira os arquivos das outras listas também.</summary>
        private void Forget(IReadOnlyCollection<string> gone)
        {
            var set = new HashSet<string>(gone, StringComparer.OrdinalIgnoreCase);
            foreach (var s in _scans.Values) s.Big.RemoveAll(f => set.Contains(f.Path));
            _downloads.RemoveAll(r => set.Contains(r.Path));
        }

        // ---------- arquivos grandes ----------

        private void BigFilterChanged(object sender, RoutedEventArgs e) { if (!_filling && IsInitialized) ShowBig(); }

        private void ShowBig()
        {
            var scan = Scan;
            BigEmpty.Visibility = scan == null ? Visibility.Visible : Visibility.Collapsed;
            if (scan == null) return;
            var min = BigSizes[Math.Max(0, BigSize.SelectedIndex)];
            var rows = scan.Big.Where(f => f.Size >= min && !DiskScanner.IsSystemFile(f.Path)).Select(f => new FileRow(f));
            if (BigPrograms.IsChecked != true) rows = rows.Where(r => !r.Locked);
            if (BigKind.SelectedIndex > 0) rows = rows.Where(r => (int)r.FileKind == BigKind.SelectedIndex - 1);
            BigList.Show(rows, "Nenhum arquivo desse tamanho", "Diminua o tamanho mínimo ou escolha outro tipo.");
        }

        // ---------- downloads ----------

        private static string DownloadsPath => Native.KnownFolder(Native.DownloadsFolder) ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

        private async Task LoadDownloads()
        {
            var path = DownloadsPath;
            _downloads = await Task.Run(() =>
            {
                var list = new List<FileRow>();
                if (!Directory.Exists(path)) return list;
                var dirs = new List<string>();
                FileWalker.List(path, f => { if ((f.Attributes & FileAttributes.System) == 0 && !Path.GetFileName(f.Path).Same("desktop.ini")) list.Add(new FileRow(f)); }, dirs.Add);
                foreach (var d in dirs)
                {
                    long size = 0; var last = DateTime.MinValue;
                    foreach (var f in FileWalker.Files(d)) { size += f.Size; if (f.Modified > last) last = f.Modified; }
                    if (last == DateTime.MinValue) last = Directory.GetLastWriteTime(d);
                    list.Add(new FileRow(new FileEntry(d, size, last, last, FileAttributes.Directory), true));
                }
                return list;
            });
            ShowDownloads();
        }

        private void DownFilterChanged(object sender, SelectionChangedEventArgs e) { if (!_filling && IsInitialized) ShowDownloads(); }

        private void ShowDownloads()
        {
            var limit = DateTime.Now.AddDays(-DownDays[Math.Max(0, DownAge.SelectedIndex)]);
            var rows = _downloads.Where(r => r.File.Modified <= limit || DownAge.SelectedIndex <= 0);
            if (DownKind.SelectedIndex > 0) rows = rows.Where(r => !r.IsFolder && (int)r.FileKind == DownKind.SelectedIndex - 1);
            DownList.Show(rows, _downloads.Count == 0 ? "A pasta Downloads está vazia" : "Nada com esses filtros", _downloads.Count == 0 ? "O que você baixar aparece aqui." : "Escolha outra data ou outro tipo.");
        }

        private void OpenDownloads(object sender, RoutedEventArgs e) => Runner.TryOpen("explorer.exe", "\"" + DownloadsPath + "\"");
    }
}
