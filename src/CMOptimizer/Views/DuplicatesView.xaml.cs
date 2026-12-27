using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using CMOptimizer.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views
{
    public sealed class DuplicateRow : Observable
    {
        internal DuplicateGroup Group = null!;
        internal FileEntry File;
        internal List<DuplicateRow> Siblings = null!;
        internal Action? Changed;
        private bool _selected;

        public bool IsHeader { get; internal set; }
        public bool IsFile => !IsHeader;
        public string Name => $"{System.IO.Path.GetFileName(Group.Files[0].Path)} ({Group.Files.Count} iguais)";
        public string Size => Fmt.Bytes(Group.Size) + " cada";
        public string Glyph => FileRow.GlyphOf(DiskScanner.KindOf(Group.Files[0].Path));
        public string Path => File.Path;
        public string Date => File.Modified.ToString("dd/MM/yyyy", Fmt.Culture);
        public bool Kept => IsFile && !_selected;

        public bool Selected
        {
            get => _selected;
            set
            {
                // Trava: a última cópia que resta nunca pode ser marcada.
                if (value && Siblings.Count(s => !s._selected && s != this) == 0)
                {
                    Raise(nameof(Selected));
                    App.Current.Shell?.Toast("Pelo menos uma cópia precisa ficar.", "info.fill", "Info");
                    return;
                }
                if (Set(ref _selected, value)) { Raise(nameof(Kept)); Changed?.Invoke(); }
            }
        }

        internal void Mark(bool on) { if (_selected != on) { _selected = on; Raise(nameof(Selected)); Raise(nameof(Kept)); } }
    }

    public partial class DuplicatesView : UserControl
    {
        private static readonly long[] Sizes = { 100L << 10, 1L << 20, 10L << 20, 100L << 20 };
        private readonly List<CheckBox> _folders = new();
        private List<DuplicateRow> _rows = new();
        private CancellationTokenSource? _cts;

        public DuplicatesView()
        {
            InitializeComponent();
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            Add("Downloads", Native.KnownFolder(Native.DownloadsFolder) ?? System.IO.Path.Combine(profile, "Downloads"), true);
            Add("Documentos", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), true);
            Add("Imagens", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), true);
            Add("Vídeos", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), true);
            Add("Músicas", Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), true);
            Add("Área de Trabalho", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), true);
            var more = new Button { Content = "Outra pasta", Style = (Style)FindResource("Quiet"), Height = 28, Margin = new Thickness(-4, 0, 0, 0) };
            Ui.SetIcon(more, "plus");
            more.Click += (_, _) => PickFolder();
            Folders.Children.Add(more);
        }

        private void Add(string name, string path, bool on)
        {
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return;
            var c = new CheckBox { Content = name, Tag = path, IsChecked = on, ToolTip = path, Margin = new Thickness(0, 5, 18, 5) };
            _folders.Add(c);
            Folders.Children.Insert(Math.Max(0, _folders.Count - 1), c);
        }

        private void PickFolder()
        {
            using var d = new System.Windows.Forms.FolderBrowserDialog { Description = "Escolha a pasta para procurar arquivos repetidos", ShowNewFolderButton = false };
            if (d.ShowDialog() == System.Windows.Forms.DialogResult.OK) Add(System.IO.Path.GetFileName(d.SelectedPath.TrimEnd('\\')).Or(d.SelectedPath), d.SelectedPath, true);
        }

        private async void FindClick(object sender, RoutedEventArgs e)
        {
            var folders = _folders.Where(f => f.IsChecked == true).Select(f => (string)f.Tag).ToList();
            if (folders.Count == 0) { App.Current.Shell?.Toast("Marque pelo menos uma pasta.", "info.fill", "Info"); return; }
            var ct = Tasks.Restart(ref _cts);
            FindButton.IsEnabled = false;
            Busy.Visibility = Visibility.Visible;
            Progress.Value = null;
            BusyText.Text = "Listando arquivos";
            try
            {
                var progress = new Progress<DuplicateProgress>(p =>
                {
                    Progress.Value = p.Total > 0 ? (double)p.Done / p.Total : null;
                    BusyText.Text = p.Total > 0 ? $"{p.Step}: {Fmt.Bytes(p.Done)} de {Fmt.Bytes(p.Total)}" : $"{p.Step}: {Fmt.Number(p.Done)}";
                });
                var groups = await DuplicateFinder.Find(folders, Sizes[MinSize.SelectedIndex], progress, ct);
                Show(groups);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Log.Error("Duplicados", ex); App.Current.Shell?.Toast("A busca parou: " + ex.Message, "warning.fill", "Attention"); }
            finally { FindButton.IsEnabled = true; Busy.Visibility = Visibility.Collapsed; }
        }

        private void StopClick(object sender, RoutedEventArgs e) => _cts?.Cancel();

        private void Show(List<DuplicateGroup> groups)
        {
            _rows = new List<DuplicateRow>();
            foreach (var g in groups)
            {
                var files = g.Files.Select(f => new DuplicateRow { Group = g, File = f, Changed = Count }).ToList();
                foreach (var f in files) f.Siblings = files;
                _rows.Add(new DuplicateRow { Group = g, IsHeader = true, Siblings = files });
                _rows.AddRange(files);
            }
            List.ItemsSource = _rows;
            Empty.Visibility = groups.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Empty.Icon = "check-circle";
            Empty.Title = "Nenhum arquivo repetido";
            Empty.Description = "Não há cópias iguais nessas pastas com o tamanho escolhido.";
            OldestButton.IsEnabled = NewestButton.IsEnabled = groups.Count > 0;
            Keep(files => files.OrderBy(f => f.File.Created).ThenBy(f => f.Path.Length).First());
        }

        private void OldestClick(object sender, RoutedEventArgs e) => Keep(files => files.OrderBy(f => f.File.Created).ThenBy(f => f.Path.Length).First());
        private void NewestClick(object sender, RoutedEventArgs e) => Keep(files => files.OrderByDescending(f => f.File.Created).First());

        private void Keep(Func<List<DuplicateRow>, DuplicateRow> choose)
        {
            foreach (var h in _rows.Where(r => r.IsHeader))
            {
                if (h.Siblings.Count == 0) continue;
                var keep = choose(h.Siblings);
                foreach (var f in h.Siblings) f.Mark(f != keep);
            }
            Count();
        }

        private List<DuplicateRow> Chosen => _rows.Where(r => r.IsFile && r.Selected).ToList();

        private void Count()
        {
            var c = Chosen;
            TrashButton.IsEnabled = c.Count > 0;
            Status.Text = _rows.Count == 0 ? "" : $"{Fmt.Count(_rows.Count(r => r.IsHeader), "arquivo repetido", "arquivos repetidos")}, {Fmt.Count(c.Count, "cópia marcada", "cópias marcadas")} ({Fmt.Bytes(c.Sum(r => r.Group.Size))})";
        }

        private void RevealClick(object sender, RoutedEventArgs e) => Runner.Reveal(((DuplicateRow)((Button)sender).DataContext).Path);

        private async void TrashClick(object sender, RoutedEventArgs e)
        {
            var c = Chosen;
            // Última conferência: em cada grupo, a cópia que fica precisa existir de verdade no disco.
            var unsafeGroups = c.Select(r => r.Siblings).Distinct().Where(s => !s.Any(f => !f.Selected && File.Exists(f.Path))).ToList();
            if (unsafeGroups.Count > 0)
            {
                foreach (var s in unsafeGroups) foreach (var f in s) f.Mark(false);
                Count();
                App.Current.Shell?.Toast("Algumas cópias que ficariam não existem mais. Desmarquei esses grupos; confira e tente de novo.", "warning.fill", "Attention");
                return;
            }
            var gone = new HashSet<string>(await FileList.Trash(c.Select(r => r.Path).ToList(), c.Sum(r => r.Group.Size), this), StringComparer.OrdinalIgnoreCase);
            if (gone.Count == 0) return;
            foreach (var h in _rows.Where(r => r.IsHeader)) { h.Siblings.RemoveAll(f => gone.Contains(f.Path)); h.Group.Files = h.Siblings.Select(s => s.File).ToList(); }
            _rows = _rows.Where(r => r.Siblings.Count > 1).ToList();
            List.ItemsSource = _rows;
            Empty.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Count();
        }
    }
}
