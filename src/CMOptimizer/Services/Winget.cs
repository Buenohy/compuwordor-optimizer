using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>
    /// O instalador de programas da Microsoft. Ele não faz parte do PowerShell: vem no "Instalador de Aplicativo" (App Installer),
    /// que a Microsoft Store entrega a partir do Windows 10 1809. O PowerShell só serve para ativar ou instalar esse pacote.
    /// </summary>
    internal static class Winget
    {
        private const string Package = "Microsoft.DesktopAppInstaller_8wekyb3d8bbwe";

        /// <summary>O winget exige Windows 10 1809 (compilação 17763); nos servidores, só vem a partir do Windows Server 2025.</summary>
        public static bool Fits(WindowsVersion w) => w.Build >= (w.Edition.Has("Server") ? 26100 : 17763);

        /// <summary>Caminho do winget, se ele existe nesta conta e responde.</summary>
        public static async Task<string?> Find(CancellationToken ct = default) => (await Probe(ct).ConfigureAwait(false))?.Path;

        /// <summary>Caminho e versão do winget, quando ele existe nesta conta e responde. Nulo: falta ou não respondeu.</summary>
        public static async Task<(string Path, string Version)?> Probe(CancellationToken ct = default)
        {
            var exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\winget.exe");
            if (!File.Exists(exe)) return null;
            try
            {
                var r = await Runner.Run(exe, "--version", null, ct, Encoding.UTF8, null, 40_000).ConfigureAwait(false);
                Log.Info("winget " + r.Output.Trim());
                return r.Ok ? (exe, r.Output.Trim().TrimStart('v')) : null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.Warn("winget não respondeu: " + ex.Message); return null; }
        }

        /// <summary>
        /// Ativa nesta conta o pacote que já está no Windows. É o caminho que a Microsoft indica quando o winget ainda não apareceu; não baixa nada.
        /// </summary>
        public static async Task<string?> Enable(CancellationToken ct = default)
        {
            try
            {
                var r = await Runner.PowerShell($"Add-AppxPackage -RegisterByFamilyName -MainPackage {Package}", ct).ConfigureAwait(false);
                if (!r.Ok) return null;
                for (int i = 0; i < 5; i++)
                {
                    if (await Find(ct).ConfigureAwait(false) is { } exe) return exe;
                    await Task.Delay(1000, ct).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.Warn("Ativar o winget: " + ex.Message); }
            return null;
        }

        /// <summary>O mesmo comando que a Compuword usa à mão, com a TAG do atendimento. Devolve o código de saída.</summary>
        public static async Task<int> InstallAgent(string winget, string tag, CancellationToken ct = default)
        {
            var r = await Runner.Run(winget, $"install {Compuword.AgentWingetId} --silent --accept-package-agreements --accept-source-agreements --custom " +
                Runner.Quote(Options(tag)), null, ct, Encoding.UTF8, null, 15 * 60_000).ConfigureAwait(false);
            if (!r.Ok) Log.Warn("winget install: " + r.Output.Trim().Tail(1500));
            return r.ExitCode;
        }

        /// <summary>Opções do instalador do GLPI Agent, iguais no winget e no MSI. A TAG decide a entidade no GLPI.</summary>
        internal static string Options(string tag) => $"SERVER=\"{Compuword.GlpiServer}\" TAG=\"{tag}\" RUNNOW=1";

        /// <summary>As opções com a TAG padrão do suporte.</summary>
        internal static string AgentOptions => Options(Compuword.GlpiTag);

        /// <summary>
        /// Instala o winget do jeito que a Microsoft documenta para PCs que não têm o App Installer. Baixa mais de 200 MB; precisa de administrador.
        /// </summary>
        public static async Task<bool> Install(CancellationToken ct = default)
        {
            const string script = "$ConfirmPreference = 'None'; " +
                "[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor 3072; " +
                "Install-PackageProvider -Name NuGet -Force | Out-Null; " +
                "Install-Module -Name Microsoft.WinGet.Client -Force -Repository PSGallery | Out-Null; " +
                "Repair-WinGetPackageManager -AllUsers";
            var r = await Runner.PowerShell(script, ct, 45 * 60_000, bypass: true).ConfigureAwait(false);
            if (!r.Ok) Log.Warn("Instalar o winget: " + (r.Error + r.Output).Trim().Tail(1500));
            return r.Ok && (await Find(ct).ConfigureAwait(false) ?? await Enable(ct).ConfigureAwait(false)) != null;
        }
    }
}
