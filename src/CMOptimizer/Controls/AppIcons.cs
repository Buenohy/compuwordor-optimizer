using System;
using System.Collections.Concurrent;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CMOptimizer.Core;

namespace CMOptimizer.Controls
{
    /// <summary>Ícones dos programas, tirados do próprio arquivo deles e guardados em memória.</summary>
    public static class AppIcons
    {
        private static readonly ConcurrentDictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Pode rodar fora da tela principal: as imagens saem congeladas.</summary>
        public static ImageSource? Get(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            return Cache.GetOrAdd(path!, p =>
            {
                try
                {
                    if (!File.Exists(p)) return null;
                    var ext = Path.GetExtension(p);
                    if (ext.Same(".ico") || ext.Same(".png")) return FromFile(p);
                    return FromProgram(p) ?? FromShell(p);
                }
                catch (Exception ex) { Log.Warn($"Ícone de {p}: {ex.Message}"); return null; }
            });
        }

        private static ImageSource FromFile(string p)
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bmp.DecodePixelWidth = 48;
            bmp.UriSource = new Uri(p);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }

        private static ImageSource? FromProgram(string p)
        {
            var large = new IntPtr[1];
            return Native.ExtractIconEx(p, 0, large, null, 1) > 0 && large[0] != IntPtr.Zero ? Take(large[0]) : null;
        }

        private static ImageSource? FromShell(string p)
        {
            var info = new Native.SHFILEINFO();
            Native.SHGetFileInfo(p, 0, ref info, (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.SHFILEINFO)), 0x100);
            return info.hIcon != IntPtr.Zero ? Take(info.hIcon) : null;
        }

        private static ImageSource Take(IntPtr icon)
        {
            try
            {
                var s = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                s.Freeze();
                return s;
            }
            finally { Native.DestroyIcon(icon); }
        }
    }

    /// <summary>Base dos itens de lista que avisam a tela quando mudam.</summary>
    public abstract class Observable : System.ComponentModel.INotifyPropertyChanged
    {
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

        protected bool Set<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
        {
            if (System.Collections.Generic.EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            Raise(name);
            return true;
        }

        protected void Raise(string? name) => PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name));
    }
}
