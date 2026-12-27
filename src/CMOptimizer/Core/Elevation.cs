using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;

namespace CMOptimizer.Core
{
    public static class Elevation
    {
        public static bool IsAdmin { get; } = Check();

        private static bool Check()
        {
#if PREVIA
            if (Environment.GetEnvironmentVariable("CMO_COMUM") == "1") return false; // fotos do modo comum
#endif
            try
            {
                using var id = WindowsIdentity.GetCurrent();
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        /// <summary>
        /// Abre outra instância como administrador. Devolve false se a pessoa cancelar o aviso do Windows.
        /// </summary>
        public static bool RestartAsAdmin(string args)
        {
            try
            {
                Process.Start(new ProcessStartInfo(AppPaths.Exe, args + " --espera " + Process.GetCurrentProcess().Id)
                {
                    UseShellExecute = true,
                    Verb = "runas"
                })?.Dispose();
                return true;
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                return false; // "Não" no aviso do Controle de Conta de Usuário
            }
            catch (Exception ex)
            {
                Log.Error("Não deu para reabrir como administrador", ex);
                return false;
            }
        }
    }
}
