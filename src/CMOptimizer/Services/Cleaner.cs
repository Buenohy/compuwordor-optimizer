using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Threading;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>Uma pasta a esvaziar. O padrão de nome vale só para arquivos.</summary>
    public sealed class CleanRoot
    {
        public string Dir { get; }
        public Func<string, bool>? FileFilter { get; }
        public bool Recursive { get; }
        /// <summary>Apaga também a própria pasta, depois de vazia.</summary>
        public bool RemoveSelf { get; }

        public CleanRoot(string dir, bool recursive = true, Func<string, bool>? fileFilter = null, bool removeSelf = false)
        {
            Dir = dir; Recursive = recursive; FileFilter = fileFilter; RemoveSelf = removeSelf;
        }
    }

    public sealed class CleanTarget
    {
        public string Id { get; set; } = "";
        public string Group { get; set; } = "";
        public string Name { get; set; } = "";
        /// <summary>O que é e o que acontece depois de limpar.</summary>
        public string Note { get; set; } = "";
        public bool NeedsAdmin { get; set; }
        public bool Default { get; set; } = true;
        public TimeSpan MinAge { get; set; } = TimeSpan.FromHours(1);
        public string[] Processes { get; set; } = new string[0];
        public Func<IEnumerable<CleanRoot>> Roots { get; set; } = () => new CleanRoot[0];
        /// <summary>Serviços que precisam parar durante a limpeza (e voltam depois).</summary>
        public string[] Services { get; set; } = new string[0];
        /// <summary>Motivo para não limpar agora, ou nulo.</summary>
        public Func<string?>? Blocked { get; set; }
        public bool IsRecycleBin { get; set; }
        /// <summary>
        /// Para pastas de temporários: cada subpasta sai ou fica inteira. Se um programa está usando qualquer
        /// arquivo dela, apagar só os outros arquivos poderia quebrar esse programa.
        /// </summary>
        public bool WholeFolders { get; set; }
        /// <summary>
        /// Documentos ficam, e a subpasta onde eles estão também. Quem abre um arquivo de dentro de um ZIP ou de um
        /// e-mail e salva está gravando nos temporários, muitas vezes sem saber.
        /// </summary>
        public bool KeepDocuments { get; set; }

        // Resultado da última análise
        public long Bytes { get; set; }
        public long Files { get; set; }
        public bool Scanned { get; set; }
        public bool InUse { get; set; }
        public string? BlockedReason { get; set; }
        public List<FileEntry> Biggest { get; } = new();

        public bool CanClean => BlockedReason == null && !InUse && (!NeedsAdmin || Elevation.IsAdmin) && Bytes > 0;
    }

    public sealed class CleanOutcome
    {
        public long Freed { get; set; }
        public long Files { get; set; }
        /// <summary>Arquivos em uso ou protegidos, que ficaram.</summary>
        public long Skipped { get; set; }

        public void Add(CleanOutcome o) { Freed += o.Freed; Files += o.Files; Skipped += o.Skipped; }
    }

    /// <summary>Mede e apaga arquivos temporários e caches, seguindo as regras de cada alvo.</summary>
    public static class Cleaner
    {
        public static void Scan(CleanTarget t, CancellationToken ct)
        {
            t.Bytes = 0; t.Files = 0; t.Biggest.Clear();
            t.InUse = t.Processes.Length > 0 && t.Processes.Any(p => ProcessNames.IsRunning(p));
            t.BlockedReason = Safe(t.Blocked);
            if (t.IsRecycleBin)
            {
                var (bytes, items) = RecycleBin.Query();
                t.Bytes = bytes; t.Files = items;
            }
            else
            {
                foreach (var f in Candidates(t, null, ct))
                {
                    t.Bytes += f.Size; t.Files++;
                    KeepBiggest(t.Biggest, f);
                }
            }
            t.Scanned = true;
        }

        private static string? Safe(Func<string?>? f)
        {
            try { return f?.Invoke(); } catch (Exception ex) { Log.Warn("Bloqueio de limpeza: " + ex.Message); return null; }
        }

        private static void KeepBiggest(List<FileEntry> list, FileEntry f)
        {
            if (list.Count >= 8 && f.Size <= list[list.Count - 1].Size) return;
            int i = 0;
            while (i < list.Count && list[i].Size >= f.Size) i++;
            list.Insert(i, f);
            if (list.Count > 8) list.RemoveAt(8);
        }

        /// <summary>O que ficou de fora durante a limpeza.</summary>
        private sealed class Kept
        {
            public readonly HashSet<string> Folders = new(StringComparer.OrdinalIgnoreCase);
            public long Files;
        }

        /// <summary>Arquivos que podem sair. Na limpeza de verdade (kept não nulo), confere também o que está em uso.</summary>
        private static IEnumerable<FileEntry> Candidates(CleanTarget t, Kept? kept, CancellationToken ct)
        {
            var limit = DateTime.Now - t.MinAge;
            bool Fits(CleanRoot root, FileEntry f) =>
                f.Newest <= limit && // recente: pode ser de um instalador aberto agora
                !(t.KeepDocuments && IsDocument(f.Path)) &&
                (root.FileFilter == null || root.FileFilter(Path.GetFileName(f.Path)));

            foreach (var root in ValidRoots(t))
            {
                bool whole = t.WholeFolders && root.Recursive;
                foreach (var f in FileWalker.Files(root.Dir, root.Recursive && !whole, null, ct))
                    if (Fits(root, f)) yield return f;
                if (!whole) continue;

                var running = RunningInside(root.Dir);
                foreach (var folder in FileWalker.Folders(root.Dir))
                {
                    ct.ThrowIfCancellationRequested();
                    if (folder.Newest > limit || running.Contains(Path.GetFileName(folder.Path))) { kept?.Folders.Add(folder.Path); continue; }
                    var files = FileWalker.Files(folder.Path, true, null, ct).ToList();
                    if (files.Any(f => f.Newest > limit || (t.KeepDocuments && IsDocument(f.Path)))) { kept?.Folders.Add(folder.Path); continue; }
                    if (kept != null && AnyInUse(files)) { kept.Folders.Add(folder.Path); kept.Files += files.Count; continue; }
                    foreach (var f in files) if (Fits(root, f)) yield return f;
                }
            }
        }

        private static readonly HashSet<string> Documents = new(StringComparer.OrdinalIgnoreCase)
        {
            ".doc", ".docx", ".docm", ".dot", ".dotx", ".rtf", ".odt", ".xls", ".xlsx", ".xlsm", ".xlsb", ".csv", ".ods", ".ppt", ".pptx", ".pptm", ".pps", ".ppsx", ".odp",
            ".pdf", ".mdb", ".accdb", ".pub", ".vsd", ".vsdx", ".one", ".msg", ".eml", ".pst", ".ofx", ".psd", ".ai", ".cdr", ".indd", ".dwg", ".dxf", ".skp", ".pages", ".numbers", ".key"
        };

        internal static bool IsDocument(string path) => Documents.Contains(Path.GetExtension(path));

        private static readonly string[] Loadable = { ".exe", ".dll", ".pyd", ".node", ".ocx", ".tmp" };

        /// <summary>Em pasta pequena confere tudo; em pasta enorme, só programas e bibliotecas.</summary>
        private static bool AnyInUse(List<FileEntry> files) =>
            files.Any(f => (files.Count <= 400 || Loadable.Contains(Path.GetExtension(f.Path), StringComparer.OrdinalIgnoreCase)) && FileWalker.InUse(f.Path));

        /// <summary>Subpastas diretas de onde algum programa está rodando agora.</summary>
        private static HashSet<string> RunningInside(string root)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var clean = SafePath.Clean(root);
                foreach (var p in ProcessService.RunningPaths().Where(p => SafePath.Inside(p, clean)))
                    set.Add(SafePath.Clean(p).Substring(clean.Length).TrimStart('\\').Split('\\')[0]);
            }
            catch (Exception ex) { Log.Warn("Programas abertos: " + ex.Message); }
            return set;
        }

        private static List<CleanRoot> ValidRoots(CleanTarget t)
        {
            var list = new List<CleanRoot>();
            IEnumerable<CleanRoot> roots;
            try { roots = t.Roots().ToList(); }
            catch (Exception ex) { Log.Warn($"Alvo {t.Id}: {ex.Message}"); return list; }
            foreach (var r in roots)
            {
                if (string.IsNullOrWhiteSpace(r.Dir) || !Directory.Exists(r.Dir)) continue;
                if (!SafePath.CanEmpty(r.Dir)) { Log.Warn($"Alvo {t.Id}: pasta recusada pela trava de segurança: {r.Dir}"); continue; }
                if (!list.Any(x => SafePath.Clean(x.Dir).Same(SafePath.Clean(r.Dir)))) list.Add(r);
            }
            return list;
        }

        public static CleanOutcome Clean(CleanTarget t, Action<long>? freed, CancellationToken ct)
        {
            var o = new CleanOutcome();
            if (t.NeedsAdmin && !Elevation.IsAdmin) return o;
            if (Safe(t.Blocked) != null) return o;
            if (t.Processes.Any(p => ProcessNames.IsRunning(p))) return o;

            if (t.IsRecycleBin)
            {
                var (bytes, items) = RecycleBin.Query();
                if (items > 0 && RecycleBin.Empty()) { o.Freed = bytes; o.Files = items; }
                Log.Info($"Lixeira esvaziada: {Fmt.Bytes(o.Freed)}");
                return o;
            }

            var stopped = StopServices(t.Services);
            var kept = new Kept();
            try
            {
                foreach (var f in Candidates(t, kept, ct))
                {
                    if (FileWalker.Delete(f.Path, f.Attributes)) { o.Freed += f.Size; o.Files++; }
                    else o.Skipped++;
                    if ((o.Files & 63) == 0) freed?.Invoke(o.Freed);
                }
                foreach (var r in ValidRoots(t).Where(r => r.Recursive && r.FileFilter == null))
                {
                    FileWalker.RemoveEmptyDirs(r.Dir, ct, kept.Folders);
                    if (r.RemoveSelf) try { Directory.Delete(r.Dir, false); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
            }
            finally { StartServices(stopped); }
            o.Skipped += kept.Files;
            Log.Info($"Limpeza \"{t.Name}\": {Fmt.Bytes(o.Freed)} em {o.Files} arquivos, {o.Skipped} em uso");
            return o;
        }

        private static List<string> StopServices(string[] names)
        {
            var stopped = new List<string>();
            foreach (var n in names)
            {
                try
                {
                    using var s = new ServiceController(n);
                    if (s.Status is ServiceControllerStatus.Stopped or ServiceControllerStatus.StopPending) continue;
                    s.Stop();
                    s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20));
                    stopped.Add(n);
                }
                catch (Exception ex) { Log.Warn($"Não parou o serviço {n}: {ex.Message}"); }
            }
            return stopped;
        }

        private static void StartServices(List<string> names)
        {
            foreach (var n in names)
            {
                try { using var s = new ServiceController(n); s.Start(); }
                catch (Exception ex) { Log.Warn($"Não religou o serviço {n}: {ex.Message}"); }
            }
        }
    }

    /// <summary>Quais programas estão abertos, com um cache curto.</summary>
    internal static class ProcessNames
    {
        private static HashSet<string> _names = new(StringComparer.OrdinalIgnoreCase);
        private static DateTime _read;
        private static readonly object Gate = new();

        public static bool IsRunning(string name)
        {
            lock (Gate)
            {
                if ((DateTime.UtcNow - _read).TotalSeconds > 2)
                {
                    var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var p in Process.GetProcesses())
                    {
                        try { set.Add(p.ProcessName); } catch { }
                        p.Dispose();
                    }
                    _names = set;
                    _read = DateTime.UtcNow;
                }
                return _names.Contains(name);
            }
        }
    }
}
