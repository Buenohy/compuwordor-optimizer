using System;
using System.IO;
using System.Linq;

namespace CMOptimizer.Core
{
    /// <summary>
    /// O Windows 7 e o 8.1 não conhecem os endereços "ms-settings:" nem a Segurança do Windows.
    /// Cada tela tem uma equivalente no Painel de Controle; aqui fica a tradução.
    /// </summary>
    internal static class ControlPanel
    {
        private static readonly (string Uri, string Target, string Args)[] Map =
        {
            ("ms-settings:windowsupdate", "control.exe", "/name Microsoft.WindowsUpdate"),
            ("ms-settings:defaultapps", "control.exe", "/name Microsoft.DefaultPrograms"),
            ("ms-settings:appsfeatures", "control.exe", "appwiz.cpl"),
            ("ms-settings:powersleep", "control.exe", "powercfg.cpl"),
            ("ms-settings:batterysaver", "control.exe", "powercfg.cpl"),
            ("ms-settings:mousetouchpad", "control.exe", "main.cpl"),
            ("ms-settings:easeofaccess", "control.exe", "/name Microsoft.EaseOfAccessCenter"),
            ("ms-settings:deviceencryption", "control.exe", "/name Microsoft.BitLockerDriveEncryption"),
            ("ms-settings:remotedesktop", "SystemPropertiesRemote.exe", ""),
            ("windowsdefender://network", "control.exe", "firewall.cpl"),
            ("windowsdefender:", "control.exe", "/name Microsoft.ActionCenter")
        };

        /// <summary>Nulo quando o endereço já serve para este Windows.</summary>
        public static (string Target, string Args)? Translate(string uri, WindowsVersion windows)
        {
            if (windows.Is10 || !(uri.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase) || uri.StartsWith("windowsdefender:", StringComparison.OrdinalIgnoreCase))) return null;
            if (uri.StartsWith("ms-settings:taskbar", StringComparison.OrdinalIgnoreCase)) return ("control.exe", "/name " + (windows.Is8 ? "Microsoft.Taskbar" : "Microsoft.TaskbarAndStartMenu"));
            var m = Map.FirstOrDefault(x => uri.StartsWith(x.Uri, StringComparison.OrdinalIgnoreCase));
            return m.Uri == null ? ("control.exe", "") : (m.Target, m.Args);
        }
    }
}
