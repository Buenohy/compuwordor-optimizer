using System;
using System.Linq;
using System.Windows.Interop;

namespace CMOptimizer.Core
{
    /// <summary>Uma combinação de teclas que funciona em qualquer programa, enquanto o CMOptimizer estiver aberto.</summary>
    public sealed class Hotkey : IDisposable
    {
        /// <summary>
        /// As que dá para escolher. Ctrl + Shift + M não é a primeira de propósito: é o mudo do Teams e do Discord, e um
        /// atalho global passa na frente do deles.
        /// </summary>
        public static readonly string[] Choices = { "Ctrl+Alt+M", "Ctrl+Shift+M", "Ctrl+Alt+O", "Ctrl+Alt+Home", "Ctrl+Shift+F12" };

        private const int Id = 0x434D;
        private HwndSource? _window;
        private Action? _pressed;

        /// <summary>Troca a combinação. Falso quando outro programa já é dono dela.</summary>
        public bool Set(string combo, Action pressed)
        {
            Clear();
            if (Parse(combo) is not { } k) return true;
            _pressed = pressed;
            _window ??= Create();
            if (Native.RegisterHotKey(_window.Handle, Id, k.Modifiers | 0x4000 /* não repete com a tecla segurada */, k.Key)) return true;
            Log.Warn("Atalho em uso por outro programa: " + combo);
            _pressed = null;
            return false;
        }

        private HwndSource Create()
        {
            var w = new HwndSource(new HwndSourceParameters("CMOptimizer.Atalho") { ParentWindow = new IntPtr(-3) /* só recebe mensagens */, Width = 0, Height = 0, WindowStyle = 0 });
            w.AddHook((IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool handled) =>
            {
                if (msg != Native.WM_HOTKEY || wp.ToInt32() != Id) return IntPtr.Zero;
                handled = true;
                _pressed?.Invoke();
                return IntPtr.Zero;
            });
            return w;
        }

        private void Clear()
        {
            if (_window != null && _pressed != null) Native.UnregisterHotKey(_window.Handle, Id);
            _pressed = null;
        }

        /// <summary>"Ctrl+Alt+M" nos números que o Windows usa. Nulo quando está vazio ou não faz sentido.</summary>
        internal static (uint Modifiers, uint Key)? Parse(string combo)
        {
            var p = combo.Split('+').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
            if (p.Length < 2) return null;
            uint mods = 0;
            foreach (var m in p.Take(p.Length - 1))
                mods |= m.ToLowerInvariant() switch { "alt" => 1u, "ctrl" => 2u, "shift" => 4u, "win" => 8u, _ => 0u };
            if (mods == 0 || !Enum.TryParse<System.Windows.Input.Key>(p[p.Length - 1], true, out var key)) return null;
            var vk = System.Windows.Input.KeyInterop.VirtualKeyFromKey(key);
            return vk == 0 ? null : (mods, (uint)vk);
        }

        /// <summary>Como aparece na tela: "Ctrl + Alt + M".</summary>
        public static string Show(string combo) => combo.Replace("+", " + ");

        public void Dispose() { Clear(); _window?.Dispose(); _window = null; }
    }

    /// <summary>Sons curtos do app. Só tocam se a pessoa ligar nas Configurações.</summary>
    public static class Sounds
    {
        public const string Done = "feito", Alert = "aviso", GameOn = "jogo", GameOff = "fim";

        public static void Play(string name)
        {
            if (!AppSettings.Current.Sounds) return;
            Test(name);
        }

        public static void Test(string name)
        {
            try
            {
                var s = System.Windows.Application.GetResourceStream(new Uri($"/CMOptimizer;component/Assets/Sons/{name}.wav", UriKind.Relative));
                if (s != null) new System.Media.SoundPlayer(s.Stream).Play();
            }
            catch (Exception ex) { Log.Warn("Som " + name + ": " + ex.Message); }
        }
    }
}
