using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;

namespace CMOptimizer.Core
{
    /// <summary>Atalhos do Windows (.lnk).</summary>
    internal static class Shortcuts
    {
        /// <summary>Para onde o atalho aponta, ou nulo.</summary>
        public static string? Target(string lnk)
        {
            string? target = null;
            Each(new[] { lnk }, (_, link) => target = PathOf(link));
            return target;
        }

        /// <summary>Área de trabalho, menu Iniciar e barra de tarefas desta pessoa.</summary>
        private static IEnumerable<(string Folder, bool Deep)> Places()
        {
            yield return (Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), false);
            yield return (Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), true);
            yield return (Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch"), true);
        }

        /// <summary>O arquivo mudou de nome: os atalhos que o abriam passam a abrir o nome novo. Devolve quantos mudaram.</summary>
        public static int Follow(string from, string to, IEnumerable<(string Folder, bool Deep)>? places = null)
        {
            var files = new List<string>();
            foreach (var (folder, deep) in places ?? Places())
                try { if (Directory.Exists(folder)) files.AddRange(Directory.GetFiles(folder, "*.lnk", deep ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Atalhos em " + folder + ": " + ex.Message); }
            int changed = 0;
            Each(files, (file, link) =>
            {
                if (!PathOf(link).Same(from)) return;
                link.SetPath(to);
                var icon = new StringBuilder(1024);
                link.GetIconLocation(icon, icon.Capacity, out var index);
                if (icon.ToString().Same(from)) link.SetIconLocation(to, index);
                ((IPersistFile)link).Save(file, true);
                changed++;
            });
            if (changed > 0) Log.Info($"Atalhos que passaram a abrir o nome novo: {changed}");
            return changed;
        }

        private static string PathOf(IShellLink link)
        {
            var path = new StringBuilder(1024);
            link.GetPath(path, path.Capacity, IntPtr.Zero, 0);
            return path.ToString();
        }

        /// <summary>Abre um atalho por vez. Um atalho estragado não atrapalha os outros.</summary>
        private static void Each(IEnumerable<string> files, Action<string, IShellLink> act)
        {
            var work = new Thread(() =>
            {
                foreach (var file in files)
                {
                    object? link = null;
                    try
                    {
                        link = new ShellLink();
                        ((IPersistFile)link).Load(file, 0);
                        act(file, (IShellLink)link);
                    }
                    catch (Exception ex) { Log.Warn("Atalho " + file + ": " + ex.Message); }
                    finally { if (link != null) Marshal.FinalReleaseComObject(link); }
                }
            });
            work.SetApartmentState(ApartmentState.STA); // é como o objeto de atalhos do Windows trabalha
            work.Start();
            work.Join();
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")] private class ShellLink { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        private interface IShellLink
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, IntPtr data, uint flags);
            void GetIDList(out IntPtr list);
            void SetIDList(IntPtr list);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int size);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder folder, int size);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string folder);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int size);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey(out ushort key);
            void SetHotkey(ushort key);
            void GetShowCmd(out int show);
            void SetShowCmd(int show);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string file, int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
            void Resolve(IntPtr window, uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
        }
    }
}
