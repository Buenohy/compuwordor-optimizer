using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using CMOptimizer.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views
{
    public sealed class FileRow : Observable
    {
        internal readonly FileEntry File;
        internal readonly FileKind FileKind;
        private bool _selected;

        internal FileRow(FileEntry f, bool isFolder = false)
        {
            File = f;
            IsFolder = isFolder;
            FileKind = isFolder ? FileKind.Other : DiskScanner.KindOf(f.Path);
            Locked = !isFolder && DiskScanner.IsProgramFile(f.Path);
        }

        public bool IsFolder { get; }
        public string Path => File.Path;
        public string Name => System.IO.Path.GetFileName(File.Path);
        public string Detail => Locked ? "Parte de um programa: desinstale o programa em vez de apagar o arquivo" : System.IO.Path.GetDirectoryName(File.Path) ?? "";
        public string Kind => IsFolder ? "Pasta" : DiskScanner.KindName(FileKind);
        public string Date => Fmt.Age(File.Modified);
        public string FullDate => File.Modified.ToString("dd/MM/yyyy HH:mm", Fmt.Culture);
        public string Size => Fmt.Bytes(File.Size);
        public bool Locked { get; }
        public bool CanSelect => !Locked;
        public bool Selected { get => _selected; set => Set(ref _selected, value); }
        public string Glyph => GlyphOf(FileKind, IsFolder);

        internal static string GlyphOf(FileKind k, bool folder = false) => folder ? "folder" : k switch
        {
            FileKind.Video => "film-strip", FileKind.Image => "image", FileKind.Audio => "music-note", FileKind.Document => "file-text",
            FileKind.Archive => "file-zip", FileKind.Installer => "package", FileKind.DiskImage => "disc", FileKind.Game => "game-controller", _ => "file"
        };
    }

    /// <summary>Lista de arquivos com seleção, ordenação e envio para a Lixeira.</summary>
    public partial class FileList : UserControl
    {
        private List<FileRow> _all = new();
        private string _sort = nameof(BySize);

        /// <summary>Arquivos que acabaram de ir para a Lixeira.</summary>
        public event Action<IReadOnlyCollection<string>>? Trashed;

        public FileList() => InitializeComponent();

        public void Show(IEnumerable<FileRow> rows, string emptyTitle, string emptyText)
        {
            foreach (var r in _all) r.PropertyChanged -= RowChanged;
            _all = rows.ToList();
            foreach (var r in _all) r.PropertyChanged += RowChanged;
            Empty.Title = emptyTitle;
            Empty.Description = emptyText;
            Empty.Visibility = _all.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Sort();
            Count();
        }

        private void Sort()
        {
            List.ItemsSource = (_sort switch
            {
                nameof(ByName) => _all.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase),
                nameof(ByKind) => _all.OrderBy(r => r.Kind).ThenByDescending(r => r.File.Size),
                nameof(ByDate) => _all.OrderBy(r => r.File.Modified),
                _ => _all.OrderByDescending(r => r.File.Size)
            }).ToList();
        }

        private void SortClick(object sender, RoutedEventArgs e) { _sort = ((Button)sender).Name; Sort(); }
        private void RowChanged(object? s, System.ComponentModel.PropertyChangedEventArgs e) => Count();

        private List<FileRow> Chosen => _all.Where(r => r.Selected && r.CanSelect).ToList();

        private void Count()
        {
            var c = Chosen;
            Status.Text = c.Count == 0 ? Fmt.Count(_all.Count, "arquivo", "arquivos") + ", " + Fmt.Bytes(_all.Sum(r => r.File.Size))
                : Fmt.Count(c.Count, "selecionado", "selecionados") + ", " + Fmt.Bytes(c.Sum(r => r.File.Size));
            TrashButton.IsEnabled = c.Count > 0;
        }

        private void OpenClick(object sender, RoutedEventArgs e) { if (List.SelectedItem is FileRow r) Runner.TryOpen(r.Path); }
        private void ListDoubleClick(object sender, MouseButtonEventArgs e) { if (List.SelectedItem is FileRow r) Runner.Reveal(r.Path); }

        private void ListKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Space && List.SelectedItem is FileRow { CanSelect: true } r) { r.Selected = !r.Selected; e.Handled = true; }
        }

        private void RevealClick(object sender, RoutedEventArgs e)
        {
            var r = List.SelectedItem as FileRow ?? Chosen.FirstOrDefault();
            if (r != null) Runner.Reveal(r.Path);
            else App.Current.Shell?.Toast("Clique num arquivo da lista primeiro.", "info.fill", "Info");
        }

        private async void TrashClick(object sender, RoutedEventArgs e)
        {
            var c = Chosen;
            var gone = await Trash(c.Select(r => r.Path).ToList(), c.Sum(r => r.File.Size), this);
            if (gone.Count == 0) return;
            var set = new HashSet<string>(gone, StringComparer.OrdinalIgnoreCase);
            foreach (var r in _all.Where(r => set.Contains(r.Path))) r.PropertyChanged -= RowChanged;
            _all.RemoveAll(r => set.Contains(r.Path));
            Sort();
            Count();
            Trashed?.Invoke(gone);
        }

        /// <summary>Confirma, manda para a Lixeira e conta o resultado. Devolve o que saiu do lugar.</summary>
        internal static async Task<List<string>> Trash(List<string> paths, long bytes, FrameworkElement owner)
        {
            var shell = App.Current.Shell!;
            var what = paths.Count == 1 ? Path.GetFileName(paths[0]) : Fmt.Count(paths.Count, "arquivo", "arquivos");
            if (!await shell.Ask($"Mandar {what} para a Lixeira?", $"São {Fmt.Bytes(bytes)}. Dá para recuperar pela Lixeira enquanto você não esvaziar; o espaço só é liberado quando ela for esvaziada.", "Mandar para a Lixeira"))
                return new List<string>();
            var hwnd = new WindowInteropHelper(shell).Handle;
            var left = await Sta.Run(() => RecycleBin.Send(paths, hwnd));
            var set = new HashSet<string>(left, StringComparer.OrdinalIgnoreCase);
            var gone = paths.Where(p => !set.Contains(p)).ToList();
            Log.Info($"Lixeira: {gone.Count} de {paths.Count} enviados");
            if (left.Count > 0) shell.Toast($"{Fmt.Count(gone.Count, "arquivo foi", "arquivos foram")} para a Lixeira. {Fmt.Count(left.Count, "ficou porque está em uso ou protegido", "ficaram porque estão em uso ou protegidos")}.", "warning.fill", "Attention");
            else shell.Toast(paths.Count == 1 ? what + " está na Lixeira." : what + " estão na Lixeira.");
            return gone;
        }
    }
}
