using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>De quem é o espaço, pela pasta onde o arquivo está.</summary>
    public enum DiskArea { Windows, Programs, AppData, Personal, Other }

    public enum FileKind { Video, Image, Audio, Document, Archive, Installer, DiskImage, Game, Other }

    public sealed class FolderNode
    {
        internal long _bytes, _files;
        public string Path { get; }
        public FolderNode? Parent { get; }
        public DiskArea Area { get; }
        internal readonly int Depth;
        internal readonly List<FolderNode> Kids = new();

        internal FolderNode(string path, FolderNode? parent, DiskArea area)
        {
            Path = path; Parent = parent; Area = area; Depth = parent == null ? 0 : parent.Depth + 1;
        }

        public string Name => Parent == null ? Path : System.IO.Path.GetFileName(Path);
        public long Bytes => _bytes;
        public long Files => _files;
        public IReadOnlyList<FolderNode> Children { get { lock (Kids) return Kids.OrderByDescending(k => k._bytes).ToList(); } }
    }

    public sealed class DiskScanResult
    {
        public string Root { get; internal set; } = "";
        public FolderNode Tree { get; internal set; } = null!;
        public long Bytes { get; internal set; }
        public long Files { get; internal set; }
        public Dictionary<DiskArea, long> ByArea { get; } = new();
        /// <summary>Arquivos de 100 MB ou mais, do maior para o menor.</summary>
        public List<FileEntry> Big { get; internal set; } = new();
        public TimeSpan Took { get; internal set; }
    }

    /// <summary>Percorre uma unidade inteira em paralelo e soma o tamanho de cada pasta.</summary>
    public static class DiskScanner
    {
        public const long BigFile = 100L * 1024 * 1024;
        private const int KeepDepth = 6; // abaixo disso o tamanho entra na pasta de cima, para não gastar memória

        public static Task<DiskScanResult> Scan(string root, IProgress<(long Files, long Bytes, string Where)>? progress, CancellationToken ct) => Task.Run(() =>
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var tree = new FolderNode(root.EndsWith("\\", StringComparison.Ordinal) ? root : root + "\\", null, DiskArea.Other);
            var queue = new ConcurrentStack<(string Dir, FolderNode Node)>();
            queue.Push((tree.Path, tree));
            var big = new ConcurrentBag<FileEntry>();
            var areas = new long[5];
            long files = 0, bytes = 0;
            int open = 1; // pastas na fila ou em andamento
            string where = root;

            void Worker()
            {
                var spin = new SpinWait();
                while (Volatile.Read(ref open) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!queue.TryPop(out var item)) { spin.SpinOnce(); if (spin.Count > 40) Thread.Sleep(1); continue; }
                    spin = new SpinWait();
                    long b = 0, n = 0;
                    where = item.Dir;
                    FileWalker.List(item.Dir, f =>
                    {
                        if (f.CloudOnly) return;
                        b += f.Size; n++;
                        if (f.Size >= BigFile) big.Add(f);
                    }, d =>
                    {
                        var node = item.Node;
                        if (node.Depth < KeepDepth)
                        {
                            node = new FolderNode(d, item.Node, AreaOf(d, item.Node));
                            lock (item.Node.Kids) item.Node.Kids.Add(node);
                        }
                        Interlocked.Increment(ref open);
                        queue.Push((d, node));
                    });
                    if (n > 0)
                    {
                        for (var p = item.Node; p != null; p = p.Parent) { Interlocked.Add(ref p._bytes, b); Interlocked.Add(ref p._files, n); }
                        Interlocked.Add(ref areas[(int)item.Node.Area], b);
                        Interlocked.Add(ref files, n);
                        Interlocked.Add(ref bytes, b);
                    }
                    Interlocked.Decrement(ref open);
                }
            }

            var workers = Enumerable.Range(0, Math.Min(6, Math.Max(2, Environment.ProcessorCount)))
                .Select(_ => Task.Factory.StartNew(Worker, ct, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
            try
            {
                while (!Task.WaitAll(workers, 250))
                    progress?.Report((Interlocked.Read(ref files), Interlocked.Read(ref bytes), where));
            }
            catch (AggregateException ex) when (ex.InnerExceptions.All(e => e is OperationCanceledException))
            {
                throw new OperationCanceledException(ct);
            }

            var r = new DiskScanResult { Root = root, Tree = tree, Bytes = bytes, Files = files, Took = clock.Elapsed };
            foreach (DiskArea a in Enum.GetValues(typeof(DiskArea))) r.ByArea[a] = areas[(int)a];
            r.Big = big.OrderByDescending(f => f.Size).ToList();
            Log.Info($"Análise de {root}: {files} arquivos, {Fmt.Bytes(bytes)}, em {Fmt.Duration(clock.Elapsed)}");
            return r;
        }, ct);

        private static readonly string Win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        private static readonly string Users = Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) ?? @"C:\Users";

        internal static DiskArea AreaOf(string dir, FolderNode parent)
        {
            if (parent.Area != DiskArea.Other) return parent.Area;
            var name = Path.GetFileName(dir);
            if (parent.Depth == 0)
            {
                if (dir.Same(Win) || name.StartsWith("$Win", StringComparison.OrdinalIgnoreCase) || name.Same("Windows.old") ||
                    name.Same("System Volume Information") || name.Same("Recovery")) return DiskArea.Windows;
                if (name.StartsWith("Program Files", StringComparison.OrdinalIgnoreCase) || name.Same("XboxGames") || name.Same("SteamLibrary") ||
                    name.Same("Games") || name.Same("Jogos") || name.Same("Epic Games") || name.Same("Riot Games")) return DiskArea.Programs;
                if (name.Same("ProgramData")) return DiskArea.AppData;
                return DiskArea.Other;
            }
            // C:\Users\<nome>\...
            var up = Path.GetDirectoryName(dir);
            if (up != null && Path.GetDirectoryName(up).Same(Users))
                return name.StartsWith("AppData", StringComparison.OrdinalIgnoreCase) || name.StartsWith(".", StringComparison.Ordinal)
                    ? DiskArea.AppData : DiskArea.Personal;
            return DiskArea.Other;
        }

        public static string AreaName(DiskArea a) => a switch
        {
            DiskArea.Windows => "Windows",
            DiskArea.Programs => "Programas e jogos",
            DiskArea.AppData => "Dados de apps",
            DiskArea.Personal => "Arquivos pessoais",
            _ => "Outras pastas"
        };

        private static readonly Dictionary<string, FileKind> Kinds = MapKinds();

        private static Dictionary<string, FileKind> MapKinds()
        {
            var m = new Dictionary<string, FileKind>(StringComparer.OrdinalIgnoreCase);
            void Add(FileKind k, string exts) { foreach (var e in exts.Split(' ')) m["." + e] = k; }
            Add(FileKind.Video, "mp4 mkv avi mov wmv webm m4v mpg mpeg ts m2ts flv vob 3gp mxf");
            Add(FileKind.Image, "jpg jpeg png gif bmp tif tiff heic webp raw cr2 cr3 nef arw dng psd ai svg");
            Add(FileKind.Audio, "mp3 wav flac aac m4a ogg wma opus aiff");
            Add(FileKind.Document, "pdf doc docx xls xlsx ppt pptx odt ods txt csv epub pst ost mdb accdb");
            Add(FileKind.Archive, "zip rar 7z tar gz bz2 xz zst cab tgz");
            Add(FileKind.Installer, "exe msi msix msixbundle appx appxbundle msu apk");
            Add(FileKind.DiskImage, "iso img vhd vhdx vmdk vdi qcow2 wim esd dmg bin");
            Add(FileKind.Game, "pak ucas utoc uasset vpk bsa ba2 gcf forge rpf archive bundle assets ress sb cas psarc big gdt wad pck");
            return m;
        }

        public static FileKind KindOf(string path)
        {
            try { return Kinds.TryGetValue(Path.GetExtension(path), out var k) ? k : FileKind.Other; }
            catch (ArgumentException) { return FileKind.Other; }
        }

        public static string KindName(FileKind k) => k switch
        {
            FileKind.Video => "Vídeo",
            FileKind.Image => "Imagem",
            FileKind.Audio => "Áudio",
            FileKind.Document => "Documento",
            FileKind.Archive => "Compactado",
            FileKind.Installer => "Programa ou instalador",
            FileKind.DiskImage => "Imagem de disco",
            FileKind.Game => "Dados de jogo",
            _ => "Outro"
        };

        /// <summary>
        /// Arquivos que não devem ser apagados à mão: do Windows, de programas instalados e de máquinas virtuais do sistema.
        /// </summary>
        public static bool IsSystemFile(string path)
        {
            var name = Path.GetFileName(path);
            if (name.Same("pagefile.sys") || name.Same("hiberfil.sys") || name.Same("swapfile.sys") || name.Same("DumpStack.log.tmp")) return true;
            if (SafePath.Inside(path, Win)) return true;
            var root = Path.GetPathRoot(path) ?? "";
            var top = path.Substring(root.Length).Split('\\')[0];
            return top.StartsWith("$", StringComparison.Ordinal) || top.Same("System Volume Information") || top.Same("Recovery") || top.Same("Windows.old");
        }

        /// <summary>Dentro da pasta de um programa instalado: melhor desinstalar do que apagar.</summary>
        public static bool IsProgramFile(string path)
        {
            var root = Path.GetPathRoot(path) ?? "";
            var top = path.Substring(root.Length).Split('\\')[0];
            return top.StartsWith("Program Files", StringComparison.OrdinalIgnoreCase) || top.Same("ProgramData") || top.Same("XboxGames") ||
                   path.Has(@"\steamapps\") || path.Has(@"\WindowsApps\") || path.Has(@"\Epic Games\") || path.Has(@"\Riot Games\") ||
                   (path.Has(@"\AppData\") && !path.Has(@"\Temp\"));
        }
    }
}
