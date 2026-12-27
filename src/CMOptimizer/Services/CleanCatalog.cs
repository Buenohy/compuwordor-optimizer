using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CMOptimizer.Core;
using Microsoft.Win32;

namespace CMOptimizer.Services
{
    /// <summary>
    /// Tudo que a limpeza conhece. Regra: só entra o que o Windows ou o próprio app recria sozinho.
    /// Senhas, cookies, histórico, favoritos, downloads offline e documentos nunca entram.
    /// </summary>
    public static class CleanCatalog
    {
        public const string UserTemp = "temp-usuario", WindowsTemp = "temp-windows";

        private static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        private static readonly string Roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        private static readonly string Common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        private static readonly string Win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        private static readonly string Profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        private static readonly string LocalLow = Path.Combine(Profile, @"AppData\LocalLow");

        // Pastas de cache que todo navegador e app baseado em Chromium usa.
        private static readonly string[] ChromiumCaches =
            { "Cache", "Code Cache", "GPUCache", "DawnCache", "DawnGraphiteCache", "DawnWebGPUCache", "GrShaderCache", "ShaderCache" };

        public static List<CleanTarget> Build()
        {
            var list = new List<CleanTarget>();
            void Add(CleanTarget t) => list.Add(t);

            // ---------- Windows ----------
            const string windows = "Windows";
            Add(new CleanTarget
            {
                Id = UserTemp, Group = windows, Name = "Arquivos temporários dos seus apps", WholeFolders = true,
                Note = "Restos de instaladores e programas. O que está em uso ou mudou na última hora fica.",
                Roots = () => new[] { new CleanRoot(Path.GetTempPath()), new CleanRoot(Path.Combine(Local, "Temp")) }
            });
            Add(new CleanTarget
            {
                Id = WindowsTemp, Group = windows, Name = "Arquivos temporários do Windows", NeedsAdmin = true, WholeFolders = true,
                Note = "A pasta de temporários usada pelo sistema e por serviços.",
                Roots = () => One(Win, "Temp")
            });
            Add(new CleanTarget
            {
                Id = "windows-update", Group = windows, Name = "Downloads antigos do Windows Update", NeedsAdmin = true,
                Note = "Instaladores de atualizações que já foram aplicadas. O Windows baixa de novo se precisar.",
                Services = new[] { "wuauserv", "bits", "dosvc" },
                Blocked = () => PendingReboot.ForUpdates() ? "Há uma atualização esperando o PC reiniciar." : null,
                Roots = () => One(Win, @"SoftwareDistribution\Download")
            });
            var kept = Dirs(Win, "SoftwareDistribution.cmo-*").Concat(Dirs(Path.Combine(Win, "System32"), "catroot2.cmo-*")).ToArray();
            if (kept.Length > 0)
                Add(new CleanTarget
                {
                    Id = "reparo-update", Group = windows, Name = "Pasta antiga do Windows Update", NeedsAdmin = true, Default = false, MinAge = TimeSpan.Zero,
                    Note = "Guardada pelo reparo do Windows Update. Apague quando as atualizações voltarem a funcionar.",
                    Roots = () => kept.Select(d => new CleanRoot(d, removeSelf: true))
                });
            Add(new CleanTarget
            {
                Id = "otimizacao-entrega", Group = windows, Name = "Cópias de atualizações para outros PCs", NeedsAdmin = true,
                Note = "Pedaços de atualizações guardados para enviar a outros computadores.",
                Services = new[] { "dosvc" },
                Roots = () => One(Win, @"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache")
                    .Concat(One(Win, @"SoftwareDistribution\DeliveryOptimization\Cache"))
            });
            Add(new CleanTarget
            {
                Id = "relatorios-erro", Group = windows, Name = "Relatórios de erro dos seus apps",
                Note = "Registros de programas que travaram.",
                Roots = () => One(Local, @"Microsoft\Windows\WER\ReportArchive").Concat(One(Local, @"Microsoft\Windows\WER\ReportQueue"))
                    .Concat(One(Local, "CrashDumps"))
            });
            Add(new CleanTarget
            {
                Id = "relatorios-erro-sistema", Group = windows, Name = "Relatórios e despejos de erro do sistema", NeedsAdmin = true,
                Note = "Arquivos gerados em telas azuis e travamentos. Guarde se estiver investigando um problema.",
                Roots = () => One(Common, @"Microsoft\Windows\WER\ReportArchive").Concat(One(Common, @"Microsoft\Windows\WER\ReportQueue"))
                    .Concat(One(Win, "Minidump")).Concat(One(Win, "LiveKernelReports"))
            });
            Add(new CleanTarget
            {
                Id = "miniaturas", Group = windows, Name = "Miniaturas de fotos e vídeos", Default = false,
                Note = "O Explorador recria aos poucos quando você abre as pastas.",
                Roots = () => new[] { new CleanRoot(Path.Combine(Local, @"Microsoft\Windows\Explorer"), false,
                    n => n.StartsWith("thumbcache_", StringComparison.OrdinalIgnoreCase)) },
                MinAge = TimeSpan.Zero
            });
            Add(new CleanTarget
            {
                Id = "cache-internet", Group = windows, Name = "Cache de internet do Windows",
                Note = "Páginas e imagens guardadas por componentes antigos do Windows.",
                Roots = () => One(Local, @"Microsoft\Windows\INetCache\IE").Concat(One(Local, @"Microsoft\Windows\INetCache\Low"))
            });
            Add(new CleanTarget
            {
                Id = "apps-loja", Group = windows, Name = "Temporários dos apps da Microsoft Store",
                Note = "Pastas temporárias e cache de internet dos apps instalados pela Store.",
                Roots = StoreAppTemps
            });
            Add(new CleanTarget
            {
                Id = "registros-windows", Group = windows, Name = "Registros antigos de manutenção", NeedsAdmin = true, Default = false,
                Note = "Registros do instalador do Windows com mais de 7 dias.",
                MinAge = TimeSpan.FromDays(7),
                Roots = () => One(Win, @"Logs\CBS").Concat(One(Win, @"Logs\DISM")).Concat(One(Win, @"Logs\WindowsUpdate"))
            });
            Add(new CleanTarget
            {
                Id = "lixeira", Group = windows, Name = "Lixeira", IsRecycleBin = true, Default = false,
                Note = "Esvaziar a Lixeira apaga de vez. Confira antes se não há nada que você queira de volta."
            });

            // ---------- Navegadores ----------
            const string browsers = "Navegadores";
            void Chromium(string id, string name, string process, string userData)
            {
                var dir = Path.Combine(Local, userData);
                if (!Directory.Exists(dir)) return;
                Add(new CleanTarget
                {
                    Id = "nav-" + id, Group = browsers, Name = name, Processes = new[] { process }, MinAge = TimeSpan.Zero,
                    Note = "Só o cache de páginas. Senhas, histórico e favoritos ficam.",
                    Roots = () => ChromiumProfiles(dir)
                });
            }
            Chromium("chrome", "Google Chrome", "chrome", @"Google\Chrome\User Data");
            Chromium("edge", "Microsoft Edge", "msedge", @"Microsoft\Edge\User Data");
            Chromium("brave", "Brave", "brave", @"BraveSoftware\Brave-Browser\User Data");
            Chromium("vivaldi", "Vivaldi", "vivaldi", @"Vivaldi\User Data");
            Chromium("opera", "Opera", "opera", @"Opera Software\Opera Stable");
            Chromium("opera-gx", "Opera GX", "opera", @"Opera Software\Opera GX Stable");
            Chromium("chromium", "Chromium", "chrome", @"Chromium\User Data");
            var firefox = Path.Combine(Local, @"Mozilla\Firefox\Profiles");
            if (Directory.Exists(firefox))
                Add(new CleanTarget
                {
                    Id = "nav-firefox", Group = browsers, Name = "Firefox", Processes = new[] { "firefox" }, MinAge = TimeSpan.Zero,
                    Note = "Só o cache de páginas. Senhas, histórico e favoritos ficam.",
                    Roots = () => Dirs(firefox).SelectMany(p => Subs(p, "cache2", "startupCache", "thumbnails", "jumpListCache", "shader-cache"))
                });

            // ---------- Aplicativos ----------
            const string apps = "Aplicativos";
            void App(string id, string name, string[] processes, Func<IEnumerable<CleanRoot>> roots, string? note = null, bool on = true)
            {
                if (!roots().Any(r => Directory.Exists(r.Dir))) return;
                Add(new CleanTarget
                {
                    Id = "app-" + id, Group = apps, Name = name, Processes = processes, Roots = roots, Default = on, MinAge = TimeSpan.Zero,
                    Note = note ?? "O app baixa de novo o que precisar."
                });
            }
            App("discord", "Discord", new[] { "Discord", "DiscordPTB", "DiscordCanary" },
                () => new[] { "discord", "discordptb", "discordcanary" }.SelectMany(d => Subs(Path.Combine(Roaming, d), ChromiumCaches)));
            App("teams", "Microsoft Teams", new[] { "ms-teams", "Teams" },
                () => WebView(Path.Combine(Local, @"Packages\MSTeams_8wekyb3d8bbwe\LocalCache\Microsoft\MSTeams\EBWebView"))
                    .Concat(Subs(Path.Combine(Roaming, @"Microsoft\Teams"), ChromiumCaches.Concat(new[] { "tmp" }).ToArray())));
            App("whatsapp", "WhatsApp", new[] { "WhatsApp", "WhatsApp.Root" },
                () => WebView(Path.Combine(Local, @"Packages\5319275A.WhatsAppDesktop_cv1g1gvanyjgm\LocalCache\EBWebView")),
                "Suas conversas ficam. Fotos e vídeos vistos podem ser baixados de novo.");
            App("spotify", "Spotify", new[] { "Spotify" },
                () => Subs(Path.Combine(Local, @"Spotify\Browser"), ChromiumCaches), "Só o cache da interface. As músicas baixadas ficam.");
            App("slack", "Slack", new[] { "slack" }, () => Subs(Path.Combine(Roaming, "Slack"), ChromiumCaches));
            App("vscode", "Visual Studio Code", new[] { "Code" },
                () => Subs(Path.Combine(Roaming, "Code"), ChromiumCaches.Concat(new[] { "CachedData", "CachedExtensionVSIXs", "logs" }).ToArray()));
            App("telegram", "Telegram", new[] { "Telegram" },
                () => Dirs(Path.Combine(Roaming, @"Telegram Desktop\tdata"), "user_data*").SelectMany(d => Subs(d, "cache", "media_cache")),
                "Fotos e vídeos recebidos são baixados de novo da nuvem do Telegram.", false);
            App("obs", "OBS Studio", new[] { "obs64", "obs32" },
                () => Subs(Path.Combine(Roaming, @"obs-studio\plugin_config\obs-browser"), ChromiumCaches).Concat(Subs(Path.Combine(Roaming, "obs-studio"), "logs", "crashes", "profiler_data")),
                "Cache das páginas usadas nas cenas e registros antigos. Cenas, perfis e gravações ficam.");
            App("adobe", "Adobe Premiere e After Effects", new[] { "Adobe Premiere Pro", "AfterFX", "Adobe Media Encoder" },
                () => Subs(Path.Combine(Roaming, @"Adobe\Common"), "Media Cache Files", "Media Cache", "Peak Files"),
                "Prévias de mídia. O projeto demora mais para abrir na próxima vez.", false);

            // ---------- Jogos e vídeo ----------
            const string games = "Jogos e placa de vídeo";
            void Game(string id, string name, string[] processes, Func<IEnumerable<CleanRoot>> roots, string note, bool on, bool admin = false)
            {
                if (!roots().Any(r => Directory.Exists(r.Dir))) return;
                Add(new CleanTarget
                {
                    Id = "jogo-" + id, Group = games, Name = name, Processes = processes, Roots = roots, Note = note, Default = on,
                    NeedsAdmin = admin, MinAge = TimeSpan.Zero
                });
            }
            Game("steam", "Steam", new[] { "steam" }, () => Steam(), "Cache da loja e da comunidade. Jogos e saves ficam.", true);
            Game("epic", "Epic Games", new[] { "EpicGamesLauncher" },
                () => Dirs(Path.Combine(Local, @"EpicGamesLauncher\Saved"), "webcache*").Select(d => new CleanRoot(d))
                    .Concat(One(Local, @"EpicGamesLauncher\Saved\Logs")), "Cache da loja. Jogos e saves ficam.", true);
            Game("battlenet", "Battle.net", new[] { "Battle.net" },
                () => Subs(Path.Combine(Local, "Battle.net"), "Cache", "BrowserCaches"), "Cache do launcher. Jogos ficam.", true);
            Game("ubisoft", "Ubisoft Connect", new[] { "upc", "UbisoftConnect" }, () => Ubisoft(), "Cache da loja e imagens. Jogos e saves ficam.", true);
            Game("ea", "EA app", new[] { "EADesktop", "EALauncher" },
                () => Subs(Path.Combine(Local, @"Electronic Arts\EA Desktop\CEF\BrowserCache\EADesktop"), ChromiumCaches).Concat(One(Local, @"Electronic Arts\EA Desktop\Logs")), "Cache da loja. Jogos e saves ficam.", true);
            Game("sombreadores", "Cache de sombreadores", new string[0], () => Shaders(),
                "Limpe só se um jogo estiver com defeito gráfico: eles travam um pouco até recriar esse cache.", false);
            Game("instaladores-video", "Instaladores antigos do driver de vídeo", new string[0], () => DriverInstallers(),
                "Arquivos que o instalador da NVIDIA ou da AMD deixou para trás.", false, true);

            // ---------- Desenvolvimento ----------
            const string dev = "Desenvolvimento";
            void Dev(string id, string name, Func<IEnumerable<CleanRoot>> roots)
            {
                if (!roots().Any(r => Directory.Exists(r.Dir))) return;
                Add(new CleanTarget
                {
                    Id = "dev-" + id, Group = dev, Name = name, Roots = roots, Default = false,
                    Note = "Os pacotes são baixados de novo na próxima instalação ou compilação."
                });
            }
            Dev("npm", "npm", () => Subs(Path.Combine(Local, "npm-cache"), "_cacache", "_logs"));
            Dev("yarn", "Yarn", () => One(Local, @"Yarn\Cache"));
            Dev("pip", "pip (Python)", () => One(Local, @"pip\cache"));
            Dev("nuget", "NuGet", () => Subs(Path.Combine(Local, "NuGet"), "v3-cache", "plugins-cache"));
            Dev("go", "Go", () => One(Local, "go-build"));
            Dev("cargo", "Cargo (Rust)", () => One(Profile, @".cargo\registry\cache"));
            Dev("gradle", "Gradle", () => One(Profile, @".gradle\caches\build-cache-1"));

            return list;
        }

        // ---------- montagem de caminhos ----------

        private static IEnumerable<CleanRoot> One(string root, string relative) =>
            root.Length == 0 ? new CleanRoot[0] : new[] { new CleanRoot(Path.Combine(root, relative)) };

        private static IEnumerable<CleanRoot> Subs(string root, params string[] names) =>
            names.Select(n => new CleanRoot(Path.Combine(root, n)));

        private static string[] Dirs(string root, string pattern = "*")
        {
            try { return Directory.Exists(root) ? Directory.GetDirectories(root, pattern) : new string[0]; }
            catch { return new string[0]; }
        }

        private static IEnumerable<CleanRoot> ChromiumProfiles(string userData)
        {
            var profiles = Dirs(userData).Where(d =>
            {
                var n = Path.GetFileName(d);
                return n.Same("Default") || n.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase) || n.Same("Guest Profile");
            });
            return Subs(userData, ChromiumCaches).Concat(profiles.SelectMany(p => Subs(p, ChromiumCaches)));
        }

        private static IEnumerable<CleanRoot> WebView(string root) =>
            Subs(root, ChromiumCaches).Concat(Dirs(root).SelectMany(p => Subs(p, ChromiumCaches)));

        private static IEnumerable<CleanRoot> StoreAppTemps() =>
            Dirs(Path.Combine(Local, "Packages")).SelectMany(p => Subs(p, "TempState", @"AC\INetCache", @"AC\Temp"));

        private static IEnumerable<CleanRoot> Steam()
        {
            var list = new List<CleanRoot>();
            list.AddRange(Subs(Path.Combine(Local, @"Steam\htmlcache"), ChromiumCaches));
            list.AddRange(Subs(Path.Combine(Local, @"Steam\htmlcache\Default"), ChromiumCaches));
            var dir = WindowsRegistry.Instance.GetText(Hive.CurrentUser, @"Software\Valve\Steam", "SteamPath");
            if (!string.IsNullOrEmpty(dir)) list.AddRange(Subs(dir!.Replace('/', '\\'), @"appcache\httpcache", "logs", "dumps"));
            return list;
        }

        /// <summary>Dentro da pasta "cache" também ficam a lista de jogos comprados e as ativações: só entram as partes que ele baixa de novo.</summary>
        private static IEnumerable<CleanRoot> Ubisoft()
        {
            var dir = WindowsRegistry.Instance.GetText(Hive.LocalMachine, @"SOFTWARE\WOW6432Node\Ubisoft\Launcher", "InstallDir") ?? WindowsRegistry.Instance.GetText(Hive.LocalMachine, @"SOFTWARE\Ubisoft\Launcher", "InstallDir");
            return string.IsNullOrEmpty(dir) ? new CleanRoot[0] : Subs(dir!.Replace('/', '\\'), @"cache\http2", @"cache\assets", @"cache\avatars", @"cache\socialfeed", "logs");
        }

        private static IEnumerable<CleanRoot> Shaders() =>
            One(Local, "D3DSCache")
                .Concat(Subs(Path.Combine(Local, "NVIDIA"), "DXCache", "GLCache"))
                .Concat(One(LocalLow, @"NVIDIA\PerDriverVersion\DXCache"))
                .Concat(Subs(Path.Combine(Local, "AMD"), "DxCache", "DxcCache", "VkCache", "GLCache", "OglCache"))
                .Concat(One(LocalLow, @"AMD\DxCache"))
                .Concat(One(LocalLow, @"Intel\ShaderCache"));

        private static IEnumerable<CleanRoot> DriverInstallers()
        {
            var drive = Path.GetPathRoot(Win) ?? @"C:\";
            return One(drive, @"NVIDIA\DisplayDriver")
                .Concat(Dirs(Path.Combine(drive, "AMD")).Select(d => new CleanRoot(d)))
                .Concat(One(Common, @"NVIDIA Corporation\Downloader"));
        }
    }

    /// <summary>Sinais de que o Windows está esperando reiniciar.</summary>
    public static class PendingReboot
    {
        public static bool ForUpdates()
        {
            var r = WindowsRegistry.Instance;
            return r.KeyExists(Hive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired")
                || r.KeyExists(Hive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending");
        }
    }
}
