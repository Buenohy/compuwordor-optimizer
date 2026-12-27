using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer
{
    /// <summary>Os exemplos das telas da versão 2.0: Este PC, Turbo, Modo Jogo, Ajustes por app, Memória, Rede, Backups, boas-vindas e o painel do relógio.</summary>
    internal static partial class Snapshots
    {
        internal const string NewPages = "pc,turbo,turbo#aberto,jogo,jogo#jogando,jogo/relogio,apps,memoria,rede,rede#dns,backups,aplicativos/windows,suporte,configuracoes,boasvindas#1,boasvindas#2,boasvindas#3,painel,painel#jogando";

        private static double[] Curve(double from, double to, double wave, int seed)
        {
            var r = new Random(seed);
            return Enumerable.Range(0, LiveMeter.Span).Select(i => Math.Max(0, Math.Min(1, from + (to - from) * i / 59 + Math.Sin(i / 5d + seed) * wave + (r.NextDouble() - .5) * wave))).ToArray();
        }

        private static void FillNew()
        {
            Samples.Live = l =>
            {
                foreach (var (t, v) in new[] { (l.Cpu, Curve(.18, .3, .12, 3)), (l.Memory, Curve(.34, .39, .015, 5)), (l.Gpu, Curve(.08, .14, .06, 7)), (l.Disk, Curve(.02, .06, .1, 11)) }) foreach (var x in v) t.Add(x);
                foreach (var x in Curve(.07, .07, .03, 13)) l.Ping.Add(x * 200);
            };
            Samples.Uptime = () => (long)TimeSpan.FromMinutes(313).TotalMilliseconds;
            var pc = new PcInfo
            {
                CpuName = "Intel Core i9-14900KF", Cores = 24, Threads = 32, Ram = 64 * GB, RamSpeed = 4800, RamRated = 6000, RamModules = 2, RamSlots = 4, RamType = "DDR5", GpuName = "NVIDIA GeForce RTX 4090", GpuMemory = 24 * GB, HasOwnGpu = true,
                Board = "Micro-Star MPG Z790 EDGE WIFI (MS-7D91)", BiosVersion = "1.B0", Uefi = true, OnSsd = true, DiskName = "INTEL SSDPE2NV076T8, SSD NVMe", DiskSize = (long)(7154 * GB), NetworkName = "Intel Ethernet Controller I226-V", HardwareQueue = (true, false),
                Screens = new List<ScreenInfo> { new() { Name = "Monitor 1", Width = 2560, Height = 1440, Hertz = 60, MaxHertz = 165, Main = true } }
            };
            void G(string title, string icon, params string[] lines) { var g = new InfoGroup(title, icon); foreach (var l in lines) { var p = l.Split(new[] { '|' }, 2); g.Lines.Add((p[0], p[1])); } pc.Groups.Add(g); }
            G("Windows", "windows-logo", "Nome do PC|NVME-INTEL", "Tipo|Computador de mesa, Micro-Star MS-7D91", "Sistema|Windows 11 Pro 26H2 (compilação 26340.1), 64 bits", "Instalado em|14/03/2026", "Ligado há|5 h 13 min");
            G("Processador", "cpu", "Modelo|Intel Core i9-14900KF", "Núcleos|24 núcleos, 32 linhas de execução", "Velocidade base|3,2 GHz", "Cache L3|36 MB", "Soquete|LGA1700");
            G("Memória", "memory", "Total|64 GB DDR5", "Velocidade|4.800 MHz", "Pentes|2 pentes, 4 encaixes na placa", "DIMM A2|32 GB Corsair CMK64GX5M2B6000C30", "DIMM B2|32 GB Corsair CMK64GX5M2B6000C30");
            G("Placa de vídeo", "graphics-card", "Modelo|NVIDIA GeForce RTX 4090", "Memória de vídeo|24 GB", "Driver|32.0.16.1088, de 22/07/2026", "Agendamento por hardware|Desligado");
            G("Armazenamento", "hard-drives", "INTEL SSDPE2NV076T8|SSD NVMe, 6,98 TB", "Disco local (C:)|2,96 TB livres de 6,98 TB");
            G("Placa-mãe e BIOS", "circuitry", "Placa-mãe|Micro-Star MPG Z790 EDGE WIFI (MS-7D91)", "BIOS|1.B0, de 03/06/2026", "Modo de inicialização|UEFI");
            G("Monitor", "monitor", "Monitor 1|2560 x 1440 a 60 Hz (aceita 165 Hz)");
            G("Rede", "wifi-high", "Placa|Intel Ethernet Controller I226-V", "Conexão|Cabo, 1,0 Gbps", "Endereço IP|192.168.0.24", "Roteador|192.168.0.1", "DNS|192.168.0.1", "Endereço físico (MAC)|04-7C-16-AA-10-2F");
            G("Energia", "battery-charging", "Plano de energia|Equilibrado");
            Samples.Pc = () => pc;
            Samples.Route = () => new List<RouteHop>
            {
                new() { Name = "Este PC", Icon = "desktop-tower", Detail = "192.168.0.24", Level = Level.Ok }, new() { Name = "Cabo", Icon = "network", Detail = "1,0 Gbps", Level = Level.Ok }, new() { Name = "Roteador", Icon = "broadcast", Detail = "192.168.0.1", Ms = .8, Level = Level.Ok },
                new() { Name = "DNS", Icon = "tree-structure", Detail = "192.168.0.1", Ms = 148, Level = Level.Attention }, new() { Name = "Internet", Icon = "globe", Detail = "1.1.1.1", Ms = 14, Level = Level.Ok }
            };
            Samples.Dns = () =>
            {
                double[] ms = { 11.4, 14.2, 19.8, 23.5, 26.1, 33.7, 48.9, 21.3 };
                var list = new List<DnsResult> { new() { Provider = new DnsPreset("O de agora", "192.168.0.1", "192.168.0.1"), Current = true, Ms = 41.6, Asked = 12, Answered = 12, Finished = true } };
                list.AddRange(DnsBench.Providers.Select((p, i) => new DnsResult { Provider = p, Ms = i < ms.Length ? ms[i] : null, Asked = i < ms.Length ? 12 : 3, Answered = i < ms.Length ? 12 : 0, Finished = true }));
                return DnsBench.Ranked(list);
            };
            Samples.Games = () => new List<GameInfo>
            {
                new() { Name = "Counter-Strike 2", Store = "Steam", Folder = @"C:\Program Files (x86)\Steam\steamapps\common\Counter-Strike Global Offensive" }, new() { Name = "Forza Horizon 5", Store = "Xbox", Folder = @"C:\XboxGames\Forza Horizon 5" },
                new() { Name = "Fortnite", Store = "Epic Games", Folder = @"C:\Program Files\Epic Games\Fortnite" }, new() { Name = "Rocket League", Store = "Epic Games", Folder = @"C:\Program Files\Epic Games\rocketleague" }, new() { Name = "VALORANT", Store = "Riot Games", Folder = @"C:\Riot Games\VALORANT\live" },
                new() { Name = "Euro Truck Simulator 2", Store = "Windows", Folder = @"D:\Jogos\ETS2" }, new() { Name = "The Witcher 3: Wild Hunt", Store = "GOG", Folder = @"C:\GOG Games\The Witcher 3" }
            };
            Samples.Points = () => new List<RestorePoint>
            {
                new() { Name = "CMOptimizer: antes do Turbo", Date = DateTime.Now.AddHours(-2), Number = 41, Type = 12 }, new() { Name = "Windows Update", Date = DateTime.Now.AddDays(-3), Number = 40, Type = 18 },
                new() { Name = "Instalado NVIDIA PhysX", Date = DateTime.Now.AddDays(-9), Number = 38, Type = 0 }
            };
            Samples.Tuned = () =>
            {
                static AppTune T(string title, string text, bool? advice, bool on, bool admin = false) { bool state = on; return new AppTune { Title = title, Text = text, Recommended = advice, NeedsAdmin = admin, Read = () => state, Write = v => state = v }; }
                TunedApp A(string id, string name, string glyph, long cache, bool open, string? note, params AppTune[] tunes)
                {
                    var a = new TunedApp { Id = id, Name = name, Glyph = glyph, Note = note, Cache = new CleanTarget { Id = id, Bytes = cache, Scanned = true, InUse = open, Note = "O app baixa de novo o que precisar." } };
                    a.Tunes.AddRange(tunes);
                    return a;
                }
                return new List<TunedApp>
                {
                    A("chrome", "Google Chrome", "browser", 1140 * MB, true, "Depois do primeiro ajuste, o Chrome mostra \"Gerenciado pela sua organização\". É por causa daqui, e some quando você volta tudo ao padrão.",
                        T("Continuar aberto depois de fechado", "Extensões e apps do Chrome seguem rodando com todas as janelas fechadas.", false, true, true), T("Economia de memória", "As guias que você não usa há um tempo liberam a memória e recarregam quando você volta.", true, false, true), T("Usar a placa de vídeo", "Deixa vídeo e páginas mais leves para o processador. Desligue só se o Chrome piscar ou atrapalhar um jogo.", null, true, true)),
                    A("discord", "Discord", "headset", 420 * MB, false, null, T("Abrir junto com o Windows", "Fechado, ele só gasta memória quando você abrir.", null, true), T("Usar a placa de vídeo", "Desligar libera um pouco da placa para o jogo. Em troca, chamadas com vídeo gastam mais processador.", null, true)),
                    A("steam", "Steam", "game-controller", 312 * MB, false, null, T("Abrir junto com o Windows", "Fechado, ele só gasta memória quando você abrir.", null, true), T("Janela de ofertas ao abrir", "Os anúncios de lançamentos e promoções que aparecem por cima da biblioteca.", false, true)),
                    A("spotify", "Spotify", "music-notes", 96 * MB, false, null, T("Abrir junto com o Windows", "Fechado, ele só gasta memória quando você abrir.", null, false)), A("obs", "OBS Studio", "video-camera", 0, false, null)
                };
            };
            InstalledApp L(string name, string package) => new() { Id = "loja|" + package, IsStore = true, Name = name, PackageFullName = package, Company = "Microsoft Corporation", Version = "1.0" };
            Samples.StoreApps = () => new List<InstalledApp>
            {
                L("WhatsApp", "5319275A.WhatsAppDesktop_2.2587.10.0_x64__cv1g1gvanyjgm"), L("Copilot", "Microsoft.Copilot_1.25122.9.0_neutral__8wekyb3d8bbwe"), L("Paint", "Microsoft.Paint_11.2509.441.0_x64__8wekyb3d8bbwe"),
                L("Solitaire & Casual Games", "Microsoft.MicrosoftSolitaireCollection_4.23.0_x64__8wekyb3d8bbwe"), L("Clipchamp", "Clipchamp.Clipchamp_4.2.1_neutral__yxz26nhyzhsrt"), L("Microsoft News", "Microsoft.BingNews_4.55_x64__8wekyb3d8bbwe"), L("Hub de Comentários", "Microsoft.WindowsFeedbackHub_1.2_x64__8wekyb3d8bbwe"),
                L("Candy Crush Saga", "king.com.CandyCrushSaga_1.2_x86__kgqvnymyfvs32"), L("Vincular ao Celular", "Microsoft.YourPhone_1.2_x64__8wekyb3d8bbwe"), L("Outlook", "Microsoft.OutlookForWindows_1.2_x64__8wekyb3d8bbwe"), L("Microsoft To Do", "Microsoft.Todos_2.1_x64__8wekyb3d8bbwe")
            };
            AppSettings.Current.RemovedApps = new List<QuickLink> { new() { Name = "Mapas", Target = "Microsoft.WindowsMaps_8wekyb3d8bbwe" } };
            GameSession P(string name, double hours, double minutes, long freed, double heat) => new() { Name = name, Start = DateTime.UtcNow.AddHours(-hours).ToString("o", CultureInfo.InvariantCulture), Minutes = minutes, Freed = freed, PeakGpu = heat };
            Json.Save(AppPaths.GamesFile, new GameLog { Items = new List<GameSession> { P("VALORANT", 75, 48, 1200 * MB, 64), P("Forza Horizon 5", 51, 96, 2300 * MB, 71), P("Counter-Strike 2", 22, 134, 3100 * MB, 67) } });
            AppSettings.Current.Goal = "tudo";
            AppSettings.Current.WelcomeSeen = AppSettings.Current.CareIntroSeen = true;
            AppSettings.Current.GameMode = true;
            AppSettings.Current.FirstSteps = new List<string> { "ponto", "limpeza" };
        }

        /// <summary>O que cada tela nova precisa depois de aberta. Verdadeiro quando ela mesma já salvou a foto.</summary>
        private static async Task<bool> StageNew(MainWindow shell, string page, string file)
        {
            var s = AppServices.Current;
            switch (page)
            {
                case "turbo#aberto":
                    foreach (var f in Find<Controls.Fold>(shell)) f.IsOpen = true;
                    break;
                case "jogo#jogando":
                    typeof(GameMode).GetProperty("Now")!.SetValue(s.Game, new GameSession { Name = "Forza Horizon 5", Start = DateTime.UtcNow.AddMinutes(-42).ToString("o"), PeakGpu = 68, Did = new List<string> { "Plano de energia em Alto desempenho", "23 processos de fundo segurados", "2,3 GB de memória liberados" } });
                    shell.CurrentPage!.OnShow("jogos");
                    break;
                case "rede#dns":
                    await ((Views.NetworkPage)shell.CurrentPage!).RunBench();
                    Find<System.Windows.Controls.ScrollViewer>(shell.CurrentPage!).First().ScrollToVerticalOffset(330);
                    break;
                case "boasvindas#1":
                case "boasvindas#2":
                case "boasvindas#3":
                    if (page.EndsWith("1")) shell.Welcome();
                    else typeof(Views.WelcomeView).GetMethod("Go", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(Find<Views.WelcomeView>(shell).First(), new object[] { page.EndsWith("2") ? 1 : 2 });
                    await Task.Delay(900);
                    if (!page.EndsWith("3")) break;
                    Save(shell, file);
                    ((System.Windows.Controls.Border)shell.FindName("WelcomeBox")).Visibility = Visibility.Collapsed;
                    return true;
                case "painel":
                case "painel#jogando":
                    typeof(GameMode).GetProperty("Now")!.SetValue(s.Game, page == "painel" ? null : new GameSession { Name = "Forza Horizon 5", Start = DateTime.UtcNow.AddMinutes(-42).ToString("o") });
                    AppSettings.Current.MemoryEvery = 30;
                    var p = new Views.TrayPanel { Stay = true };
                    p.ShowAt(new System.Drawing.Point(1330, 899));
                    await Task.Delay(1200);
                    Save(p, file);
                    p.Stay = false;
                    p.Close();
                    return true;
            }
            await Task.Delay(400);
            return false;
        }

        internal static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
        {
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var c = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
                if (c is T t) yield return t;
                foreach (var x in Find<T>(c)) yield return x;
            }
        }
    }
}
