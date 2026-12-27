using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace CMOptimizer.Core
{
    public readonly struct FileEntry
    {
        public readonly string Path;
        public readonly long Size;
        public readonly DateTime Modified;
        public readonly DateTime Created;
        public readonly FileAttributes Attributes;

        public FileEntry(string path, long size, DateTime modified, DateTime created, FileAttributes attributes)
        {
            Path = path; Size = size; Modified = modified; Created = created; Attributes = attributes;
        }

        /// <summary>
        /// A data mais recente entre criação e alteração. Um instalador aberto agora extrai arquivos com
        /// data de alteração antiga; a de criação é que mostra que eles acabaram de chegar.
        /// </summary>
        public DateTime Newest => Created > Modified ? Created : Modified;

        /// <summary>Arquivo do OneDrive (ou parecido) que só existe na nuvem: não ocupa espaço no PC.</summary>
        public bool CloudOnly => ((uint)Attributes & (0x00400000u | 0x00040000u | 0x00001000u)) != 0;
    }

    /// <summary>Percorre pastas direto pela API do Windows, sem seguir atalhos de pasta (junctions e links).</summary>
    public static class FileWalker
    {
        private static string Long(string path)
        {
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path;
            return path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path.Substring(2) : @"\\?\" + path;
        }

        private static DateTime Time(uint high, uint low)
        {
            try { return DateTime.FromFileTimeUtc(((long)high << 32) | low).ToLocalTime(); }
            catch (ArgumentOutOfRangeException) { return DateTime.MinValue; }
        }

        /// <summary>Lista uma pasta só. Pastas sem permissão são puladas em silêncio.</summary>
        public static void List(string dir, Action<FileEntry> onFile, Action<string>? onDir) =>
            Walk(dir, onFile, onDir == null ? null : d => onDir(d.Path));

        /// <summary>Subpastas diretas, com as datas delas.</summary>
        public static List<FileEntry> Folders(string dir)
        {
            var list = new List<FileEntry>();
            Walk(dir, _ => { }, list.Add);
            return list;
        }

        private static void Walk(string dir, Action<FileEntry> onFile, Action<FileEntry>? onDir)
        {
            var root = dir.EndsWith("\\", StringComparison.Ordinal) ? dir : dir + "\\";
            // 1 = informações básicas (sem nome curto), 2 = busca em blocos grandes.
            var h = Native.FindFirstFileEx(Long(root) + "*", 1, out var d, 0, IntPtr.Zero, 2);
            if (h == Native.INVALID_HANDLE) return;
            try
            {
                do
                {
                    var name = d.cFileName;
                    if (name is "." or "..") continue;
                    var attr = (FileAttributes)d.dwFileAttributes;
                    if ((attr & FileAttributes.Directory) != 0)
                    {
                        // O bit 0x20000000 marca links e junctions. Pastas do OneDrive não têm esse bit e entram normalmente.
                        bool link = (attr & FileAttributes.ReparsePoint) != 0 && (d.dwReserved0 & 0x20000000) != 0;
                        if (!link) onDir?.Invoke(new FileEntry(root + name, 0, Time(d.ftWriteHigh, d.ftWriteLow), Time(d.ftCreationHigh, d.ftCreationLow), attr));
                        continue;
                    }
                    if ((attr & FileAttributes.ReparsePoint) != 0 && (d.dwReserved0 & 0x20000000) != 0) continue;
                    long size = ((long)d.nFileSizeHigh << 32) | d.nFileSizeLow;
                    onFile(new FileEntry(root + name, size, Time(d.ftWriteHigh, d.ftWriteLow), Time(d.ftCreationHigh, d.ftCreationLow), attr));
                } while (Native.FindNextFile(h, out d));
            }
            finally { Native.FindClose(h); }
        }

        public static IEnumerable<FileEntry> Files(string root, bool recursive = true, Func<string, bool>? skip = null, CancellationToken ct = default)
        {
            var pending = new Stack<string>();
            pending.Push(root);
            var batch = new List<FileEntry>();
            while (pending.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                var dir = pending.Pop();
                batch.Clear();
                List(dir, batch.Add, recursive ? sub => { if (skip == null || !skip(sub)) pending.Push(sub); } : null);
                foreach (var f in batch) yield return f;
            }
        }

        public static bool IsLink(string path)
        {
            var a = Native.GetFileAttributes(Long(path));
            if (a == 0xFFFFFFFF || (a & (uint)FileAttributes.ReparsePoint) == 0) return false;
            var h = Native.FindFirstFileEx(Long(path.TrimEnd('\\')), 1, out var d, 0, IntPtr.Zero, 0);
            if (h == Native.INVALID_HANDLE) return true;
            Native.FindClose(h);
            return (d.dwReserved0 & 0x20000000) != 0;
        }

        /// <summary>Apaga um arquivo de vez. Devolve false se estiver em uso ou protegido.</summary>
        public static bool Delete(string path, FileAttributes attributes)
        {
            var p = Long(path);
            if (Native.DeleteFile(p)) return true;
            if ((attributes & (FileAttributes.ReadOnly | FileAttributes.System | FileAttributes.Hidden)) != 0)
            {
                Native.SetFileAttributes(p, 0x80);
                if (Native.DeleteFile(p)) return true;
                Native.SetFileAttributes(p, (uint)attributes);
            }
            return false;
        }

        /// <summary>Algum programa está com o arquivo aberto (ou rodando, se for um programa ou biblioteca).</summary>
        public static bool InUse(string path)
        {
            // Pede escrita sem escrever: o Windows recusa com 32 quando alguém está usando.
            using var h = Native.CreateFile(Long(path), 0x40000000, 7, IntPtr.Zero, 3, 0, IntPtr.Zero);
            return h.IsInvalid && Marshal.GetLastWin32Error() == 32;
        }

        /// <summary>Remove as subpastas que ficaram vazias, sem tocar na pasta de origem nem nas que devem ficar.</summary>
        public static void RemoveEmptyDirs(string root, CancellationToken ct = default, HashSet<string>? keep = null)
        {
            var dirs = new List<string>();
            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.Count > 0 && !ct.IsCancellationRequested)
                List(pending.Pop(), _ => { }, d => { if (keep != null && keep.Contains(d)) return; dirs.Add(d); pending.Push(d); });
            foreach (var d in dirs.OrderByDescending(d => d.Length))
                Native.RemoveDirectory(Long(d)); // só funciona em pasta vazia
        }
    }

    /// <summary>Travas de segurança: o que o app nunca pode apagar.</summary>
    public static class SafePath
    {
        private static readonly string[] Protected = Build();

        private static string[] Build()
        {
            var list = new List<string>();
            void Add(string? p) { if (!string.IsNullOrWhiteSpace(p)) list.Add(Clean(p!)); }
            foreach (Environment.SpecialFolder f in new[]
                     {
                         Environment.SpecialFolder.Windows, Environment.SpecialFolder.System, Environment.SpecialFolder.SystemX86,
                         Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
                         Environment.SpecialFolder.CommonProgramFiles, Environment.SpecialFolder.CommonProgramFilesX86,
                         Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.UserProfile,
                         Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData,
                         Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyMusic,
                         Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory,
                         Environment.SpecialFolder.StartMenu, Environment.SpecialFolder.CommonStartMenu, Environment.SpecialFolder.Fonts
                     })
                Add(Environment.GetFolderPath(f));
            Add(Native.KnownFolder(Native.DownloadsFolder));
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (profile.Length > 0)
            {
                Add(Path.GetDirectoryName(profile));
                Add(Path.Combine(profile, "AppData"));
                Add(Path.Combine(profile, @"AppData\LocalLow"));
                Add(Path.Combine(profile, "OneDrive"));
            }
            var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (win.Length > 0)
                foreach (var s in new[] { "WinSxS", "Installer", "Boot", "servicing", "assembly", @"System32\config", @"System32\drivers", @"System32\DriverStore" })
                    Add(Path.Combine(win, s));
            return list.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        public static string Clean(string p)
        {
            try { p = Path.GetFullPath(p); } catch { }
            return p.Length > 3 ? p.TrimEnd('\\') : p;
        }

        public static bool Inside(string path, string root)
        {
            path = Clean(path); root = Clean(root);
            return path.Equals(root, StringComparison.OrdinalIgnoreCase) ||
                   path.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Uma pasta só pode ser esvaziada pela limpeza se for funda o bastante, não for uma pasta
        /// importante (nem conter uma) e não for um atalho para outro lugar.
        /// </summary>
        public static bool CanEmpty(string dir)
        {
            // Só caminho completo (C:\... ou \\servidor\...): um relativo viraria a pasta onde o app foi aberto.
            if (string.IsNullOrWhiteSpace(dir) || dir.Length < 4) return false;
            if (!(dir[1] == ':' && dir[2] == '\\') && !dir.StartsWith(@"\\", StringComparison.Ordinal)) return false;
            var p = Clean(dir);
            if (p.Length < 4) return false;
            var parts = p.Split('\\').Where(x => x.Length > 0).ToArray();
            // Exceção para quem usa uma pasta de temporários na raiz, como D:\Temp.
            bool rootTemp = parts.Length == 2 && (parts[1].Same("temp") || parts[1].Same("tmp"));
            if (parts.Length < 3 && !rootTemp) return false;
            if (Protected.Any(x => Inside(x, p))) return false; // é uma pasta protegida ou contém uma
            return !FileWalker.IsLink(p);
        }
    }

    /// <summary>Pasta que só administradores abrem: ninguém troca um instalador entre a conferência e o uso.</summary>
    internal static class AdminFolder
    {
        internal static System.Security.AccessControl.DirectorySecurity Rules(bool othersRead)
        {
            var rules = new System.Security.AccessControl.DirectorySecurity();
            rules.SetAccessRuleProtection(true, false);
            void Allow(System.Security.Principal.WellKnownSidType who, System.Security.AccessControl.FileSystemRights rights) =>
                rules.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(new System.Security.Principal.SecurityIdentifier(who, null), rights,
                    System.Security.AccessControl.InheritanceFlags.ContainerInherit | System.Security.AccessControl.InheritanceFlags.ObjectInherit, System.Security.AccessControl.PropagationFlags.None, System.Security.AccessControl.AccessControlType.Allow));
            Allow(System.Security.Principal.WellKnownSidType.BuiltinAdministratorsSid, System.Security.AccessControl.FileSystemRights.FullControl);
            Allow(System.Security.Principal.WellKnownSidType.LocalSystemSid, System.Security.AccessControl.FileSystemRights.FullControl);
            if (othersRead) Allow(System.Security.Principal.WellKnownSidType.BuiltinUsersSid, System.Security.AccessControl.FileSystemRights.ReadAndExecute);
            return rules;
        }

        public static string Create()
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp", "CMOptimizer-" + Guid.NewGuid().ToString("N").Substring(0, 12));
            Directory.CreateDirectory(dir, Rules(false));
            return dir;
        }

        /// <summary>Deixa uma pasta fixa com escrita só para administradores; os outros leem. Se já existir, as permissões voltam para estas.</summary>
        public static void Guard(string dir)
        {
            if (Directory.Exists(dir) && FileWalker.IsLink(dir)) throw new IOException("A pasta " + dir + " aponta para outro lugar.");
            var rules = Rules(true);
            if (!Directory.Exists(dir)) { Directory.CreateDirectory(dir, rules); return; }
            rules.SetOwner(new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.BuiltinAdministratorsSid, null));
            Directory.SetAccessControl(dir, rules);
        }

        public static void Delete(string dir)
        {
            try { Directory.Delete(dir, true); } catch (Exception ex) { Log.Warn("Apagar " + dir + ": " + ex.Message); }
        }
    }

    /// <summary>Abre um pacote .cab numa pasta, com a função do próprio Windows.</summary>
    internal static class Cabinet
    {
        /// <summary>Devolve quantos arquivos saíram. Falha se um só não puder sair ou se o nome dele apontar para fora da pasta.</summary>
        public static int Extract(string cab, string folder, CancellationToken ct = default)
        {
            const uint InCabinet = 0x11, NextCabinet = 0x12, Extracted = 0x13, Abort = 0, Write = 1, NotFound = 2;
            var root = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
            int count = 0;
            Exception? problem = null;
            Native.CabinetNotice notice = (_, what, first, _) =>
            {
                // Uma exceção aqui dentro derrubaria o programa: guarda e devolve o pedido de parar.
                try
                {
                    ct.ThrowIfCancellationRequested();
                    if (what == InCabinet)
                    {
                        // FILE_IN_CABINET_INFO: o nome no início e o destino a partir do byte 22, com até 260 letras.
                        var name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(first)) ?? "";
                        var target = Path.GetFullPath(Path.Combine(root, name));
                        if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase) || target.Length >= 260) throw new InvalidDataException("nome de arquivo recusado: " + name);
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        Marshal.Copy((target + "\0").ToCharArray(), 0, first + 14 + IntPtr.Size, target.Length + 1);
                        return Write;
                    }
                    if (what == Extracted)
                    {
                        int error = Marshal.ReadInt32(first, 2 * IntPtr.Size); // FILEPATHS: dois nomes e o erro
                        if (error != 0) throw new System.ComponentModel.Win32Exception(error);
                        count++;
                    }
                    return what == NextCabinet ? NotFound : 0; // pacote dividido em vários não existe neste uso
                }
                catch (Exception ex) { problem ??= ex; return what == InCabinet ? Abort : NotFound; }
            };
            bool ok = Native.SetupIterateCabinet(cab, 0, notice, IntPtr.Zero);
            int code = Marshal.GetLastWin32Error();
            GC.KeepAlive(notice);
            if (problem is OperationCanceledException) throw problem;
            if (problem != null) throw new InvalidDataException("O pacote não abriu: " + problem.Message, problem);
            if (!ok) throw new InvalidDataException("O pacote não abriu: " + new System.ComponentModel.Win32Exception(code).Message);
            return count;
        }
    }

    /// <summary>Roda uma ação num thread STA, como as funções do Explorador exigem.</summary>
    public static class Sta
    {
        public static System.Threading.Tasks.Task<T> Run<T>(Func<T> work)
        {
            var done = new System.Threading.Tasks.TaskCompletionSource<T>();
            var t = new Thread(() =>
            {
                try { done.SetResult(work()); }
                catch (Exception ex) { done.SetException(ex); }
            }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            return done.Task;
        }
    }

    /// <summary>Lixeira do Windows.</summary>
    public static class RecycleBin
    {
        /// <summary>
        /// Manda os arquivos ou pastas para a Lixeira. Se algum não couber nela, o próprio Windows pergunta antes.
        /// Devolve os que continuam existindo.
        /// </summary>
        public static List<string> Send(IEnumerable<string> paths, IntPtr owner)
        {
            var all = paths.ToList();
            // Em lotes, porque a API recebe tudo num texto só.
            for (int i = 0; i < all.Count; i += 200)
            {
                var from = new StringBuilder();
                foreach (var p in all.Skip(i).Take(200)) from.Append(p).Append('\0');
                from.Append('\0');
                var op = new Native.SHFILEOPSTRUCT
                {
                    hwnd = owner,
                    wFunc = 3, // apagar
                    pFrom = from.ToString(),
                    // ALLOWUNDO (Lixeira) | NOCONFIRMATION | SILENT | WANTNUKEWARNING (avisa se for apagar de vez)
                    fFlags = 0x0040 | 0x0010 | 0x0004 | 0x4000
                };
                var code = Native.SHFileOperation(ref op);
                if (code != 0) Log.Warn($"SHFileOperation devolveu 0x{code:X}");
                if (op.fAnyOperationsAborted) break;
            }
            return all.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
        }

        public static (long Bytes, long Items) Query() => Native.RecycleBinInfo() ?? (0, 0);

        public static bool Empty()
        {
            // sem confirmação, sem janela de progresso, sem som
            var hr = Native.SHEmptyRecycleBin(IntPtr.Zero, null, 1 | 2 | 4);
            return hr == 0 || hr == unchecked((int)0x8000FFFF); // 0x8000FFFF: já estava vazia
        }
    }
}
