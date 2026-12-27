using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    public sealed class InstalledApp
    {
        public string Id { get; internal set; } = "";
        public string Name { get; internal set; } = "";
        public string Company { get; internal set; } = "";
        public string Version { get; internal set; } = "";
        public long Size { get; internal set; }
        public DateTime? Installed { get; internal set; }
        public bool IsStore { get; internal set; }
        public string? Icon { get; internal set; }
        public string? Folder { get; internal set; }
        internal string Command = "";
        internal Hive Hive;
        internal string KeyPath = "";
        internal string PackageFullName = "";
        public bool NeedsAdmin { get; internal set; }
    }

    public sealed class Leftover
    {
        public string Path { get; internal set; } = "";
        public long Size { get; internal set; }
        public bool Selected { get; set; } = true;
    }

    /// <summary>Programas instalados, desinstalação e restos que sobram depois dela.</summary>
    public sealed class InstalledAppsService
    {
        private const string Uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        private const string Uninstall32 = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";
        private readonly IRegistryStore _reg;

        public InstalledAppsService(IRegistryStore reg) { _reg = reg; }

        public List<InstalledApp> Desktop()
        {
            var list = new List<InstalledApp>();
            Read(list, Hive.LocalMachine, Uninstall);
            Read(list, Hive.LocalMachine, Uninstall32);
            Read(list, Hive.CurrentUser, Uninstall);
            // O mesmo programa às vezes aparece nas listas de 32 e de 64 bits.
            return list.GroupBy(a => (a.Name + "|" + a.Version).ToLowerInvariant()).Select(g => g.OrderByDescending(a => a.Size).First())
                .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private void Read(List<InstalledApp> list, Hive hive, string root)
        {
            foreach (var sub in _reg.SubKeys(hive, root))
            {
                var key = root + "\\" + sub;
                var name = _reg.GetText(hive, key, "DisplayName");
                if (string.IsNullOrWhiteSpace(name)) continue;
                if (_reg.GetInt(hive, key, "SystemComponent") == 1) continue; // peça interna, o Windows também esconde
                if (!string.IsNullOrEmpty(_reg.GetText(hive, key, "ParentKeyName"))) continue; // atualização de outro programa
                var release = _reg.GetText(hive, key, "ReleaseType") ?? "";
                if (release.Has("Update") || release.Has("Hotfix")) continue;
                var command = _reg.GetText(hive, key, "UninstallString");
                if (string.IsNullOrWhiteSpace(command)) continue;
                bool msi = _reg.GetInt(hive, key, "WindowsInstaller") == 1 || command!.Has("msiexec");
                if (msi && Guid.TryParse(sub, out _)) command = "MsiExec.exe /X" + sub;
                DateTime? when = DateTime.TryParseExact(_reg.GetText(hive, key, "InstallDate"), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
                var folder = Unquote(_reg.GetText(hive, key, "InstallLocation"));
                list.Add(new InstalledApp
                {
                    Id = $"{hive}|{key}", Name = name!.Trim(), Company = (_reg.GetText(hive, key, "Publisher") ?? "").Trim(),
                    Version = (_reg.GetText(hive, key, "DisplayVersion") ?? "").Trim(),
                    Size = Math.Max(0L, _reg.GetInt(hive, key, "EstimatedSize") ?? 0) * 1024,
                    Installed = when, Command = command!, Hive = hive, KeyPath = key,
                    Icon = IconPath(_reg.GetText(hive, key, "DisplayIcon")), Folder = folder.Length > 0 ? folder : null,
                    NeedsAdmin = hive == Hive.LocalMachine
                });
            }
        }

        private static string Unquote(string? s) => Environment.ExpandEnvironmentVariables(s ?? "").Trim().Trim('"').TrimEnd('\\');

        /// <summary>"C:\App\app.exe",0 vira C:\App\app.exe</summary>
        internal static string? IconPath(string? s)
        {
            var p = Environment.ExpandEnvironmentVariables(s ?? "").Trim();
            if (p.Length == 0) return null;
            var comma = p.LastIndexOf(',');
            if (comma > 0 && int.TryParse(p.Substring(comma + 1).Trim(), out _)) p = p.Substring(0, comma);
            return p.Trim().Trim('"');
        }

        /// <summary>Apps da Microsoft Store. Só os que o Windows permite remover.</summary>
        public async Task<List<InstalledApp>> Store(CancellationToken ct = default)
        {
            if (Samples.StoreApps != null) return Samples.StoreApps();
            if (!WindowsVersion.Current.Is10) return new List<InstalledApp>();
            const string script = @"
Get-AppxPackage -PackageTypeFilter Main | Where-Object { -not $_.IsFramework -and -not $_.NonRemovable -and $_.SignatureKind -ne 'System' } | ForEach-Object {
  '{0}|{1}|{2}|{3}|{4}' -f $_.PackageFullName, $_.PackageFamilyName, $_.Version, $_.InstallLocation, $_.Publisher
}";
            var list = new List<InstalledApp>();
            RunResult r;
            try { r = await Runner.PowerShell(script, ct, 60_000); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.Warn("Apps da Store: " + ex.Message); return list; }
            foreach (var line in r.Output.Split('\n'))
            {
                var p = line.Trim().Split('|');
                if (p.Length < 5 || p[0].Length == 0) continue;
                list.Add(new InstalledApp
                {
                    Id = "loja|" + p[0], IsStore = true, PackageFullName = p[0], Name = StoreNames.Friendly(_reg, p[1]), Version = p[2],
                    Folder = p[3].Length > 0 ? p[3] : null, Company = PublisherName(p[4])
                });
            }
            return list.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>CN=Microsoft Corporation, O=... vira Microsoft Corporation. Códigos sem nome ficam de fora.</summary>
        internal static string PublisherName(string subject)
        {
            var org = subject.Split(',').Select(x => x.Trim()).FirstOrDefault(x => x.StartsWith("O=", StringComparison.OrdinalIgnoreCase));
            var cn = subject.Split(',').Select(x => x.Trim()).FirstOrDefault(x => x.StartsWith("CN=", StringComparison.OrdinalIgnoreCase));
            var name = (org ?? cn ?? "").Split(new[] { '=' }, 2).Last().Trim('"', ' ');
            return Guid.TryParse(name, out _) ? "" : name;
        }

        /// <summary>
        /// Abre o desinstalador do próprio programa e espera ele terminar.
        /// Devolve true se o programa saiu da lista do Windows.
        /// </summary>
        public Task<bool> Remove(InstalledApp app, CancellationToken ct) => Task.Run(async () =>
        {
            if (app.IsStore)
            {
                if (app.PackageFullName.Any(c => !(char.IsLetterOrDigit(c) || c is '.' or '_' or '-' or '~'))) throw new ArgumentException("Nome de pacote inválido.");
                var r = await Runner.PowerShell($"Remove-AppxPackage -Package '{app.PackageFullName}'", ct, 180_000);
                if (!r.Ok) throw new InvalidOperationException("O Windows recusou remover o app. " + FirstLine(r.Error));
                StoreNames.Reset();
                return true;
            }

            var (exe, args) = CommandLine.Split(app.Command);
            exe = CommandLine.FullPath(exe);
            if (exe.IndexOf('\\') >= 0 && !File.Exists(exe)) throw new FileNotFoundException("O desinstalador não existe mais. O programa já deve ter sido apagado à mão.", exe);
            Log.Info($"Desinstalando {app.Name}: {exe} {args}");
            using (var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true }))
                p?.WaitForExit();
            // Muitos desinstaladores abrem uma segunda janela e o primeiro processo já termina.
            // Enquanto o programa estiver na lista e houver um desinstalador aberto, continua esperando.
            for (int i = 0; i < 600 && StillThere(app); i++)
            {
                ct.ThrowIfCancellationRequested();
                if (i > 6 && !UninstallerOpen()) break;
                await Task.Delay(1000, ct);
            }
            return !StillThere(app);
        }, ct);

        private bool StillThere(InstalledApp app) => !string.IsNullOrEmpty(_reg.GetText(app.Hive, app.KeyPath, "DisplayName"));

        private static bool UninstallerOpen() => Process.GetProcesses().Any(p =>
        {
            using (p)
            {
                var n = p.ProcessName;
                return n.StartsWith("unins", StringComparison.OrdinalIgnoreCase) || n.StartsWith("Un_", StringComparison.OrdinalIgnoreCase) ||
                       n.StartsWith("Au_", StringComparison.OrdinalIgnoreCase) || n.StartsWith("Bu_", StringComparison.OrdinalIgnoreCase) || n.Has("uninstall");
            }
        });

        private static string FirstLine(string s) => s.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";

        /// <summary>
        /// Procura pastas que ficaram depois da desinstalação. Só entram pastas cujo nome é exatamente o do programa
        /// (ou a pasta onde ele estava instalado), e nunca se outro programa instalado mora lá dentro.
        /// </summary>
        public Task<List<Leftover>> FindLeftovers(InstalledApp app, CancellationToken ct) => Task.Run(() =>
        {
            var found = new Dictionary<string, Leftover>(StringComparer.OrdinalIgnoreCase);
            if (app.IsStore) return new List<Leftover>();
            var others = Desktop().Where(o => o.Id != app.Id).ToList();
            var names = Names(app);
            var roots = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs")
            }.Where(r => r.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            void Try(string dir)
            {
                ct.ThrowIfCancellationRequested();
                if (found.ContainsKey(dir) || !Directory.Exists(dir) || !SafePath.CanEmpty(dir)) return;
                if (others.Any(o => o.Folder != null && (SafePath.Inside(o.Folder, dir) || SafePath.Inside(dir, o.Folder)))) return;
                found[dir] = new Leftover { Path = dir, Size = FileWalker.Files(dir, true, null, ct).Sum(f => f.Size) };
            }

            if (app.Folder != null && roots.Any(r => SafePath.Inside(app.Folder, r))) Try(app.Folder);
            var company = Simple(app.Company);
            foreach (var root in roots)
                foreach (var n in names)
                {
                    Try(Path.Combine(root, n));
                    if (company.Length > 2) Try(Path.Combine(root, company, n));
                }
            return found.Values.OrderByDescending(l => l.Size).ToList();
        }, ct);

        private static readonly HashSet<string> TooGeneric = new(StringComparer.OrdinalIgnoreCase)
        {
            "Microsoft", "Windows", "Google", "Common Files", "Adobe", "Intel", "NVIDIA", "NVIDIA Corporation", "AMD", "Programs", "Temp", "Packages", "Java", "Mozilla", "Steam",
            "Epic Games", "Ubisoft", "EA Games", "Apps", "App", "Games", "Tools", "Driver", "Drivers", "Setup", "Update", "Data", "Launcher", "Client", "Studio", "Player"
        };

        internal static List<string> Names(InstalledApp app)
        {
            var list = new List<string>();
            void Add(string n) { n = Simple(n); if (n.Length >= 4 && !TooGeneric.Contains(n) && !list.Contains(n, StringComparer.OrdinalIgnoreCase)) list.Add(n); }
            Add(app.Name);
            // "App 3.2.1 (64-bit)" -> "App"
            var cut = System.Text.RegularExpressions.Regex.Replace(app.Name, @"\s*(\(.*?\)|\bv?\d+(\.\d+)+\b|\b(64|32)[- ]?bits?\b|\bx64\b|\bx86\b)\s*", " ").Trim(' ', '-');
            Add(cut);
            if (app.Folder != null) Add(Path.GetFileName(app.Folder));
            return list;
        }

        private static string Simple(string n)
        {
            n = n.Trim().TrimEnd('.', ' ');
            return n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ? "" : n;
        }
    }

    public sealed class DefaultAppItem
    {
        public string Type { get; internal set; } = "";
        public string App { get; internal set; } = "";
        public string Icon { get; internal set; } = "file";
        internal string Assoc = "";
        public bool Missing { get; internal set; }
    }

    public sealed class RegisteredApp
    {
        public string Name { get; internal set; } = "";
        public bool PerUser { get; internal set; }
        /// <summary>"Firefox-308046B0AF4A39CB" aparece como "Firefox".</summary>
        public string Title => System.Text.RegularExpressions.Regex.Replace(Name, @"[-.][0-9A-F]{8,}$", "");
    }

    /// <summary>
    /// Mostra qual programa abre cada tipo de arquivo. O Windows só deixa a própria tela de Configurações
    /// trocar isso (o driver UCPD bloqueia outros programas), então o app abre a tela já no lugar certo.
    /// </summary>
    public static class DefaultApps
    {
        public static List<DefaultAppItem> Read() => Samples.Defaults?.Invoke() ?? new (string Type, string Assoc, string Icon)[]
        {
            ("Navegador", "https", "globe"), ("E-mail", "mailto", "envelope-simple"), ("PDF", ".pdf", "file-pdf"),
            ("Fotos (JPG)", ".jpg", "image"), ("Imagens (PNG)", ".png", "images"), ("Vídeo (MP4)", ".mp4", "film-strip"),
            ("Vídeo (MKV)", ".mkv", "video-camera"), ("Música (MP3)", ".mp3", "music-note"), ("Texto (TXT)", ".txt", "file-text"), ("Compactados (ZIP)", ".zip", "file-zip")
        }.Select(x =>
        {
            var app = Query(x.Assoc);
            return new DefaultAppItem { Type = x.Type, Assoc = x.Assoc, Icon = x.Icon, App = app ?? "Nenhum programa definido", Missing = app == null };
        }).ToList();

        internal static string? Query(string assoc)
        {
            try
            {
                uint flags = assoc[0] == '.' ? 0u : 0x1000u; // 0x1000: é um protocolo, como https
                uint size = 260;
                var sb = new System.Text.StringBuilder((int)size);
                // 4 = nome amigável do programa
                return Native.AssocQueryString(flags, 4, assoc, "open", sb, ref size) == 0 && sb.Length > 0 ? sb.ToString() : null;
            }
            catch (Exception ex) { Log.Warn("AssocQueryString: " + ex.Message); return null; }
        }

        /// <summary>Programas que se registraram como opção para abrir arquivos e links.</summary>
        public static List<RegisteredApp> Registered(IRegistryStore reg)
        {
            var list = new List<RegisteredApp>();
            void Add(Hive hive, bool user)
            {
                foreach (var n in reg.ValueNames(hive, @"SOFTWARE\RegisteredApplications"))
                {
                    // Pacotes da Store aparecem com nome de código; esses a pessoa encontra na tela geral.
                    if (n.Length == 0 || n.StartsWith("AppX", StringComparison.OrdinalIgnoreCase) || n.Has("_") || list.Any(x => x.Name.Same(n))) continue;
                    if (n.Same("Windows Address Book") || n.Same("Windows Search") || n.Same("Paint") || n.StartsWith("Windows Disc", StringComparison.OrdinalIgnoreCase)) continue;
                    list.Add(new RegisteredApp { Name = n, PerUser = user });
                }
            }
            Add(Hive.CurrentUser, true);
            Add(Hive.LocalMachine, false);
            return list.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>Abre a tela "Aplicativos padrão" do Windows, direto na página do programa quando possível.</summary>
        public static void OpenSettings(RegisteredApp? app = null)
        {
            var uri = "ms-settings:defaultapps";
            if (app != null && WindowsVersion.Current.Is11)
                uri += (app.PerUser ? "?registeredAppUser=" : "?registeredAppMachine=") + Uri.EscapeDataString(app.Name);
            Runner.TryOpen(uri);
        }
    }
}
