using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    /// <summary>Procurar os jogos do PC e o Modo Jogo, com um PC de mentira.</summary>
    [TestFixture]
    public class GameTests
    {
        private const long GB = 1L << 30;

        // ---------- jogos instalados ----------

        private static GameLibrary Library(Sandbox box, MemoryRegistry r, List<InstalledApp>? installed = null) =>
            new(r, Path.Combine(box.Root, "ProgramData"), Path.Combine(box.Root, "Local"), () => new[] { box.Root }, () => installed ?? new());

        private static string Acf(string id, string name, string dir, long size) => $"\"AppState\"\n{{\n\t\"appid\"\t\t\"{id}\"\n\t\"name\"\t\t\"{name}\"\n\t\"installdir\"\t\t\"{dir}\"\n\t\"SizeOnDisk\"\t\t\"{size}\"\n}}\n";

        [Test]
        public void Steam_le_todas_as_bibliotecas_e_pula_o_que_nao_e_jogo()
        {
            using var box = new Sandbox();
            var r = new MemoryRegistry();
            string home = Path.Combine(box.Root, "Steam"), second = Path.Combine(box.Root, "Jogos", "Biblioteca");
            r.Set(Hive.CurrentUser, @"Software\Valve\Steam", "SteamPath", RegValue.S(home.Replace('\\', '/')));
            box.Text(@"Steam\steamapps\libraryfolders.vdf", "\"libraryfolders\"\n{\n\t\"0\"\n\t{\n\t\t\"path\"\t\t\"" + home.Replace(@"\", @"\\") + "\"\n\t\t\"apps\"\n\t\t{\n\t\t\t\"730\"\t\t\"1\"\n\t\t}\n\t}\n\t\"1\"\n\t{\n\t\t\"path\"\t\t\"" + second.Replace(@"\", @"\\") + "\"\n\t}\n\t\"contentstatsid\"\t\t\"-55\"\n}\n");
            box.Text(@"Steam\steamapps\appmanifest_730.acf", Acf("730", "Counter-Strike 2", "Counter-Strike Global Offensive", 60 * GB));
            box.File(@"Steam\steamapps\common\Counter-Strike Global Offensive\game\bin\win64\cs2.exe", 5000);
            box.File(@"Steam\steamapps\common\Counter-Strike Global Offensive\crashhandler.exe", 9000);
            box.Text(@"Steam\steamapps\appmanifest_228980.acf", Acf("228980", "Steamworks Common Redistributables", "Steamworks Shared", 1));
            box.File(@"Steam\steamapps\common\Steamworks Shared\x.exe");
            box.Text(@"Steam\steamapps\appmanifest_431960.acf", Acf("431960", "Wallpaper Engine", "wallpaper_engine", 1));
            box.File(@"Steam\steamapps\common\wallpaper_engine\wallpaper64.exe");
            box.Text(@"Steam\steamapps\appmanifest_10.acf", Acf("10", "Apagado", "Nao Existe Mais", 1));
            box.Text(@"Steam\steamapps\appmanifest_11.acf", "\"AppState\" { \"appid\" \"11"); // cortado por uma queda de luz
            box.Text(@"Jogos\Biblioteca\steamapps\appmanifest_1091500.acf", Acf("1091500", "Cyberpunk 2077", "Cyberpunk 2077", 80 * GB));
            box.File(@"Jogos\Biblioteca\steamapps\common\Cyberpunk 2077\bin\x64\Cyberpunk2077.exe", 700);

            var list = Library(box, r).Read(new AppSettings());
            Assert.That(list.Select(g => (g.Name, g.Store, g.Size)), Is.EqualTo(new[] { ("Counter-Strike 2", "Steam", 60 * GB), ("Cyberpunk 2077", "Steam", 80 * GB) }));
            Assert.That(Path.GetFileName(GameLibrary.MainExe(list[0])!), Is.EqualTo("cs2.exe"), "o relator de falhas é maior, mas não é o jogo");
        }

        [Test]
        public void Lista_antiga_da_Steam_so_com_caminhos_tambem_serve()
        {
            using var box = new Sandbox();
            var r = new MemoryRegistry();
            var home = Path.Combine(box.Root, "Steam");
            r.Set(Hive.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", RegValue.S(home));
            box.Text(@"Steam\steamapps\libraryfolders.vdf", "\"LibraryFolders\"\n{\n\t\"TimeNextStatsReport\"\t\"1\"\n\t\"1\"\t\t\"" + Path.Combine(box.Root, "D").Replace(@"\", @"\\") + "\"\n}\n");
            box.Text(@"D\steamapps\appmanifest_570.acf", Acf("570", "Dota 2", "dota 2 beta", 1));
            box.File(@"D\steamapps\common\dota 2 beta\dota2.exe");
            Assert.That(Library(box, r).Read(new AppSettings()).Single().Name, Is.EqualTo("Dota 2"));
        }

        [Test]
        public void Epic_GOG_Ubisoft_Xbox_e_a_lista_do_Windows()
        {
            using var box = new Sandbox();
            var r = new MemoryRegistry();
            string At(string p) => Path.Combine(box.Root, p);
            string J(string p) => At(p).Replace(@"\", @"\\");
            box.File(@"Epic\Fortnite\FortniteGame\Binaries\Win64\FortniteClient-Win64-Shipping.exe");
            box.Text(@"ProgramData\Epic\EpicGamesLauncher\Data\Manifests\A1.item", "{\"FormatVersion\":0,\"DisplayName\":\"Fortnite\",\"InstallLocation\":\"" + J(@"Epic\Fortnite") + "\",\"LaunchExecutable\":\"FortniteGame/Binaries/Win64/FortniteClient-Win64-Shipping.exe\",\"AppCategories\":[\"public\",\"games\",\"applications\"],\"InstallSize\":123}");
            box.File(@"Epic\UE_5.5\Engine\UnrealEditor.exe");
            box.Text(@"ProgramData\Epic\EpicGamesLauncher\Data\Manifests\A2.item", "{\"DisplayName\":\"Unreal Engine\",\"InstallLocation\":\"" + J(@"Epic\UE_5.5") + "\",\"LaunchExecutable\":\"Engine/UnrealEditor.exe\",\"AppCategories\":[\"public\",\"engines\"]}");
            box.Text(@"ProgramData\Epic\EpicGamesLauncher\Data\Manifests\A3.item", "{\"DisplayName\":\"Pacote de texturas\",\"InstallLocation\":\"" + J(@"Epic\Fortnite") + "\",\"LaunchExecutable\":\"\"}");
            box.Text(@"ProgramData\Epic\EpicGamesLauncher\Data\Manifests\A4.item", "{ quebrado");
            box.File(@"GOG\The Witcher 3\bin\x64\witcher3.exe");
            r.Set(Hive.LocalMachine, @"SOFTWARE\WOW6432Node\GOG.com\Games\1207664663", "gameName", RegValue.S("The Witcher 3: Wild Hunt"));
            r.Set(Hive.LocalMachine, @"SOFTWARE\WOW6432Node\GOG.com\Games\1207664663", "path", RegValue.S(At(@"GOG\The Witcher 3")));
            r.Set(Hive.LocalMachine, @"SOFTWARE\WOW6432Node\GOG.com\Games\1207664663", "exe", RegValue.S(At(@"GOG\The Witcher 3\bin\x64\witcher3.exe")));
            r.Set(Hive.LocalMachine, @"SOFTWARE\WOW6432Node\GOG.com\Games\99", "gameName", RegValue.S("Expansão"));
            r.Set(Hive.LocalMachine, @"SOFTWARE\WOW6432Node\GOG.com\Games\99", "path", RegValue.S(At(@"GOG\The Witcher 3")));
            r.Set(Hive.LocalMachine, @"SOFTWARE\WOW6432Node\GOG.com\Games\99", "dependsOn", RegValue.S("1207664663"));
            box.File(@"Ubi\Rainbow Six Siege\RainbowSix.exe");
            r.Set(Hive.LocalMachine, @"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs\635", "InstallDir", RegValue.S(At(@"Ubi\Rainbow Six Siege").Replace('\\', '/') + "/"));
            box.Text(@"XboxGames\Forza Horizon 5\Content\MicrosoftGame.config", "<Game/>");
            box.Text(@"XboxGames\GameSave\nada.txt", "x");
            box.File(@"Riot\VALORANT\live\VALORANT.exe");
            var apps = new List<InstalledApp>
            {
                new() { Name = "VALORANT", Company = "Riot Games, Inc", Folder = At(@"Riot\VALORANT"), Size = 5 },
                new() { Name = "Riot Vanguard", Company = "Riot Games, Inc", Folder = At(@"Riot") },
                new() { Name = "Leitor de PDF", Company = "Outra empresa", Folder = At(@"Riot") }
            };
            // O Windows também conhece o Fortnite, um jogo solto e um programa que já foi apagado.
            box.File(@"Solto\Indie.exe");
            int n = 0;
            foreach (var p in new[] { @"Epic\Fortnite\FortniteGame\Binaries\Win64\FortniteClient-Win64-Shipping.exe", @"Solto\Indie.exe", @"Solto\Sumiu.exe", @"Epic\Fortnite\EasyAntiCheat_Setup.exe" })
                r.Set(Hive.CurrentUser, @"System\GameConfigStore\Children\" + ++n, "MatchedExeFullPath", RegValue.S(At(p)));

            var lib = Library(box, r, apps);
            var list = lib.Read(new AppSettings());
            Assert.That(list.Select(g => (g.Name, g.Store)), Is.EqualTo(new[] { ("Fortnite", "Epic Games"), ("Forza Horizon 5", "Xbox"), ("Indie", "Windows"), ("Rainbow Six Siege", "Ubisoft"), ("The Witcher 3: Wild Hunt", "GOG"), ("VALORANT", "Riot Games") }));
            Assert.That(list[0].Exe, Does.EndWith("Shipping.exe"));
            Assert.That(GameLibrary.MainExe(list[3]), Does.EndWith("RainbowSix.exe"));

            var s = new AppSettings();
            Assert.That(lib.Match(At(@"Epic\Fortnite\FortniteGame\Binaries\Win64\FortniteClient-Win64-Shipping.exe"), s)?.Name, Is.EqualTo("Fortnite"));
            Assert.That(lib.Match(At(@"Riot\VALORANT\live\ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe"), s)?.Name, Is.EqualTo("VALORANT"));
            Assert.That(lib.Match(At(@"Epic\Fortnite\EasyAntiCheat\EasyAntiCheat_EOS_Setup.exe"), s), Is.Null, "a instalação da proteção não é o jogo");
            Assert.That(lib.Match(At(@"Epic\Fortnite\CrashReportClient.exe"), s), Is.Null);
            Assert.That(lib.Match(@"C:\Program Files\Google\Chrome\Application\chrome.exe", s), Is.Null);
        }

        [Test]
        public void Adicionado_a_mao_vale_so_para_aquele_programa_e_ignorado_nao_volta()
        {
            using var box = new Sandbox();
            var mine = box.File(@"Programas\MeuJogo.exe");
            var s = new AppSettings { GameAdded = new() { mine, Path.Combine(box.Root, "naoexiste.exe") } };
            var lib = Library(box, new MemoryRegistry());
            var g = lib.Read(s).Single();
            Assert.That((g.Name, g.Added, g.Store), Is.EqualTo(("MeuJogo", true, "Adicionado por você")));
            Assert.That(lib.Match(mine.ToUpperInvariant(), s), Is.Not.Null);
            Assert.That(lib.Match(Path.Combine(box.Root, @"Programas\Outro.exe"), s), Is.Null, "a pasta pode ter outros programas");

            box.File(@"Solto\Indie.exe");
            var r = new MemoryRegistry();
            r.Set(Hive.CurrentUser, @"System\GameConfigStore\Children\1", "MatchedExeFullPath", RegValue.S(Path.Combine(box.Root, @"Solto\Indie.exe")));
            lib = Library(box, r);
            s = new AppSettings { GameIgnored = new() { lib.Read(new AppSettings()).Single().Key } };
            Assert.That(lib.Read(s), Is.Empty);
        }

        // ---------- Modo Jogo ----------

        private sealed class FakeHands
        {
            public static readonly Guid Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e"), Fast = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
            public DateTime Now = new(2026, 12, 24, 20, 0, 0, DateTimeKind.Local);
            public Guid Plan = Balanced;
            public Guid? FastPlan = Fast;
            public bool Battery, Held;
            public readonly List<ProcInfo> Procs = new();
            public readonly List<string> Did = new();
            public readonly HashSet<string> Refuses = new(), ClosedOnes = new();
            public readonly Dictionary<int, TaskCompletionSource<bool>> Exits = new();
            public GameHands Hands => new()
            {
                Now = () => Now, Plan = () => Plan, FastPlan = _ => FastPlan, SetPlan = id => { Plan = id; Did.Add("plano " + (id == Fast ? "rápido" : "normal")); }, OnBattery = () => Battery,
                FreeMemory = _ => { Did.Add("memória"); return new BoostResult { MemoryFreed = 2 * GB }; },
                Processes = () => { lock (Procs) return Procs.ToList(); },
                Slow = (pid, on) => { Did.Add((on ? "segura " : "solta ") + pid); return !Refuses.Contains("lento " + pid); },
                FastClock = on => { Held = on; Did.Add(on ? "relógio rápido" : "relógio normal"); return true; },
                Close = p => { if (Refuses.Contains(p)) return false; Did.Add("fecha " + Path.GetFileName(p)); lock (Procs) Procs.RemoveAll(x => x.Path == p); return true; },
                Open = p => Did.Add("abre " + Path.GetFileName(p)), GpuHeat = () => 71,
                Exit = pid => { lock (Exits) { if (!Exits.TryGetValue(pid, out var t)) Exits[pid] = t = new(); return t.Task; } },
                Grace = TimeSpan.FromMilliseconds(60)
            };
            public void Proc(int pid, string path) { lock (Procs) Procs.Add(new ProcInfo { Pid = pid, Name = Path.GetFileNameWithoutExtension(path), Path = path, Created = 1000 + pid, Session = System.Diagnostics.Process.GetCurrentProcess().SessionId }); }
            public void Quit(int pid) { lock (Procs) Procs.RemoveAll(p => p.Pid == pid); lock (Exits) { if (!Exits.TryGetValue(pid, out var t)) Exits[pid] = t = new(); t.TrySetResult(true); } }
        }

        private static AppSettings On(Action<AppSettings>? more = null) { var s = new AppSettings { GameMode = true, GamePower = true, GameBackground = true, GameMemory = true, GameTimer = false }; more?.Invoke(s); return s; }

        private static (Sandbox Box, GameMode Mode, FakeHands Pc, string Exe) Ready()
        {
            var box = new Sandbox();
            var r = new MemoryRegistry();
            r.Set(Hive.CurrentUser, @"Software\Valve\Steam", "SteamPath", RegValue.S(Path.Combine(box.Root, "Steam")));
            box.Text(@"Steam\steamapps\appmanifest_730.acf", Acf("730", "Counter-Strike 2", "CS2", 1));
            var exe = box.File(@"Steam\steamapps\common\CS2\cs2.exe");
            var pc = new FakeHands();
            pc.Proc(100, exe);
            pc.Proc(200, @"C:\Program Files\Google\Chrome\Application\chrome.exe");
            pc.Proc(300, @"C:\Users\x\AppData\Local\Discord\app-1\Discord.exe");
            pc.Proc(400, @"C:\Windows\explorer.exe");
            pc.Proc(500, @"C:\Program Files\Riot Vanguard\vgtray.exe");
            pc.Proc(600, @"C:\Program Files (x86)\Steam\steam.exe");
            pc.Proc(601, @"C:\Program Files (x86)\Steam\bin\cef\cef.win7x64\steamwebhelper.exe");
            var mode = new GameMode(Library(box, r), Path.Combine(box.Root, "estado.json"), Path.Combine(box.Root, "partidas.json"), pc.Hands);
            return (box, mode, pc, exe);
        }

        private static void Until(Func<bool> ok, string what) => Assert.That(SpinWait.SpinUntil(ok, 5000), what);

        [Test]
        public async Task Partida_prepara_o_PC_e_volta_tudo_quando_o_jogo_fecha()
        {
            var (box, mode, pc, exe) = Ready();
            using var _ = box;
            int started = 0;
            GameSession? finished = null;
            mode.Started += _ => started++;
            mode.Finished += g => finished = g;
            await mode.OnFront(100, exe, false, On());
            Assert.That(mode.Now?.Name, Is.EqualTo("Counter-Strike 2"));
            Assert.That(started, Is.EqualTo(1), "um aviso só");
            Assert.That(pc.Did, Is.EqualTo(new[] { "plano rápido", "segura 200", "memória" }), "nem o jogo, nem a chamada, nem o Windows, nem a proteção contra trapaça");
            Assert.That(mode.Now!.Did, Is.EqualTo(new[] { "Plano de energia em Alto desempenho", "1 processo de fundo segurado", "2,0 GB de memória liberados" }));
            Assert.That(File.Exists(Path.Combine(box.Root, "estado.json")));

            pc.Did.Clear();
            pc.Now = pc.Now.AddMinutes(95);
            pc.Quit(100);
            Until(() => finished != null, "a partida termina sozinha");
            Assert.That(pc.Did, Is.EqualTo(new[] { "plano normal", "solta 200" }));
            Assert.That((finished!.Minutes, finished.Freed), Is.EqualTo((95d, 2 * GB)));
            Assert.That(mode.Now, Is.Null);
            Assert.That(File.Exists(Path.Combine(box.Root, "estado.json")), Is.False);
            var again = new GameMode(Library(box, new MemoryRegistry()), null, Path.Combine(box.Root, "partidas.json"), pc.Hands);
            Assert.That(again.History.Single().Name, Is.EqualTo("Counter-Strike 2"), "a lista de partidas fica guardada");
            Assert.That(again.History.Single().Date, Is.EqualTo(new DateTime(2026, 12, 24, 20, 0, 0)));
        }

        [Test]
        public async Task Durante_a_partida_nenhuma_parte_do_app_encosta_no_jogo()
        {
            var (box, mode, pc, exe) = Ready();
            using var _ = box;
            var side = Path.Combine(Path.GetDirectoryName(exe)!, "bin", "servidor.exe");
            const string vanguard = @"C:\Program Files\Riot Vanguard\vgtray.exe", chrome = @"C:\Program Files\Google\Chrome\Application\chrome.exe";
            Assert.That((GameGuard.Covers(exe), GameGuard.Covers(vanguard), GameGuard.Covers(null)), Is.EqualTo((false, true, false)));
            await mode.OnFront(100, exe, false, On());
            Assert.That((GameGuard.Covers(exe), GameGuard.Covers(side), GameGuard.Covers(chrome)), Is.EqualTo((true, true, false)));
            mode.End();
            Assert.That(GameGuard.Covers(exe), Is.False);
        }

        [Test]
        public async Task Lancador_que_reabre_o_jogo_continua_a_mesma_partida()
        {
            var (box, mode, pc, exe) = Ready();
            using var _ = box;
            await mode.OnFront(100, exe, false, On());
            pc.Proc(101, box.File(@"Steam\steamapps\common\CS2\bin\cs2_vulkan.exe"));
            pc.Quit(100);
            Thread.Sleep(400);
            Assert.That(mode.Now, Is.Not.Null, "outro programa da mesma pasta assumiu");
            pc.Quit(101);
            Until(() => mode.Now == null, "agora fechou de verdade");
        }

        [Test]
        public async Task Encerrar_com_o_jogo_aberto_nao_liga_de_novo_sozinho()
        {
            var (box, mode, pc, exe) = Ready();
            using var _ = box;
            var s = On();
            await mode.OnFront(100, exe, false, s);
            mode.Stop();
            Assert.That((mode.Now, pc.Plan), Is.EqualTo(((GameSession?)null, FakeHands.Balanced)));
            await mode.OnFront(100, exe, true, s);
            Assert.That(mode.Now, Is.Null, "a pessoa já disse que não quer com este jogo aberto");
            mode.Allow();
            await mode.OnFront(100, exe, true, s);
            Assert.That(mode.Now, Is.Not.Null, "ligou a chave de novo: vale");
            mode.End();
            Assert.That(mode.History, Is.Empty, "menos de um minuto não conta como partida");
        }

        [Test]
        public async Task Fecha_os_programas_escolhidos_e_abre_de_novo_no_fim()
        {
            var (box, mode, pc, exe) = Ready();
            using var _ = box;
            string chrome = pc.Procs[1].Path!, discord = pc.Procs[2].Path!;
            pc.Refuses.Add(discord); // tinha algo para salvar
            await mode.OnFront(100, exe, false, On(s => { s.GameClose = new() { chrome, discord, @"C:\Nem\Aberto.exe", pc.Procs[5].Path!, exe }; s.GameReopen = true; s.GamePower = s.GameBackground = s.GameMemory = false; }));
            Assert.That(pc.Did, Is.EqualTo(new[] { "fecha chrome.exe" }));
            mode.End();
            Assert.That(pc.Did, Is.EqualTo(new[] { "fecha chrome.exe", "abre chrome.exe" }));

            var (box2, mode2, pc2, exe2) = Ready();
            using var __ = box2;
            await mode2.OnFront(100, exe2, false, On(s => { s.GameClose = new() { pc2.Procs[1].Path! }; s.GameReopen = false; s.GamePower = s.GameBackground = s.GameMemory = false; }));
            mode2.End();
            Assert.That(pc2.Did, Is.EqualTo(new[] { "fecha chrome.exe" }));
        }

        [Test]
        public async Task Bateria_plano_escolhido_no_meio_e_PC_sem_plano_rapido()
        {
            var (box, mode, pc, exe) = Ready();
            using var _ = box;
            var s = On(x => x.GameBackground = x.GameMemory = false);
            pc.Battery = true;
            await mode.OnFront(100, exe, false, s);
            Assert.That(pc.Did, Is.Empty, "na bateria, o plano rápido só gasta mais");
            mode.End();
            (pc.Battery, pc.FastPlan) = (false, null);
            await mode.OnFront(100, exe, false, s);
            mode.End();
            Assert.That(pc.Did, Is.Empty, "o PC só tem o Equilibrado");
            pc.FastPlan = FakeHands.Fast;
            await mode.OnFront(100, exe, false, s);
            var mine = pc.Plan = Guid.NewGuid(); // a pessoa trocou durante o jogo
            mode.End();
            Assert.That(pc.Plan, Is.EqualTo(mine));
        }

        [Test]
        public async Task Queda_do_app_no_meio_da_partida_e_desfeita_na_proxima_abertura()
        {
            var (box, mode, pc, exe) = Ready();
            using var _ = box;
            await mode.OnFront(100, exe, false, On(s => { s.GameClose = new() { pc.Procs[4].Path! }; s.GameReopen = true; }));
            Assert.That(pc.Plan, Is.EqualTo(FakeHands.Fast));
            // O app caiu. O Chrome de antes fechou e outro programa ganhou o número dele.
            lock (pc.Procs) { pc.Procs.RemoveAll(p => p.Pid == 200); pc.Procs.Add(new ProcInfo { Pid = 200, Name = "outro", Created = 9, Path = @"C:\outro.exe" }); }
            pc.Did.Clear();
            var next = new GameMode(Library(box, new MemoryRegistry()), Path.Combine(box.Root, "estado.json"), null, pc.Hands);
            next.Recover();
            Assert.That(pc.Did, Is.EqualTo(new[] { "plano normal" }), "não mexe no programa que só tem o mesmo número, nem abre nada");
            Assert.That(File.Exists(Path.Combine(box.Root, "estado.json")), Is.False);
            pc.Did.Clear();
            next.Recover();
            Assert.That(pc.Did, Is.Empty);
            File.WriteAllText(Path.Combine(box.Root, "estado.json"), "{ quebrado");
            Assert.DoesNotThrow(next.Recover);
        }

        [Test]
        public async Task Ligado_a_mao_so_termina_a_mao()
        {
            var (box, mode, pc, exe) = Ready();
            using var _ = box;
            var s = On(x => x.GameTimer = true);
            await mode.BeginByHand(s);
            Assert.That((mode.Manual, pc.Held), Is.EqualTo((true, true)));
            await mode.OnFront(100, exe, true, s);
            Assert.That(mode.Now!.Name, Is.EqualTo("Ligado por você"));
            pc.Quit(100);
            Thread.Sleep(300);
            Assert.That(mode.Now, Is.Not.Null);
            mode.Stop();
            Assert.That((mode.Now, mode.Manual, pc.Held), Is.EqualTo(((GameSession?)null, false, false)));
        }

        [Test]
        public async Task Tela_cheia_conta_como_jogo_menos_video_e_o_que_a_pessoa_tirou()
        {
            var (box, mode, pc, _) = Ready();
            using var __ = box;
            var s = On();
            await mode.OnFront(200, @"C:\Program Files\Google\Chrome\Application\chrome.exe", true, s);
            await mode.OnFront(700, @"C:\Program Files\VideoLAN\VLC\vlc.exe", true, s);
            await mode.OnFront(701, @"C:\Windows\System32\qualquer.exe", true, s);
            await mode.OnFront(702, @"D:\Outro\Coisa.exe", false, s);
            Assert.That(mode.Now, Is.Null);
            s.GameIgnored.Add(@"D:\Outro\Coisa.exe");
            await mode.OnFront(702, @"D:\Outro\Coisa.exe", true, s);
            Assert.That(mode.Now, Is.Null);
            await mode.OnFront(703, @"D:\Emulador\Emu.exe", true, s);
            Assert.That(mode.Now?.Name, Is.EqualTo("Emu"));
            mode.End();
            s.GameMode = false;
            await mode.OnFront(704, @"D:\Emulador\Emu.exe", true, s);
            Assert.That(mode.Now, Is.Null, "desligado");
        }

        [Test]
        public async Task Um_erro_em_uma_parte_nao_estraga_as_outras()
        {
            var (box, _, pc, exe) = Ready();
            using var __ = box;
            var hands = pc.Hands;
            hands.SetPlan = _ => throw new System.ComponentModel.Win32Exception(5);
            hands.FreeMemory = _ => throw new InvalidOperationException("não deu");
            var r = new MemoryRegistry();
            var mode = new GameMode(Library(box, r), Path.Combine(box.Root, "estado.json"), null, hands);
            await mode.OnFront(100, exe, true, On());
            Assert.That(mode.Now!.Did, Is.EqualTo(new[] { "1 processo de fundo segurado" }));
            mode.End();
            Assert.That(pc.Did, Is.EqualTo(new[] { "segura 200", "solta 200" }));
        }

        // ---------- relógio ----------

        [Test]
        public void Relogio_do_Windows_responde_e_a_medida_faz_sentido()
        {
            var r = TimerService.Read();
            Assert.That(r, Is.Not.Null);
            Assert.That(r!.Value.Fastest, Is.GreaterThan(0).And.LessThanOrEqualTo(r.Value.Slowest));
            Assert.That(TimerService.Sleep(10), Is.InRange(.9, 40));
            Assert.That(TimerService.Hold(true));
            Assert.That(TimerService.Held);
            Assert.That(TimerService.Hold(true), "pedir duas vezes não dá erro");
            Assert.That(TimerService.Hold(false));
            Assert.That(TimerService.Held, Is.False);
        }
    }
}
