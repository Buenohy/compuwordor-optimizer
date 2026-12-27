using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    public sealed class GameInfo
    {
        public string Name { get; internal set; } = "";
        /// <summary>De onde veio: Steam, Epic Games, GOG...</summary>
        public string Store { get; internal set; } = "";
        /// <summary>Tudo que roda de dentro desta pasta é o jogo.</summary>
        public string Folder { get; internal set; } = "";
        /// <summary>O programa do jogo, quando se sabe qual é. Serve para o ícone e para as preferências de vídeo.</summary>
        public string? Exe { get; internal set; }
        public long Size { get; internal set; }
        /// <summary>A pessoa pôs na lista à mão.</summary>
        public bool Added { get; internal set; }
        internal string Key => (Exe ?? Folder).TrimEnd('\\').ToLowerInvariant();
    }

    [DataContract]
    internal sealed class EpicManifest
    {
        [DataMember] public string? DisplayName { get; set; }
        [DataMember] public string? InstallLocation { get; set; }
        [DataMember] public string? LaunchExecutable { get; set; }
        [DataMember] public string[]? AppCategories { get; set; }
        [DataMember] public long InstallSize { get; set; }
    }

    /// <summary>
    /// Os jogos instalados, pelas anotações que cada loja deixa no PC e pela lista do próprio Windows. Só lê: não abre nem
    /// muda nada.
    /// </summary>
    public sealed class GameLibrary
    {
        private readonly IRegistryStore _reg;
        private readonly string _common, _local;
        private readonly Func<IEnumerable<string>> _drives;
        private readonly Func<List<InstalledApp>> _installed;
        private volatile List<GameInfo> _list = new();
        private DateTime _readAt = DateTime.MinValue;

        public GameLibrary(IRegistryStore reg) : this(reg, Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            () => DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => d.Name), () => new InstalledAppsService(reg).Desktop()) { }

        internal GameLibrary(IRegistryStore reg, string common, string local, Func<IEnumerable<string>> drives, Func<List<InstalledApp>> installed)
        {
            (_reg, _common, _local, _drives, _installed) = (reg, common, local, drives, installed);
        }

        // Programas que vêm pela Steam e não são jogos: alguns ficam sempre abertos.
        private static readonly HashSet<string> NotGames = new() { "228980", "431960", "250820", "993090", "388080", "629520", "365670", "1905180", "431730", "280680", "1070560", "1391110", "1628350", "1493710", "2180100", "223850", "1163430", "1325860" };

        // Fabricantes sem lista própria: a do Windows diz onde cada jogo está.
        private static readonly string[] Makers = { "Electronic Arts", "EA Swiss", "Riot Games", "Blizzard", "Rockstar Games", "Bethesda", "Wargaming", "Cognosphere", "HoYoverse", "miHoYo", "KRAFTON", "Garena", "Mojang", "Square Enix", "Level Infinite", "Kuro Games", "Gaijin" };
        private static readonly string[] NotTheGame = { "Vanguard", "Launcher", "Social Club", "EA app", "EA Desktop", "Battle.net", "Client", "Origin", "Redistributable", "Link2EA" };

        // O que roda dentro da pasta do jogo, mas não é ele.
        private static readonly string[] Helpers = { "crash", "launcher", "setup", "unins", "redist", "vcredist", "dxsetup", "dxwebsetup", "easyanticheat", "beservice", "battleye", "helper", "webhelper", "cefprocess", "cefsharp", "qtwebengine", "touchup", "activationui", "cleanup", "installer", "updater", "bootstrap", "prereq", "dotnet", "reporter", "eosoverlay", "gamebarpresence", "gamelaunchhelper" };

        // As lojas ficam abertas junto: muitos jogos param quando elas fecham, e a Steam cuida do controle.
        private static readonly HashSet<string> Launchers = new(StringComparer.OrdinalIgnoreCase)
            { "steam", "steamwebhelper", "steamservice", "EpicGamesLauncher", "EpicWebHelper", "EADesktop", "EALauncher", "EABackgroundService", "Origin", "upc", "UbisoftConnect", "UplayWebCore", "Battle.net", "Agent", "RiotClientServices", "RiotClientUx", "GalaxyClient", "GalaxyClient Helper", "XboxPcApp", "GamingServices", "GamingServicesNet", "RockstarService", "Launcher", "SocialClubHelper" };

        internal static bool IsLauncher(string exe) { var n = Path.GetFileName(exe); return Launchers.Contains(n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? n.Substring(0, n.Length - 4) : n); }

        public List<GameInfo> Last => _list;

        /// <summary>Lê tudo de novo. Leva de décimos de segundo a poucos segundos.</summary>
        public List<GameInfo> Read(AppSettings s)
        {
            if (Samples.Games != null) return _list = Samples.Games();
            var found = new List<GameInfo>();
            void Try(string what, Action run) { try { run(); } catch (Exception ex) { Log.Warn("Jogos, " + what + ": " + ex.Message); } }
            Try("Steam", () => Steam(found));
            Try("Epic", () => Epic(found));
            Try("GOG", () => Gog(found));
            Try("Ubisoft", () => Ubisoft(found));
            Try("Xbox", () => Xbox(found));
            Try("instalados", () => Installed(found));
            Try("Roblox", () => { var d = Path.Combine(_local, @"Roblox\Versions"); if (Directory.Exists(d)) found.Add(new GameInfo { Name = "Roblox", Store = "Roblox", Folder = d }); });
            Try("Windows", () => Known(found));
            foreach (var exe in s.GameAdded) if (File.Exists(exe)) found.Add(new GameInfo { Name = NameOf(exe), Store = "Adicionado por você", Folder = Path.GetDirectoryName(exe)!, Exe = exe, Added = true });

            var list = new List<GameInfo>();
            foreach (var g in found.Where(g => g.Folder.Length > 3))
            {
                // O que a pessoa adicionou vale como ela pôs; do resto, a mesma pasta não entra duas vezes.
                if (list.Any(x => x.Key == g.Key || (!g.Added && (Same(x.Folder, g.Folder) || SafePath.Inside(g.Folder, x.Folder))))) continue;
                if (s.GameIgnored.Contains(g.Key, StringComparer.OrdinalIgnoreCase)) continue;
                list.Add(g);
            }
            _readAt = DateTime.UtcNow;
            return _list = list.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>De que jogo é este programa? Relê a lista quando ela está velha, para achar um jogo recém-instalado.</summary>
        public GameInfo? Match(string exe, AppSettings s)
        {
            if (DateTime.UtcNow - _readAt > TimeSpan.FromMinutes(30)) Read(s);
            if (Find(exe) is { } g) return g;
            if (!LooksInstalled(exe) || DateTime.UtcNow - _readAt < TimeSpan.FromMinutes(1)) return null;
            Read(s);
            return Find(exe);
        }

        private GameInfo? Find(string exe)
        {
            if (_list.FirstOrDefault(g => g.Exe != null && Same(g.Exe, exe)) is { } exact) return exact;
            if (IsHelper(exe)) return null;
            return _list.Where(g => !g.Added && SafePath.Inside(exe, g.Folder)).OrderByDescending(g => g.Folder.Length).FirstOrDefault();
        }

        private static bool LooksInstalled(string exe) => exe.Has(@"\steamapps\common\") || exe.Has(@"\Epic Games\") || exe.Has(@"\XboxGames\") || exe.Has(@"\Riot Games\") || exe.Has(@"\Games\") || exe.Has(@"\Jogos\");

        internal static bool IsHelper(string exe) { var n = Path.GetFileNameWithoutExtension(exe); return Helpers.Any(h => n.Has(h)); }

        private static bool Same(string a, string b) => string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

        private static string Clean(string? p) => (p ?? "").Trim().Trim('"').Replace('/', '\\').TrimEnd('\\');

        /// <summary>Nome do programa como o próprio arquivo diz ou, na falta, o nome do arquivo.</summary>
        internal static string NameOf(string exe)
        {
            try
            {
                var v = FileVersionInfo.GetVersionInfo(exe);
                foreach (var n in new[] { v.ProductName, v.FileDescription })
                    if (!string.IsNullOrWhiteSpace(n) && !n!.Has("BootstrapPackagedGame") && !n.Has("Unreal Engine")) return n!.Trim();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return Path.GetFileNameWithoutExtension(exe);
        }

        /// <summary>O programa do jogo, para tirar o ícone: o maior .exe perto da raiz da pasta que não seja um ajudante.</summary>
        public static string? MainExe(GameInfo g)
        {
            if (g.Exe != null) return g.Exe;
            var best = (Path: (string?)null, Size: 0L);
            var level = new List<string> { g.Folder };
            int seen = 0;
            for (int depth = 0; depth < 5 && level.Count > 0; depth++)
            {
                var next = new List<string>();
                foreach (var d in level)
                {
                    if (++seen > 1500) return best.Path;
                    try
                    {
                        foreach (var f in new DirectoryInfo(d).GetFiles("*.exe")) if (f.Length > best.Size && !IsHelper(f.FullName)) best = (f.FullName, f.Length);
                        next.AddRange(Directory.GetDirectories(d));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
                level = next;
            }
            return best.Path;
        }

        // ---------- cada loja ----------

        private void Steam(List<GameInfo> list)
        {
            var home = Clean(_reg.GetText(Hive.CurrentUser, @"Software\Valve\Steam", "SteamPath") ?? _reg.GetText(Hive.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"));
            if (home.Length == 0) return;
            var libraries = new List<string> { home };
            var file = Path.Combine(home, @"steamapps\libraryfolders.vdf");
            if (File.Exists(file))
                foreach (var l in Vdf.Parse(File.ReadAllText(file)).Items.SelectMany(b => b.Items).Where(l => int.TryParse(l.Name, out _)))
                    libraries.Add(Clean(l.Value ?? l.Text("path"))); // até 2021 era só o caminho; depois virou um bloco
            foreach (var dir in libraries.Where(l => l.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Select(l => Path.Combine(l, "steamapps")).Where(Directory.Exists))
                foreach (var f in Directory.GetFiles(dir, "appmanifest_*.acf"))
                    try
                    {
                        var app = Vdf.Parse(File.ReadAllText(f))["AppState"];
                        var folder = Path.Combine(dir, "common", app?.Text("installdir") ?? "");
                        if (app == null || NotGames.Contains(app.Text("appid")) || app.Text("name").Has("Dedicated Server") || app.Text("name").Has("Soundtrack") || !Directory.Exists(folder)) continue;
                        list.Add(new GameInfo { Name = app.Text("name"), Store = "Steam", Folder = folder, Size = long.TryParse(app.Text("SizeOnDisk"), out var n) ? n : 0 });
                    }
                    catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException) { Log.Warn(Path.GetFileName(f) + ": " + ex.Message); }
        }

        private void Epic(List<GameInfo> list)
        {
            var dir = Path.Combine(_common, @"Epic\EpicGamesLauncher\Data\Manifests");
            if (!Directory.Exists(dir)) return;
            foreach (var f in Directory.GetFiles(dir, "*.item"))
            {
                var m = Json.Load<EpicManifest>(f);
                var folder = Clean(m?.InstallLocation);
                if (m == null || folder.Length == 0 || string.IsNullOrWhiteSpace(m.LaunchExecutable) || !Directory.Exists(folder)) continue; // sem programa: é um extra do jogo
                if (m.AppCategories is { Length: > 0 } c && !c.Any(x => x.Same("games"))) continue; // o Unreal Engine e os complementos dele
                var exe = Path.Combine(folder, Clean(m.LaunchExecutable));
                list.Add(new GameInfo { Name = m.DisplayName.Or(Path.GetFileName(folder)), Store = "Epic Games", Folder = folder, Exe = File.Exists(exe) ? exe : null, Size = m.InstallSize });
            }
        }

        private void Gog(List<GameInfo> list)
        {
            foreach (var root in new[] { @"SOFTWARE\WOW6432Node\GOG.com\Games", @"SOFTWARE\GOG.com\Games" })
                foreach (var id in _reg.SubKeys(Hive.LocalMachine, root))
                {
                    string T(string n) => _reg.GetText(Hive.LocalMachine, root + "\\" + id, n) ?? "";
                    var folder = Clean(T("path"));
                    if (T("dependsOn").Length > 0 || !Directory.Exists(folder)) continue; // expansão de outro jogo
                    var exe = Clean(T("exe"));
                    list.Add(new GameInfo { Name = T("gameName").Or(Path.GetFileName(folder)), Store = "GOG", Folder = folder, Exe = File.Exists(exe) ? exe : null });
                }
        }

        private void Ubisoft(List<GameInfo> list)
        {
            foreach (var root in new[] { @"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs", @"SOFTWARE\Ubisoft\Launcher\Installs" })
                foreach (var id in _reg.SubKeys(Hive.LocalMachine, root))
                    if (Clean(_reg.GetText(Hive.LocalMachine, root + "\\" + id, "InstallDir")) is { Length: > 0 } folder && Directory.Exists(folder))
                        list.Add(new GameInfo { Name = Path.GetFileName(folder), Store = "Ubisoft", Folder = folder });
        }

        private void Xbox(List<GameInfo> list)
        {
            foreach (var drive in _drives())
            {
                var root = Path.Combine(drive, "XboxGames");
                if (!Directory.Exists(root)) continue;
                foreach (var d in Directory.GetDirectories(root))
                    if (File.Exists(Path.Combine(d, @"Content\MicrosoftGame.config"))) list.Add(new GameInfo { Name = Path.GetFileName(d), Store = "Xbox", Folder = d });
            }
        }

        private void Installed(List<GameInfo> list)
        {
            foreach (var a in _installed())
            {
                if (a.Folder == null || !Makers.Any(m => a.Company.Has(m)) || NotTheGame.Any(n => a.Name.Has(n)) || !Directory.Exists(a.Folder)) continue;
                var store = a.Company.Has("Electronic Arts") || a.Company.Has("EA Swiss") ? "EA" : a.Company.Has("Riot") ? "Riot Games" : a.Company.Has("Blizzard") ? "Battle.net" : a.Company;
                list.Add(new GameInfo { Name = a.Name, Store = store, Folder = a.Folder, Size = a.Size });
            }
        }

        /// <summary>O Windows anota os programas que tratou como jogo, venham de onde vierem.</summary>
        private void Known(List<GameInfo> list)
        {
            const string root = @"System\GameConfigStore\Children";
            foreach (var id in _reg.SubKeys(Hive.CurrentUser, root))
            {
                var exe = Clean(_reg.GetText(Hive.CurrentUser, root + "\\" + id, "MatchedExeFullPath"));
                if (exe.Length == 0 || IsHelper(exe) || !File.Exists(exe)) continue;
                var name = Path.GetFileNameWithoutExtension(exe);
                // O Java roda o Minecraft e também qualquer outra coisa.
                if (name.Same("java") || name.Same("javaw")) { if (exe.Has("minecraft")) list.Add(new GameInfo { Name = "Minecraft", Store = "Windows", Folder = Path.GetDirectoryName(exe)!, Exe = exe }); continue; }
                list.Add(new GameInfo { Name = NameOf(exe), Store = "Windows", Folder = Path.GetDirectoryName(exe)!, Exe = exe });
            }
        }
    }
}
