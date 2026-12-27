using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using CMOptimizer.Core;
using Microsoft.Win32;

namespace CMOptimizer.Controls
{
    /// <summary>Troca entre claro e escuro sem reiniciar o app.</summary>
    public static class Theme
    {
        public static bool IsDark { get; private set; } = true;
        public static event Action? Changed;
        private static ResourceDictionary? _colors;

        public static void Apply(string choice)
        {
            bool dark = choice == "escuro" || (choice != "claro" && SystemIsDark());
            var res = Application.Current.Resources.MergedDictionaries;
            var next = new ResourceDictionary { Source = new Uri($"/CMOptimizer;component/Themes/{(dark ? "Dark" : "Light")}.xaml", UriKind.Relative) };
            // Entra o novo antes de sair o antigo, para nenhuma cor ficar sem valor no meio.
            res.Insert(0, next);
            if (_colors != null) res.Remove(_colors);
            _colors = next;
            IsDark = dark;
            Changed?.Invoke();
        }

        private static bool SystemIsDark() =>
            WindowsRegistry.Instance.GetInt(Hive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme") is not 1;

        /// <summary>Acompanha a troca de tema feita nas Configurações do Windows.</summary>
        public static void FollowSystem()
        {
            SystemEvents.UserPreferenceChanged += (_, e) =>
            {
                if (e.Category != UserPreferenceCategory.General || AppSettings.Current.Theme != "sistema") return;
                Application.Current?.Dispatcher.BeginInvoke(new Action(() => { if (SystemIsDark() != IsDark) Apply("sistema"); }));
            };
        }

        /// <summary>
        /// Janela sem moldura no Windows 11: o próprio Windows arredonda os cantos e desenha a linha em volta. Falso nos
        /// outros, em que a janela precisa desenhar a linha dela.
        /// </summary>
        public static bool OutlineWindow(Window w, string brush)
        {
            var h = new WindowInteropHelper(w).Handle;
            if (h == IntPtr.Zero || !WindowsVersion.Current.Is11 || (w.TryFindResource(brush) as SolidColorBrush)?.Color is not { } c) return false;
            int color = c.R | (c.G << 8) | (c.B << 16);
            try { return Native.DwmSetWindowAttribute(h, 34, ref color, 4) == 0; } catch (Exception ex) { Log.Warn("Linha da janela: " + ex.Message); return false; }
        }

        /// <summary>Bordas e cantos da janela na cor do app (Windows 11) ou no modo escuro (Windows 10).</summary>
        public static void StyleWindow(Window w)
        {
            var h = new WindowInteropHelper(w).Handle;
            if (h == IntPtr.Zero) return;
            try
            {
                int dark = IsDark ? 1 : 0;
                Native.DwmSetWindowAttribute(h, 20, ref dark, 4);
                if (WindowsVersion.Current.Is11 && w.TryFindResource("NavColor") is Color c)
                {
                    int color = c.R | (c.G << 8) | (c.B << 16);
                    Native.DwmSetWindowAttribute(h, 34, ref color, 4); // borda
                    Native.DwmSetWindowAttribute(h, 35, ref color, 4); // barra de título
                    int round = 2;
                    Native.DwmSetWindowAttribute(h, 33, ref round, 4);
                }
            }
            catch (Exception ex) { Log.Warn("Aparência da janela: " + ex.Message); }
        }
    }

    /// <summary>Elemento desenhado à mão que se redesenha quando o tema muda.</summary>
    public abstract class ThemedElement : FrameworkElement
    {
        protected ThemedElement()
        {
            Loaded += (_, _) => { Theme.Changed -= InvalidateVisual; Theme.Changed += InvalidateVisual; };
            Unloaded += (_, _) => Theme.Changed -= InvalidateVisual;
        }
    }
}
