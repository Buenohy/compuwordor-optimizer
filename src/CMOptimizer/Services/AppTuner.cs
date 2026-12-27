using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>Uma opção de um programa: abrir com o Windows, usar a placa de vídeo, rodar em segundo plano.</summary>
    public sealed class AppTune
    {
        public string Title { get; internal set; } = "";
        public string Text { get; internal set; } = "";
        /// <summary>O desenho sai do assunto da opção, igual em todos os programas.</summary>
        public string Icon => Title.Has("Windows") ? "rocket-launch" : Title.Has("placa de vídeo") ? "graphics-card" : Title.Has("fechado") || Title.Has("fechar") ? "stack" : Title.Has("memória") || Title.Has("suspensão") ? "memory" : Title.Has("clique") ? "lightning"
            : Title.Has("dados") || Title.Has("histórico") ? "eye-slash" : Title.Has("ofertas") ? "megaphone" : Title.Has("Painel") ? "game-controller" : "sliders-horizontal";
        /// <summary>O estado sugerido, ou nulo quando depende de gosto.</summary>
        public bool? Recommended { get; internal set; }
        public bool NeedsAdmin { get; internal set; }
        /// <summary>O programa grava as opções ao sair: aberto, passaria por cima da mudança.</summary>
        public bool CloseFirst { get; internal set; }
        internal Func<bool?> Read = () => null;
        internal Action<bool> Write = _ => { };

        /// <summary>Ligada, desligada ou nulo quando não deu para ler.</summary>
        public bool? On { get { try { return Read(); } catch (Exception ex) { Log.Warn(Title + ": " + ex.Message); return null; } } }
    }

    public sealed class TunedApp
    {
        public string Id { get; internal set; } = "";
        public string Name { get; internal set; } = "";
        public string? Exe { get; internal set; }
        /// <summary>Desenho para quando o programa não tem ícone próprio.</summary>
        public string Glyph { get; internal set; } = "app-window";
        /// <summary>Nomes dos processos, sem .exe.</summary>
        public string[] Processes { get; internal set; } = new string[0];
        public CleanTarget? Cache { get; internal set; }
        public List<AppTune> Tunes { get; } = new();
        /// <summary>Como pedir para o programa sair por conta própria, quando ele aceita isso.</summary>
        internal Action? Leave;
        /// <summary>Um aviso sobre as opções deste programa.</summary>
        public string? Note { get; internal set; }
        public bool Open => Processes.Any(ProcessNames.IsRunning);
        /// <summary>Opções diferentes do sugerido.</summary>
        public List<AppTune> ToDo => Tunes.Where(t => t.Recommended is { } r && t.On is { } now && now != r).ToList();
    }

    /// <summary>
    /// Os programas mais comuns, com o cache que dá para apagar e as opções de cada um que pesam no PC. Usa só o que o
    /// próprio programa lê: a inicialização do Windows, o arquivo de preferências dele ou as políticas documentadas.
    /// </summary>
    public sealed class AppTuner
    {
        private const string ChromePolicy = @"SOFTWARE\Policies\Google\Chrome", EdgePolicy = @"SOFTWARE\Policies\Microsoft\Edge";
        private readonly AppServices _s;
        private readonly string _local, _roaming;

        public AppTuner(AppServices s) : this(s, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)) { }

        internal AppTuner(AppServices s, string local, string roaming)
        {
            (_s, _local, _roaming) = (s, local, roaming);
            s.History.CustomUndo["arquivo-app"] = (target, old) => FileOption.Write(target, old == FileOption.Missing ? null : old);
        }

        /// <summary>Só os que estão neste PC. Lê arquivos e o Registro: chame fora da linha de execução da tela.</summary>
        public List<TunedApp> Read(bool measure, System.Threading.CancellationToken ct = default)
        {
            var clean = CleanCatalog.Build();
            var start = _s.Startup.Apps();
            var list = new List<TunedApp>();

            void App(string id, string name, string? cache, string glyph, string[] processes, string? exe, Action<TunedApp>? more = null, params string[] startup)
            {
                var target = cache == null ? null : clean.FirstOrDefault(t => t.Id == cache);
                if (exe == null && target == null) return;
                var a = new TunedApp { Id = id, Name = name, Exe = exe, Glyph = glyph, Processes = processes, Cache = target };
                var item = start.FirstOrDefault(i => startup.Any(x => i.ValueName.Same(x) || i.Name.Same(x)) || (i.Exe != null && processes.Any(p => Path.GetFileNameWithoutExtension(i.Exe).Same(p))) || (i.IsStoreApp && startup.Any(x => i.Command.Has(x))));
                if (item != null) a.Tunes.Add(new AppTune
                {
                    Title = "Abrir junto com o Windows", Text = "Fechado, ele só gasta memória quando você abrir.", NeedsAdmin = item.NeedsAdmin,
                    Read = () => item.Enabled, Write = on => _s.Startup.SetEnabled(item, on)
                });
                if (exe != null) more?.Invoke(a); // desinstalado, só o cache que sobrou interessa
                list.Add(a);
            }

            App("chrome", "Google Chrome", "nav-chrome", "browser", new[] { "chrome" }, Registered("chrome.exe"), a =>
            {
                a.Note = "Depois do primeiro ajuste, o Chrome mostra \"Gerenciado pela sua organização\". É por causa daqui, e some quando você volta tudo ao padrão.";
                Policy(a, "chrome", ChromePolicy, "BackgroundModeEnabled", "Continuar aberto depois de fechado", "Extensões e apps do Chrome seguem rodando com todas as janelas fechadas.", false);
                Policy(a, "chrome", ChromePolicy, "HighEfficiencyModeEnabled", "Economia de memória", "As guias que você não usa há um tempo liberam a memória e recarregam quando você volta.", true, on: 1, off: 0, missing: false);
                Policy(a, "chrome", ChromePolicy, "HardwareAccelerationModeEnabled", "Usar a placa de vídeo", "Deixa vídeo e páginas mais leves para o processador. Desligue só se o Chrome piscar ou atrapalhar um jogo.", null);
                Policy(a, "chrome", ChromePolicy, "NetworkPredictionOptions", "Carregar páginas antes do clique", "Abre links mais rápido, mas baixa páginas que você talvez não visite.", null, on: 0, off: 2);
                Policy(a, "chrome", ChromePolicy, "MetricsReportingEnabled", "Enviar dados de uso ao Google", "Estatísticas e relatórios de falha do navegador.", false);
            }, "GoogleChromeAutoLaunch");
            App("edge", "Microsoft Edge", "nav-edge", "browser", new[] { "msedge" }, Registered("msedge.exe"), a =>
            {
                a.Note = "Depois do primeiro ajuste, o Edge mostra \"Seu navegador é gerenciado pela organização\". É por causa daqui, e some quando você volta tudo ao padrão.";
                FromTweak(a, "edge-segundo-plano", "Continuar aberto depois de fechado", "O Edge abre junto com o Windows e segue rodando com todas as janelas fechadas.");
                Policy(a, "edge", EdgePolicy, "SleepingTabsEnabled", "Guias em suspensão", "As guias que você não usa há um tempo param e devolvem memória.", true);
                Policy(a, "edge", EdgePolicy, "HardwareAccelerationModeEnabled", "Usar a placa de vídeo", "Deixa vídeo e páginas mais leves para o processador. Desligue só se o Edge piscar ou atrapalhar um jogo.", null);
                Policy(a, "edge", EdgePolicy, "NetworkPredictionOptions", "Carregar páginas antes do clique", "Abre links mais rápido, mas baixa páginas que você talvez não visite.", null, on: 0, off: 2);
                Policy(a, "edge", EdgePolicy, "PersonalizationReportingEnabled", "Usar seu histórico para anúncios e notícias", "O Edge envia os sites visitados à Microsoft para personalizar o que mostra.", false);
            }, "MicrosoftEdgeAutoLaunch");
            App("brave", "Brave", "nav-brave", "browser", new[] { "brave" }, Registered("brave.exe"));
            App("firefox", "Firefox", "nav-firefox", "browser", new[] { "firefox" }, Registered("firefox.exe"));
            App("opera", "Opera", clean.Any(t => t.Id == "nav-opera-gx") ? "nav-opera-gx" : "nav-opera", "browser", new[] { "opera" }, Registered("opera.exe") ?? Exists(Path.Combine(_local, @"Programs\Opera GX\opera.exe")) ?? Exists(Path.Combine(_local, @"Programs\Opera\opera.exe")), null, "Opera Browser Assistant", "Opera GX Browser Assistant");
            App("vivaldi", "Vivaldi", "nav-vivaldi", "browser", new[] { "vivaldi" }, Registered("vivaldi.exe"));

            var discord = Newest(Path.Combine(_local, "Discord"), "app-*", "Discord.exe");
            App("discord", "Discord", "app-discord", "headset", new[] { "Discord" }, discord, a =>
            {
                var file = Path.Combine(_roaming, @"discord\settings.json");
                Option(a, "discord", FileOption.JsonTarget(file, "enableHardwareAcceleration"), "Usar a placa de vídeo", "Desligar libera um pouco da placa para o jogo. Em troca, chamadas com vídeo gastam mais processador.", null, "true", "false", true);
                Option(a, "discord", FileOption.JsonTarget(file, "MINIMIZE_TO_TRAY"), "Continuar aberto ao fechar a janela", "O X esconde o Discord ao lado do relógio, e ele segue recebendo mensagens.", null, "true", "false", true);
            }, "Discord");
            App("steam", "Steam", "jogo-steam", "game-controller", new[] { "steam" }, SteamExe(), a =>
            {
                a.Leave = () => Runner.TryOpen(a.Exe!, "-shutdown");
                if (SteamUserConfig() is not { } file) return;
                Option(a, "steam", FileOption.VdfTarget(file, "UserLocalConfigStore", "system", "EnableGameOverlay"), "Painel da Steam por cima do jogo", "É o que abre com Shift + Tab. Desligar economiza memória, mas some o convite de amigos e a loja dentro do jogo.", null, "1", "0", true);
                Option(a, "steam", FileOption.VdfTarget(file, "UserLocalConfigStore", "News", "NotifyAvailableGames"), "Janela de ofertas ao abrir", "Os anúncios de lançamentos e promoções que aparecem por cima da biblioteca.", false, "1", "0", true);
            }, "Steam");
            App("epic", "Epic Games", "jogo-epic", "game-controller", new[] { "EpicGamesLauncher" }, Uninstall("Epic Games Launcher", @"Launcher\Portal\Binaries\Win64\EpicGamesLauncher.exe"), null, "EpicGamesLauncher");
            App("ea", "EA app", "jogo-ea", "game-controller", new[] { "EADesktop", "EALauncher" }, Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Electronic Arts\EA Desktop\EA Desktop\EADesktop.exe")), null, "EADM", "EA Desktop", "EALauncher");
            App("ubisoft", "Ubisoft Connect", "jogo-ubisoft", "game-controller", new[] { "upc", "UbisoftConnect" }, UbisoftExe(), null, "Ubisoft Connect", "Uplay");
            App("battlenet", "Battle.net", "jogo-battlenet", "game-controller", new[] { "Battle.net" }, Uninstall("Battle.net", "Battle.net.exe"), null, "Battle.net");

            App("spotify", "Spotify", "app-spotify", "music-notes", new[] { "Spotify" }, Exists(Path.Combine(_roaming, @"Spotify\Spotify.exe")), a =>
            {
                var file = Path.Combine(_roaming, @"Spotify\prefs");
                if (File.Exists(file)) Option(a, "spotify", FileOption.PrefsTarget(file, "ui.hardware_acceleration"), "Usar a placa de vídeo", "Desligar libera um pouco da placa para o jogo; as animações do Spotify ficam mais duras.", null, "true", "false", true);
            }, "Spotify", "SpotifyAB");
            App("whatsapp", "WhatsApp", "app-whatsapp", "broadcast", new[] { "WhatsApp", "WhatsApp.Root" }, null, null, "WhatsAppDesktop");
            App("teams", "Microsoft Teams", "app-teams", "video-camera", new[] { "ms-teams", "Teams" }, null, null, "MSTeams", "com.squirrel.Teams.Teams");
            App("slack", "Slack", "app-slack", "broadcast", new[] { "slack" }, Newest(Path.Combine(_local, "slack"), "app-*", "slack.exe"), null, "com.squirrel.slack.slack");
            App("obs", "OBS Studio", "app-obs", "video-camera", new[] { "obs64", "obs32" }, Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"obs-studio\bin\64bit\obs64.exe")));
            App("onedrive", "OneDrive", null, "cloud", new[] { "OneDrive" }, Exists(Path.Combine(_local, @"Microsoft\OneDrive\OneDrive.exe")) ?? Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Microsoft OneDrive\OneDrive.exe")), null, "OneDrive");

            list.RemoveAll(a => a.Cache == null && a.Tunes.Count == 0);
            if (measure) foreach (var a in list.Where(a => a.Cache != null)) { ct.ThrowIfCancellationRequested(); Cleaner.Scan(a.Cache!, ct); }
            return list;
        }

        /// <summary>Muda uma opção, sempre pelo histórico.</summary>
        public void Set(AppTune t, bool on) => t.Write(on);

        // ---------- peças ----------

        private void Policy(TunedApp a, string app, string path, string name, string title, string text, bool? recommended, int on = 1, int off = 0, bool missing = true)
        {
            a.Tunes.Add(new AppTune
            {
                Title = title, Text = text, Recommended = recommended, NeedsAdmin = true,
                Read = () => _s.Registry.GetInt(Hive.LocalMachine, path, name) is { } v ? v != off : missing,
                Write = wanted => _s.History.Apply($"app:{app}:{name}", $"{a.Name}, {title.ToLower(Fmt.Culture)}: " + (wanted ? "ligado" : "desligado"),
                    // No padrão do navegador não fica política nenhuma, e o aviso de "gerenciado" some.
                    tx => tx.Put(Hive.LocalMachine, path, name, wanted == missing ? null : RegValue.D(wanted ? on : off)))
            });
        }

        private void FromTweak(TunedApp a, string id, string title, string text)
        {
            if (_s.Tweaks.Toggle(id) is not { } t) return;
            a.Tunes.Add(new AppTune { Title = title, Text = text, Recommended = t.Recommended, NeedsAdmin = t.NeedsAdmin, Read = () => t.Read(_s.Registry) != TweakState.Off, Write = on => _s.Tweaks.Set(t, on) });
        }

        private void Option(TunedApp a, string app, string target, string title, string text, bool? recommended, string on, string off, bool missing)
        {
            if (!FileOption.Exists(target)) return;
            a.Tunes.Add(new AppTune
            {
                Title = title, Text = text, Recommended = recommended, CloseFirst = true,
                Read = () => FileOption.Read(target) is { } v ? v != off : missing,
                Write = wanted =>
                {
                    var (old, now) = (FileOption.Read(target), wanted ? on : off);
                    _s.History.Apply($"app:{app}:{FileOption.KeyOf(target)}", $"{a.Name}, {title.ToLower(Fmt.Culture)}: " + (wanted ? "ligado" : "desligado"),
                        tx => tx.Custom("arquivo-app", target, old ?? FileOption.Missing, now, () => FileOption.Write(target, now)));
                }
            });
        }

        // ---------- onde cada programa está ----------

        private static string? Exists(string path) => File.Exists(path) ? path : null;

        private string? Registered(string exe)
        {
            const string root = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\";
            foreach (var hive in new[] { Hive.LocalMachine, Hive.CurrentUser })
                if (_s.Registry.GetText(hive, root + exe, "") is { Length: > 0 } p && Exists(p.Trim('"')) is { } found) return found;
            return null;
        }

        private static string? Newest(string root, string pattern, string exe)
        {
            if (!Directory.Exists(root)) return null;
            return Directory.GetDirectories(root, pattern).Select(d => Path.Combine(d, exe)).Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        }

        private string? Uninstall(string name, string inside) =>
            _s.Apps.Desktop().FirstOrDefault(a => a.Name.Same(name))?.Folder is { } f ? Exists(Path.Combine(f, inside)) ?? Exists(Path.Combine(f, Path.GetFileName(inside))) : null;

        private string? SteamHome() => _s.Registry.GetText(Hive.CurrentUser, @"Software\Valve\Steam", "SteamPath")?.Replace('/', '\\');
        private string? SteamExe() => SteamHome() is { } d ? Exists(Path.Combine(d, "steam.exe")) : null;

        private string? UbisoftExe()
        {
            var dir = _s.Registry.GetText(Hive.LocalMachine, @"SOFTWARE\WOW6432Node\Ubisoft\Launcher", "InstallDir")?.Replace('/', '\\');
            return dir == null ? null : Exists(Path.Combine(dir, "UbisoftConnect.exe")) ?? Exists(Path.Combine(dir, "upc.exe"));
        }

        /// <summary>As opções da conta que entrou por último na Steam deste PC.</summary>
        private string? SteamUserConfig()
        {
            if (SteamHome() is not { } home) return null;
            var users = Path.Combine(home, "userdata");
            if (!Directory.Exists(users)) return null;
            string Of(string id) => Path.Combine(users, id, @"config\localconfig.vdf");
            try
            {
                var logins = Path.Combine(home, @"config\loginusers.vdf");
                if (File.Exists(logins) && Vdf.Parse(File.ReadAllText(logins))["users"] is { } all)
                    foreach (var u in all.Items.OrderByDescending(u => u.Text("MostRecent") == "1").ThenByDescending(u => long.TryParse(u.Text("Timestamp"), out var t) ? t : 0))
                        // A pasta usa o número curto da conta: os 32 bits de baixo do número completo.
                        if (ulong.TryParse(u.Name, out var id) && File.Exists(Of(((uint)id).ToString()))) return Of(((uint)id).ToString());
            }
            catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException) { Log.Warn("Contas da Steam: " + ex.Message); }
            return Directory.GetDirectories(users).Select(d => Of(Path.GetFileName(d))).Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        }
    }

    /// <summary>
    /// Uma opção dentro do arquivo de preferências de um programa. Troca só o valor e deixa o resto como estava; antes da
    /// primeira mudança guarda uma cópia do arquivo ao lado dele.
    /// </summary>
    internal static class FileOption
    {
        /// <summary>No histórico: a opção não existia antes.</summary>
        public const string Missing = "(não existia)";

        public static string JsonTarget(string file, string key) => "json|" + file + "|" + key;
        public static string PrefsTarget(string file, string key) => "prefs|" + file + "|" + key;
        public static string VdfTarget(string file, params string[] path) => "vdf|" + file + "|" + string.Join("/", path);
        public static string KeyOf(string target) => target.Split('|')[2];
        public static bool Exists(string target) => File.Exists(target.Split('|')[1]);

        public static string? Read(string target)
        {
            var p = target.Split('|');
            var text = File.ReadAllText(p[1]);
            return p[0] switch
            {
                "json" => JsonKey(text, p[2]) is { } j ? text.Substring(j.Start, j.Length) : null,
                "prefs" => PrefsLine(text, p[2]) is { Success: true } m ? m.Groups[1].Value.Trim().Trim('"') : null,
                _ => Vdf.Parse(text).At(p[2].Split('/'))?.Value
            };
        }

        /// <summary>Grava o valor; nulo tira a opção do arquivo, como era antes.</summary>
        public static void Write(string target, string? value)
        {
            var p = target.Split('|');
            if (!File.Exists(p[1])) throw new FileNotFoundException("O arquivo de preferências do programa não existe mais.", p[1]);
            var bytes = File.ReadAllBytes(p[1]);
            bool mark = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
            var text = new UTF8Encoding(false, true).GetString(bytes, mark ? 3 : 0, bytes.Length - (mark ? 3 : 0));
            var next = p[0] switch { "json" => PutJson(text, p[2], value), "prefs" => PutPrefs(text, p[2], value), _ => value == null ? text : Vdf.Put(text, value, p[2].Split('/')) };
            if (next == text) return;
            var copy = p[1] + ".cmo-copia";
            if (!File.Exists(copy)) File.Copy(p[1], copy);
            // Escreve ao lado e troca de uma vez: uma queda de luz no meio não deixa o arquivo pela metade.
            var fresh = p[1] + ".cmo-novo";
            File.WriteAllText(fresh, next, new UTF8Encoding(mark));
            try { File.Replace(fresh, p[1], null); }
            catch (Exception ex) when (ex is IOException or PlatformNotSupportedException) { File.Copy(fresh, p[1], true); File.Delete(fresh); }
        }

        /// <summary>Onde está o valor de uma chave do primeiro nível de um objeto JSON.</summary>
        internal static (int Start, int Length)? JsonKey(string s, string key)
        {
            int depth = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c is '{' or '[') { depth++; continue; }
                if (c is '}' or ']') { depth--; continue; }
                if (c != '"') continue;
                int start = i + 1;
                for (i++; i < s.Length && s[i] != '"'; i++) if (s[i] == '\\') i++;
                if (depth != 1 || i >= s.Length || s.Substring(start, i - start) != key) continue;
                int at = i + 1;
                while (at < s.Length && char.IsWhiteSpace(s[at])) at++;
                if (at >= s.Length || s[at] != ':') continue; // era um valor, não uma chave
                for (at++; at < s.Length && char.IsWhiteSpace(s[at]);) at++;
                int end = at;
                while (end < s.Length && s[end] is not (',' or '}' or '\r' or '\n')) end++;
                return (at, s.Substring(at, end - at).TrimEnd().Length);
            }
            return null;
        }

        internal static string PutJson(string s, string key, string? value)
        {
            if (JsonKey(s, key) is { } at)
            {
                if (value != null) return s.Substring(0, at.Start) + value + s.Substring(at.Start + at.Length);
                // Tira a opção com o espaço antes dela e uma das vírgulas: a de depois ou, na última, a de antes.
                int from = s.LastIndexOf("\"" + key + "\"", at.Start, StringComparison.Ordinal), to = at.Start + at.Length, next = to;
                while (from > 0 && char.IsWhiteSpace(s[from - 1])) from--;
                while (next < s.Length && char.IsWhiteSpace(s[next])) next++;
                if (next < s.Length && s[next] == ',') to = next + 1;
                else if (from > 0 && s[from - 1] == ',') from--;
                return s.Remove(from, to - from);
            }
            if (value == null) return s;
            int open = s.IndexOf('{');
            if (open < 0) throw new FormatException("O arquivo de preferências não está no formato esperado.");
            bool empty = s.Substring(open + 1).TrimStart().StartsWith("}", StringComparison.Ordinal);
            return s.Insert(open + 1, "\n  \"" + key + "\": " + value + (empty ? "\n" : ","));
        }

        private static Match PrefsLine(string s, string key) => Regex.Match(s, "^" + Regex.Escape(key) + "=(.*?)\\r?$", RegexOptions.Multiline);

        internal static string PutPrefs(string s, string key, string? value)
        {
            var m = PrefsLine(s, key);
            if (value == null) return m.Success ? Regex.Replace(s, "^" + Regex.Escape(key) + "=.*?\\r?\\n?$\\n?", "", RegexOptions.Multiline) : s;
            if (m.Success) return s.Substring(0, m.Groups[1].Index) + value + s.Substring(m.Groups[1].Index + m.Groups[1].Length);
            return s + (s.Length > 0 && !s.EndsWith("\n") ? "\n" : "") + key + "=" + value + "\n";
        }
    }
}
