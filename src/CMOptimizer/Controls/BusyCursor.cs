using System;
using System.Windows.Input;

namespace CMOptimizer.Controls
{
    /// <summary>
    /// A seta com a bolinha de "carregando" enquanto o app trabalha para a pessoa. Conta sobreposições:
    /// o cursor volta ao normal quando o último trabalho termina. Só na linha da tela.
    /// </summary>
    internal static class BusyCursor
    {
        private static int _count;
        private static bool _asking;
        private static readonly Scope End = new();

        public static IDisposable Show()
        {
            _count++;
            Apply();
            return End;
        }

        /// <summary>Um diálogo aberto espera a PESSOA, não o app: a bolinha some até ela responder.</summary>
        public static void Asking(bool on)
        {
            _asking = on;
            Apply();
        }

        private static void Apply() => Mouse.OverrideCursor = _count > 0 && !_asking ? Cursors.AppStarting : null;

        private sealed class Scope : IDisposable
        {
            public void Dispose()
            {
                _count--;
                Apply();
            }
        }
    }
}
