using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    public sealed class DuplicateGroup
    {
        public long Size { get; internal set; }
        public List<FileEntry> Files { get; internal set; } = new();
        public long Wasted => Size * (Files.Count - 1);
    }

    public sealed class DuplicateProgress
    {
        public string Step { get; internal set; } = "";
        public long Done { get; internal set; }
        public long Total { get; internal set; }
    }

    /// <summary>
    /// Acha arquivos com conteúdo idêntico: compara tamanho, depois o começo e o fim, e só então
    /// o conteúdo inteiro (SHA-256). Nome igual não basta e nome diferente não atrapalha.
    /// </summary>
    public static class DuplicateFinder
    {
        private const int Edge = 64 * 1024;

        public static Task<List<DuplicateGroup>> Find(IEnumerable<string> folders, long minSize, IProgress<DuplicateProgress>? progress, CancellationToken ct) => Task.Run(() =>
        {
            var bySize = new Dictionary<long, List<FileEntry>>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long count = 0;
            foreach (var folder in RemoveNested(folders))
                foreach (var f in FileWalker.Files(folder, true, SkipDir, ct))
                {
                    if (f.Size < Math.Max(1, minSize) || f.CloudOnly) continue;
                    if ((f.Attributes & FileAttributes.System) != 0) continue;
                    if (!seen.Add(f.Path)) continue;
                    if (!bySize.TryGetValue(f.Size, out var l)) bySize[f.Size] = l = new List<FileEntry>(1);
                    l.Add(f);
                    if ((++count & 511) == 0) progress?.Report(new DuplicateProgress { Step = "Listando arquivos", Done = count });
                }

            var candidates = bySize.Where(k => k.Value.Count > 1).OrderByDescending(k => k.Key).ToList();
            long totalBytes = candidates.Sum(c => c.Key * c.Value.Count), doneBytes = 0;
            var result = new List<DuplicateGroup>();
            foreach (var c in candidates)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report(new DuplicateProgress { Step = "Comparando o conteúdo", Done = doneBytes, Total = totalBytes });
                long counted = 0;
                foreach (var head in Group(c.Value, f => EdgeHash(f, ct)))
                {
                    var files = DropHardLinks(head);
                    if (files.Count < 2) continue;
                    var groups = c.Key <= Edge * 2
                        ? new[] { files } // o começo e o fim já cobrem o arquivo inteiro
                        : Group(files, f => FullHash(f, ct, n =>
                        {
                            counted += n;
                            progress?.Report(new DuplicateProgress { Step = "Comparando o conteúdo", Done = doneBytes + counted, Total = totalBytes });
                        })).ToArray();
                    foreach (var g in groups.Where(g => g.Count > 1))
                        result.Add(new DuplicateGroup { Size = c.Key, Files = g.OrderBy(f => f.Created).ThenBy(f => f.Path.Length).ToList() });
                }
                doneBytes += c.Key * c.Value.Count;
            }
            Log.Info($"Duplicados: {count} arquivos lidos, {result.Count} grupos, {Fmt.Bytes(result.Sum(g => g.Wasted))} repetidos");
            return result.OrderByDescending(g => g.Wasted).ToList();
        }, ct);

        /// <summary>Pastas de programas e de projetos têm cópias de propósito; mexer nelas quebra coisas.</summary>
        internal static bool SkipDir(string dir)
        {
            var n = Path.GetFileName(dir);
            return n.StartsWith("$", StringComparison.Ordinal) || n.Same(".git") || n.Same(".svn") || n.Same("node_modules") || n.Same("AppData") ||
                   n.Same(".venv") || n.Same("venv") || n.Same("__pycache__") || n.Same("System Volume Information") || n.Same("steamapps") ||
                   n.StartsWith("Program Files", StringComparison.OrdinalIgnoreCase) || n.Same("ProgramData") || n.Same("WindowsApps") ||
                   SafePath.Inside(dir, Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        }

        internal static List<string> RemoveNested(IEnumerable<string> folders)
        {
            var list = folders.Where(f => !string.IsNullOrWhiteSpace(f)).Select(SafePath.Clean).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(f => f.Length).ToList();
            return list.Where((f, i) => !list.Take(i).Any(o => SafePath.Inside(f, o))).ToList();
        }

        private static IEnumerable<List<FileEntry>> Group(IEnumerable<FileEntry> files, Func<FileEntry, string?> key)
        {
            var map = new Dictionary<string, List<FileEntry>>();
            foreach (var f in files)
            {
                var k = key(f);
                if (k == null) continue; // não deu para ler: fica de fora
                if (!map.TryGetValue(k, out var l)) map[k] = l = new List<FileEntry>();
                l.Add(f);
            }
            return map.Values.Where(l => l.Count > 1);
        }

        private static FileStream? Open(string path)
        {
            try { return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { return null; }
        }

        private static string? EdgeHash(FileEntry f, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            using var s = Open(f.Path);
            if (s == null || s.Length != f.Size) return null;
            try
            {
                using var sha = SHA256.Create();
                var buf = new byte[Edge];
                int n = ReadFull(s, buf);
                sha.TransformBlock(buf, 0, n, null, 0);
                if (f.Size > Edge)
                {
                    s.Seek(Math.Max(Edge, f.Size - Edge), SeekOrigin.Begin);
                    n = ReadFull(s, buf);
                    sha.TransformBlock(buf, 0, n, null, 0);
                }
                sha.TransformFinalBlock(buf, 0, 0);
                return Convert.ToBase64String(sha.Hash);
            }
            catch (IOException) { return null; }
        }

        private static string? FullHash(FileEntry f, CancellationToken ct, Action<long> read)
        {
            using var s = Open(f.Path);
            if (s == null) return null;
            try
            {
                using var sha = SHA256.Create();
                var buf = new byte[1024 * 1024];
                int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    sha.TransformBlock(buf, 0, n, null, 0);
                    read(n);
                }
                sha.TransformFinalBlock(buf, 0, 0);
                return Convert.ToBase64String(sha.Hash);
            }
            catch (IOException) { return null; }
        }

        private static int ReadFull(Stream s, byte[] buf)
        {
            int total = 0, n;
            while (total < buf.Length && (n = s.Read(buf, total, buf.Length - total)) > 0) total += n;
            return total;
        }

        /// <summary>Dois nomes para o mesmo arquivo no disco (hard link) não ocupam espaço em dobro.</summary>
        private static List<FileEntry> DropHardLinks(List<FileEntry> files)
        {
            var ids = new HashSet<string>();
            var keep = new List<FileEntry>();
            foreach (var f in files)
            {
                using var s = Open(f.Path);
                if (s == null) continue;
                if (Native.GetFileInformationByHandle(s.SafeFileHandle, out var i) && i.nNumberOfLinks > 1 &&
                    !ids.Add($"{i.dwVolumeSerialNumber:x}-{i.nFileIndexHigh:x}-{i.nFileIndexLow:x}")) continue;
                keep.Add(f);
            }
            return keep;
        }
    }
}
