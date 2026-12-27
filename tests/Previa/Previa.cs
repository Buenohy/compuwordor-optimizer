using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CMOptimizer.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer
{
    /// <summary>Abre cada página com dados de exemplo e salva uma imagem dela.</summary>
    internal static partial class Snapshots
    {
        private static readonly List<string> Errors = new();
        public static void Fail(Exception ex) { Errors.Add(ex.ToString()); Console.Error.WriteLine(ex); }

        public static async void Run(string folder, string? theme, string? only)
        {
            Running = true;
            Directory.CreateDirectory(folder);
            try
            {
                Fill();
                FillNew();
                if (theme != null) Theme.Apply(theme);
                bool compact = Environment.GetEnvironmentVariable("CMO_COMPACTO") == "1";
                AppSettings.Current.Compact = compact;
                var size = (Environment.GetEnvironmentVariable("CMO_TAMANHO") ?? (compact ? "460x660" : "1180x780")).Split('x').Select(double.Parse).ToArray();
                var shell = new MainWindow { Width = size[0], Height = size[1] };
                typeof(App).GetProperty("Shell")!.SetValue(App.Current, shell);
                typeof(App).GetField("_background", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(App.Current, new Background());
                shell.Show();
                var pages = (only ?? (compact ? "inicio,grupo/protecao,grupo/disco,grupo/programas,grupo/windows,grupo/consertos,armazenamento/geral,aplicativos/desinstalar,reparo/barra," : "inicio,armazenamento,aplicativos,") + "temperatura,temperatura#leitor,temperatura#quente,automatico,automatico#desligado,saude,processos,processos#conferidos,processos/segundo,inicializacao,inicializacao/servicos,inicializacao/tarefas,ajustes/jogos,ajustes/pesquisa,ajustes/privacidade,ajustes/desempenho,ajustes/conexao,ajustes/barra,ajustes/explorador,limpeza,armazenamento/grandes,armazenamento/duplicados,armazenamento/downloads,aplicativos/padrao,atualizacoes,drivers,drivers#remover,drivers#removido,drivers#buscando,seguranca,virustotal,virustotal#local,virustotal#resultado,virustotal#meio,virustotal#chave,rede,reparo/barra,reparo/sistema,reparo/mudancas,ferramentas/atalhos,ferramentas/sistema,ferramentas/sistema#resultado,ferramentas/sistema#problema,suporte,suporte#enviando,suporte#pronto,suporte#erro,configuracoes,novas").Replace("novas", NewPages).Split(',');
                foreach (var p in pages)
                {
                    try
                    {
                        Stage(p);
                        if (!p.StartsWith("boasvindas") && !p.StartsWith("painel")) shell.Go(p.Split('#')[0]);
                        var ready = shell.CurrentPage!.Ready();
                        await Task.WhenAny(ready, Task.Delay(20000));
                        await Task.Delay(500);
                        await shell.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                        var file = Path.Combine(folder, p.Replace('/', '-').Replace('#', '-') + ".png");
                        if (await StageNew(shell, p, file)) continue;
                        // CMO_TROCA=1: troca de janela e volta em cada página, para achar o que não acompanha a mudança.
                        if (Environment.GetEnvironmentVariable("CMO_TROCA") == "1")
                            for (int i = 0; i < 2; i++)
                            {
                                shell.SetCompact(!Layout.IsCompact);
                                await Task.Delay(250);
                                await shell.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                            }
                        Save(shell, file);
                    }
                    catch (Exception ex) { Fail(new Exception("Página " + p, ex)); }
                }
            }
            catch (Exception ex) { Fail(ex); }
            File.WriteAllText(Path.Combine(folder, "erros.txt"), string.Join("\n\n", Errors));
            App.Current.Shutdown(Errors.Count == 0 ? 0 : 1);
        }

        internal static void Save(Window w, string file)
        {
            var root = (FrameworkElement)w.Content;
            var bmp = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            var back = new DrawingVisual();
            using (var dc = back.RenderOpen()) dc.DrawRectangle((Brush)w.FindResource("Window"), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            bmp.Render(back);
            bmp.Render(root);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var f = File.Create(file);
            enc.Save(f);
        }

        private const long MB = 1L << 20, GB = 1L << 30;

        private static ProcGroup P(string title, string company, ProcKind kind, int count, double cpu, long memory, string? hint = null, bool locked = false)
        {
            var g = new ProcGroup { Path = Paths.TryGetValue(title, out var where) ? where : null, Key = title, Title = title, Company = company, Kind = kind, Hint = hint, Protected = locked };
            for (int i = 0; i < count; i++) g.Items.Add(new ProcInfo { Pid = 1000 + i, Name = title, Cpu = cpu / count, Memory = memory / count, HasWindow = kind == ProcKind.App });
            return g;
        }

        private static readonly Dictionary<string, string> Paths = new()
        {
            ["Google Chrome"] = @"C:\Program Files\Google\Chrome\Application\chrome.exe", ["Discord"] = @"C:\Users\Home\AppData\Local\Discord\app-1.0.9219\Discord.exe", ["Arduino IDE"] = @"C:\Program Files\Arduino IDE\Arduino IDE.exe",
            ["Steam"] = @"C:\Program Files (x86)\Steam\steam.exe", ["Bloco de notas"] = @"C:\Windows\System32\svchost.exe", ["Rufus"] = @"C:\Users\Home\Downloads\rufus-4.9p.exe", ["Atualizador de Mídia"] = @"C:\Users\Home\AppData\Local\Temp\mediaupd\mediaupd.exe",
            ["meu-programa"] = @"C:\Projetos\meu-programa\meu-programa.exe"
        };

        private static DriverDevice D(string name, string cls, string provider, string inf, string version, string date, int problem = 0) => new()
        {
            Id = name, Name = name, Class = cls, Provider = provider, Inf = inf, VersionText = version, Problem = problem, Match = @"PCI\VEN_8086&DEV_0000",
            Date = date.Length > 0 ? DateTime.ParseExact(date, "dd/MM/yyyy", CultureInfo.InvariantCulture) : null, Ids = new[] { cls == "Display" ? @"PCI\VEN_10DE&DEV_2504" : @"PCI\VEN_8086&DEV_0000" }
        };

        private static HeatReading T(HeatKind kind, string key, string name, double? now, double peak = 0, string note = "") { var r = HeatReading.Of(kind, key, name); r.Now = now; r.Peak = now == null ? null : Math.Max(peak, now.Value); r.Note = note; return r; }

        /// <summary>Catálogo que demora, para fotografar a busca em andamento.</summary>
        private sealed class SlowCatalog : CatalogClient
        {
            private static int _asked;
            public override async Task<List<CatalogRow>> Search(string deviceId, System.Threading.CancellationToken ct) { if (System.Threading.Interlocked.Increment(ref _asked) > 6) await Task.Delay(6000, ct); return new List<CatalogRow>(); }
        }

        private static void Fill()
        {
            Samples.Memory = () => new MemoryInfo { Total = (long)(31.9 * GB), Available = (long)(19.6 * GB), Cached = (long)(11.8 * GB) };
            Samples.Processes = () => new List<ProcGroup>
            {
                P("Google Chrome", "Google LLC", ProcKind.App, 34, 3.4, 2870 * MB), P("Visual Studio Code", "Microsoft Corporation", ProcKind.App, 14, 1.2, 1460 * MB), P("Discord", "Discord Inc.", ProcKind.App, 6, .6, 512 * MB, "Você deixa de receber mensagens e chamadas do Discord."),
                P("Spotify", "Spotify AB", ProcKind.App, 5, .8, 388 * MB, "A música para."), P("Arduino IDE", "Arduino SA", ProcKind.App, 7, .1, 341 * MB), P("Bloco de notas", "Microsoft Corporation", ProcKind.App, 1, 0, 64 * MB), P("Rufus", "Akeo Consulting", ProcKind.App, 1, 0, 41 * MB), P("Atualizador de Mídia", "", ProcKind.App, 1, 2.1, 96 * MB), P("meu-programa", "", ProcKind.App, 1, 0, 18 * MB),
                P("Steam", "Valve Corporation", ProcKind.Background, 9, .4, 640 * MB, "Downloads e jogos abertos pela Steam param."), P("Ollama", "Ollama Inc.", ProcKind.Background, 2, 0, 412 * MB, "Modelos do Ollama deixam de responder."),
                P("Epic Games Launcher", "Epic Games, Inc.", ProcKind.Background, 4, .2, 356 * MB, "Downloads da Epic param."), P("Microsoft OneDrive", "Microsoft Corporation", ProcKind.Background, 1, .1, 148 * MB, "A sincronização para até você abrir o OneDrive de novo."),
                P("WireGuard", "WireGuard LLC", ProcKind.Background, 1, 0, 22 * MB), P("Adobe Update Service", "Adobe Inc.", ProcKind.Background, 1, 0, 19 * MB, "As atualizações da Adobe param."),
                P("Antimalware Service Executable", "Microsoft Corporation", ProcKind.Windows, 1, .3, 286 * MB, null, true), P("Windows Explorer", "Microsoft Corporation", ProcKind.Windows, 2, .4, 214 * MB, null, true), P("Gerenciador de Janelas da Área de Trabalho", "Microsoft Corporation", ProcKind.Windows, 1, 1.1, 172 * MB, null, true)
            };
            Samples.Tasks = () => new List<StartupItem>
            {
                new() { Kind = StartupKind.Task, Name = "Google Updater", Company = "Google LLC", Where = @"\GoogleSystem\GoogleUpdater", Enabled = true, NeedsAdmin = true, Command = "updater.exe --wake" },
                new() { Kind = StartupKind.Task, Name = "NVIDIA App SelfUpdate", Company = "NVIDIA Corporation", Where = "Agendador de Tarefas", Enabled = true, NeedsAdmin = true, Command = "nvapp.exe" },
                new() { Kind = StartupKind.Task, Name = "Adobe Acrobat Update Task", Company = "Adobe Inc.", Where = "Agendador de Tarefas", Enabled = false, NeedsAdmin = true, Broken = true, Command = "AdobeARM.exe" }
            };
            Samples.Security = () => new List<SecurityItem>
            {
                new() { Id = "antivirus", Title = "Antivírus", Detail = "Microsoft Defender Antivirus ligado e atualizado. Última verificação rápida: ontem, 13:05", Level = Level.Ok, Uri = "x" },
                new() { Id = "firewall", Title = "Firewall", Detail = "Desligado em: rede pública", Level = Level.Attention, Action = "Ligar", Uri = "x" },
                new() { Id = "uac", Title = "Aviso de administrador (UAC)", Detail = "O Windows pergunta antes de um programa mudar o sistema", Level = Level.Ok, Uri = "x" },
                new() { Id = "smartscreen", Title = "SmartScreen", Detail = "Confere programas baixados antes de abrir", Level = Level.Ok, Uri = "x" },
                new() { Id = "secureboot", Title = "Inicialização segura", Detail = "Ligada", Level = Level.Ok, Uri = "x" },
                new() { Id = "hvci", Title = "Integridade da memória", Detail = "Desligada. Protege contra drivers maliciosos, com pequeno custo em jogos", Level = Level.Info, Uri = "x" },
                new() { Id = "bitlocker", Title = "Criptografia do disco", Detail = "Desligada. Se o PC for roubado, dá para ler seus arquivos", Level = Level.Info, Uri = "x" },
                new() { Id = "rdp", Title = "Área de trabalho remota", Detail = "Desligada", Level = Level.Ok, Uri = "x" }
            };
            Samples.Volumes = () => new List<VolumeInfo>
            {
                new() { Root = @"C:\", Label = "", Total = (long)(7152.6 * GB), Free = (long)(3029.5 * GB), IsSystem = true },
                new() { Root = @"D:\", Label = "Backup", Total = (long)(1863 * GB), Free = (long)(214 * GB) }
            };
            Samples.Disks = () => new List<PhysicalDisk>
            {
                new() { Name = "Intel SSDPEKNU080TZ", Media = "SSD NVMe", Size = (long)(7452 * GB), Health = 0, WearPercent = 6, Temperature = 41, Hours = 9120 },
                new() { Name = "WDC WD20EZBX-00AYRA0", Media = "HD", Size = (long)(1863 * GB), Health = 1, Temperature = 36, Hours = 31240 }
            };
            Samples.StoreApps = () => new List<InstalledApp>
            {
                new() { Id = "l1", IsStore = true, Name = "WhatsApp", Version = "2.2587.10.0", Company = "WhatsApp Inc." }, new() { Id = "l2", IsStore = true, Name = "Copilot", Version = "1.25122.9.0", Company = "Microsoft Corporation" },
                new() { Id = "l3", IsStore = true, Name = "Paint", Version = "11.2509.441.0", Company = "Microsoft Corporation" }
            };
            Samples.UpdateStatus = () => new UpdateStatus { Known = true, LastSearch = DateTime.Now.AddHours(-3), LastInstall = DateTime.Now.AddDays(-8), RebootRequired = true };
            Samples.Updates = () => new List<UpdateItem>
            {
                new() { Title = "2026-12 Atualização Cumulativa para Windows 11, versão 25H2 para sistemas baseados em x64 (KB5072033)", Kb = "KB5072033", Kind = "Segurança", Size = 742 * MB, Info = "https://support.microsoft.com" },
                new() { Title = "Atualização da Inteligência de Segurança para o Microsoft Defender Antivirus (versão 1.443.512.0)", Kb = "KB2267602", Kind = "Definições de vírus", Size = 12 * MB },
                new() { Title = "Intel - net - 24.10.0.4", Kind = "Driver", IsDriver = true, Size = 31 * MB }
            };
            Samples.UpdateHistory = () => new List<UpdateHistoryItem>
            {
                new() { Title = "2026-12 Atualização do .NET Framework 3.5 e 4.8.1 para Windows 11 (KB5071417)", Date = DateTime.Now.AddDays(-8), Ok = true, Result = "Instalada" },
                new() { Title = "Ferramenta de Remoção de Software Mal-Intencionado do Windows x64 - v5.138", Date = DateTime.Now.AddDays(-8), Ok = true, Result = "Instalada" },
                new() { Title = "NVIDIA - Display - 32.0.15.9186", Date = DateTime.Now.AddDays(-21), Ok = false, Result = "Falhou" }
            };
            Samples.NetUsers = () => new List<NetUser> { U("Google Chrome", 23, "142.251.128.78:443", "172.217.28.234:443", "104.18.32.47:443"), U("Discord", 4, "162.159.134.234:443"), U("Microsoft OneDrive", 2, "13.107.42.12:443") };
            Samples.Defaults = () => new List<DefaultAppItem>
            {
                new() { Type = "Navegador", App = "Google Chrome", Icon = "globe" }, new() { Type = "E-mail", App = "Outlook", Icon = "envelope-simple" }, new() { Type = "PDF", App = "Microsoft Edge", Icon = "file-pdf" },
                new() { Type = "Fotos (JPG)", App = "Fotos", Icon = "image" }, new() { Type = "Vídeo (MKV)", App = "Nenhum programa definido", Icon = "video-camera", Missing = true }, new() { Type = "Compactados (ZIP)", App = "7-Zip File Manager", Icon = "file-zip" }
            };
            Json.Save(AppPaths.LastHealthFile, new HealthReport
            {
                When = DateTime.UtcNow.AddMinutes(-42).ToString("o", CultureInfo.InvariantCulture),
                Items = new List<HealthItem>
                {
                    H("Espaço no disco", "hard-drives", Level.Ok, "2,96 TB livres de 6,98 TB", "Ver discos", "armazenamento"), H("Saúde dos discos", "hard-drive", Level.Attention, "WDC WD20EZBX-00AYRA0: o disco avisou que pode falhar. Faça uma cópia dos seus arquivos.", "Ver discos", "armazenamento"),
                    H("Temperatura", "thermometer", Level.Ok, "CPU 52 °C, RAM 42 °C, GPU 45 °C, NVMe 41 °C, HD 36 °C", "Ver temperaturas", "temperatura"),
                    H("Memória", "memory", Level.Ok, "12,3 GB de 31,9 GB em uso (39%)", "Ver processos", "processos"), H("Arquivos temporários", "broom", Level.Attention, "1,4 GB podem ser apagados", "Limpar", "limpeza"),
                    H("Inicialização", "rocket-launch", Level.Ok, "7 apps abrem junto com o Windows", "Ver itens", "inicializacao"), H("Antivírus", "shield-check", Level.Ok, "Microsoft Defender Antivirus ligado e atualizado", "Ver segurança", "seguranca"),
                    H("Firewall", "fire-simple", Level.Ok, "Ligado em todos os tipos de rede", "Ver segurança", "seguranca"), H("Windows Update", "arrows-clockwise", Level.Attention, "Há uma atualização esperando o PC reiniciar", "Ver atualizações", "atualizacoes"),
                    H("Tempo ligado", "timer", Level.Ok, "Ligado há 2 dias e 5 h", null, null), H("Internet", "wifi-high", Level.Ok, "Conectada", "Testar rede", "rede"), H("Dispositivos e drivers", "plug", Level.Info, "Nenhum com erro. 4 drivers têm versão mais nova", "Ver drivers", "drivers"),
                    H("Travamentos recentes", "warning-circle", Level.Ok, "Nenhum nos últimos 7 dias", null, null)
                }
            });
            Samples.Heat = () => (new List<HeatReading>
            {
                T(HeatKind.Cpu, "cpu", "12th Gen Intel(R) Core(TM) i7-12700K", 52, 78), T(HeatKind.Memory, "memoria", "32 GB DDR5, 2 pentes", 42, 44, "Pentes: 41 °C, 42 °C."),
                T(HeatKind.Gpu, "gpu", "NVIDIA GeForce RTX 3060", 45, 67), T(HeatKind.Nvme, "disco0", "Intel SSDPEKNU080TZ", 41, 49), T(HeatKind.Hdd, "disco1", "WDC WD20EZBX-00AYRA0", 36, 37)
            }, HeatGap.None);
            Samples.Devices = () => new List<DriverDevice>
            {
                D("NVIDIA GeForce RTX 3060", "Display", "NVIDIA", "oem21.inf", "31.0.15.3623", "08/06/2023"), D("Intel(R) Ethernet Controller (3) I225-V", "Net", "Intel", "oem7.inf", "2.1.4.3", "14/03/2024"),
                D("Intel(R) Wi-Fi 6 AX200 160MHz", "Net", "Intel", "oem11.inf", "22.150.0.3", "28/06/2022"), D("Realtek High Definition Audio", "MEDIA", "Realtek Semiconductor Corp.", "oem9.inf", "6.0.10048.1", "22/09/2026"),
                D("Intel(R) Wireless Bluetooth(R)", "Bluetooth", "Intel Corporation", "oem12.inf", "24.10.0.4", "10/11/2025"), D("Intel(R) SMBus - 7AA3", "System", "INTEL", "oem2.inf", "10.1.37.7", "18/07/1968"), D("Intel(R) SPI (flash) Controller - 7AA4", "System", "INTEL", "oem2.inf", "10.1.37.7", "18/07/1968"),
                D("Intel(R) Management Engine Interface #1", "System", "Intel", "oem3.inf", "2603.9.4.0", "13/01/2026"), D("USB-SERIAL CH340 (COM3)", "Ports", "wch.cn", "oem31.inf", "3.9.2024.9", "16/09/2024"),
                D("Silicon Labs CP210x USB to UART Bridge (COM5)", "Ports", "Silicon Laboratories Inc.", "oem33.inf", "11.4.0.393", "03/07/2024"), D("VirtualBox Host-Only Ethernet Adapter", "Net", "Oracle and/or its affiliates", "oem40.inf", "7.2.4.5005", "16/10/2025"),
                D("Controlador PCI de criptografia/descriptografia", "", "", "", "", "", 28), D("Controlador NVM Express Padrão", "SCSIAdapter", "Microsoft", "stornvme.inf", "10.0.26100.7309", "21/06/2006")
            };
            Samples.WindowsDrivers = () => new List<WindowsDriver>();
            DriverOffer O(string version, string date, long size) => new() { VersionText = version, Date = DateTime.ParseExact(date, "dd/MM/yyyy", CultureInfo.InvariantCulture), Size = size, CatalogId = "x" };
            DriverCheck.Known K(string key, DriverState state, DriverOffer? offer = null) => new() { Key = key, State = state.ToString(), Offer = offer };
            Json.Save(AppPaths.DriversFile, new DriverCheck.Saved
            {
                When = DateTime.UtcNow.AddHours(-2).ToString("o"), Build = WindowsVersion.Current.Build, Items = new List<DriverCheck.Known>
                {
                    K("oem21.inf|31.0.15.3623|NVIDIA", DriverState.Outdated, O("32.0.16.1088", "22/07/2026", 1235887641)), K("oem7.inf|2.1.4.3|Intel", DriverState.Outdated, O("2.1.5.15", "22/07/2026", 388867)), K("oem11.inf|22.150.0.3|Intel", DriverState.Outdated, O("24.20.2.1", "12/02/2026", 24311773)),
                    K("oem33.inf|11.4.0.393|Silicon Laboratories Inc.", DriverState.Outdated, O("11.5.0.417", "10/12/2025", 210360)), new() { Key = "Controlador PCI de criptografia/descriptografia", State = "Outdated", Missing = true, Offer = O("5.46.0.0", "04/06/2026", 346961) },
                    K("oem9.inf|6.0.10048.1|Realtek Semiconductor Corp.", DriverState.Current), K("oem12.inf|24.10.0.4|Intel Corporation", DriverState.Current), K("oem2.inf|10.1.37.7|INTEL", DriverState.Current), K("oem3.inf|2603.9.4.0|Intel", DriverState.Current),
                    K("oem31.inf|3.9.2024.9|wch.cn", DriverState.Current), K("oem40.inf|7.2.4.5005|Oracle and/or its affiliates", DriverState.Unlisted)
                }
            });
            Samples.Cpu = () => .23;
            Samples.Temp = () => 612 * MB;
            CareEvent E(double hours, string kind, string reason, string result) => new() { When = DateTime.UtcNow.AddHours(-hours).ToString("o", CultureInfo.InvariantCulture), Kind = kind, Reason = reason, Result = result };
            Json.Save(AppPaths.CareFile, new CareLog { Items = new List<CareEvent>
            {
                E(70, "disco", "Só 8,4 GB livres no disco C", "Apagou 2,1 GB de temporários e caches"),
                E(29, "memoria", "Memória em 88%", "Quase nada para liberar. Quem mais usa é Google Chrome, com 9,4 GB"),
                E(26, "temporarios", "1,3 GB de temporários", "Apagou 1,2 GB"),
                E(3.4, "processador", "HandBrake usava 71% do processador em segundo plano", "Ficou com prioridade menor, para não atrapalhar o que você está usando"),
                E(.7, "memoria", "Memória em 84%", "Liberou 3,4 GB de memória")
            } });
            AppServices.Current = new AppServices(WindowsRegistry.Instance, AppPaths.HistoryFile, WindowsVersion.Current);
            AppSettings.Current.SmartBoost = AppSettings.Current.CloseToTray = true;
            AppSettings.Current.LastBoost = DateTime.Now.AddHours(-1).ToString("o");
            AppSettings.Current.TotalFreed = (long)(18.4 * GB);
            AppSettings.Current.Links = new List<QuickLink> { new() { Name = "MSN", Target = "https://www.msn.com/pt-br" }, new() { Name = "Projetos", Target = @"C:\windows" } };
        }

        /// <summary>Prepara o que a página mostra em cada situação.</summary>
        private static void Stage(string page)
        {
            var s = AppServices.Current;
            void Check(string id, Level level, string text, string output, int minutes) => s.SystemCheck.Put(new CheckOutcome { Id = id, Level = level.ToString(), Text = text, Output = output, When = DateTime.UtcNow.AddMinutes(-minutes).ToString("o", CultureInfo.InvariantCulture) });
            const string head = "Deployment Image Servicing and Management tool\r\nVersion: 10.0.26100.5074\r\n\r\nImage Version: 10.0.26200.9278\r\n\r\n";
            VtProgram V(string title, string path, SignState sign, string signer, int bad = 0, bool known = true, string label = "", VtState state = VtState.Done, int count = 1) => new()
            {
                Title = title, Path = path, Count = count, Hash = new string('a', 64), Sign = new SignInfo { State = sign, Signer = signer }, State = state,
                Report = state == VtState.Done ? new VtReport { Known = known, Malicious = bad, Engines = 72, Label = label } : null
            };
            switch (page)
            {
                case "ferramentas/sistema#resultado":
                    Check("dism-rapido", Level.Ok, "Nenhum dano encontrado", head + "No component store corruption detected.\r\nThe operation completed successfully.", 40);
                    Check("dism-completo", Level.Ok, "Nenhum dano encontrado", head + "No component store corruption detected.\r\nThe operation completed successfully.", 31);
                    Check("sfc", Level.Ok, "Nenhum arquivo alterado", "Iniciando verificação do sistema. Este processo levará algum tempo.\r\n\r\nIniciando a fase de verificação da verificação do sistema.\r\n\r\nA Proteção de Recursos do Windows não encontrou nenhuma violação de integridade.", 18);
                    break;
                case "ferramentas/sistema#problema":
                    Check("dism-completo", Level.Attention, "Há danos, e o Windows consegue se consertar", head + "The component store is repairable.\r\nThe operation completed successfully.", 4);
                    break;
                case "temperatura#leitor":
                    Samples.Heat = () => (new List<HeatReading>
                    {
                        T(HeatKind.Cpu, "cpu", "12th Gen Intel(R) Core(TM) i7-12700K", null), T(HeatKind.Memory, "memoria", "32 GB DDR5, 2 pentes", null), T(HeatKind.Gpu, "gpu", "NVIDIA GeForce RTX 3060", 45, 67),
                        T(HeatKind.Gpu, "gpu2", "Intel(R) UHD Graphics 770", null, 0, "Fica dentro do processador: vale a temperatura dele."), T(HeatKind.Nvme, "disco0", "Intel SSDPEKNU080TZ", 41, 49)
                    }, HeatGap.NeedsReader);
                    s.Heat.Read();
                    break;
                case "temperatura#quente":
                    Samples.Heat = () => (new List<HeatReading>
                    {
                        T(HeatKind.Cpu, "cpu", "12th Gen Intel(R) Core(TM) i7-12700K", 91, 94), T(HeatKind.Memory, "memoria", "32 GB DDR5, 2 pentes", 58, 61, "Pentes: 56 °C, 58 °C."), T(HeatKind.Gpu, "gpu", "NVIDIA GeForce RTX 3060", 83, 86), T(HeatKind.Nvme, "disco0", "Intel SSDPEKNU080TZ", 82, 84)
                    }, HeatGap.None);
                    s.Heat.Read();
                    break;
                case "temperatura":
                    s.Heat.Read();
                    break;
                case "drivers#remover":
                    // A pergunta antes de remover, com o tamanho de um pacote comum.
                    s.Drivers.Store.Find = _ => { var f = Path.Combine(AppPaths.Data, "pacote-exemplo", "e2fn.inf"); if (!File.Exists(f)) { Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllBytes(f, new byte[1_340_000]); } return f; };
                    App.Current.Dispatcher.BeginInvoke(new Action(async () =>
                    {
                        await Task.Delay(300);
                        var r = s.Drivers.Packs.First(x => x.Title.Contains("I225"));
                        var plan = s.Drivers.Plan(r, true);
                        _ = App.Current.Shell!.Ask($"Quer mesmo remover o driver de {r.Title}?", plan.Text, "Remover driver", true);
                    }));
                    break;
                case "drivers#removido":
                {
                    App.Current.Shell!.CloseDialog(false);
                    // Duas remoções: uma peça ficou com o driver do Windows e a outra, sem nenhum.
                    void Copy(string folder, DriverDevice d) { var f = Path.Combine(AppPaths.RemovedDrivers, folder, "pacote", "x.inf"); Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllText(f, ""); Json.Save(Path.Combine(AppPaths.RemovedDrivers, folder, "driver.json"), new RemovedDriver { File = "x.inf", When = DateTime.UtcNow.AddDays(-1).ToString("o"), Size = 1_340_000, Devices = new List<DriverDevice> { d } }); }
                    var all = Samples.Devices!();
                    Copy("1", all[1]); Copy("2", all[8]);
                    Samples.Devices = () => { var l = all.ToList(); l[1] = new DriverDevice { Id = all[1].Id, Name = all[1].Name, Class = "Net", Provider = "Microsoft", Inf = "net1yx64.inf", VersionText = "10.0.26100.1", Date = new DateTime(2006, 6, 21), Ids = all[1].Ids }; l[8] = new DriverDevice { Id = all[8].Id, Name = "USB Serial", Problem = 28, Ids = all[8].Ids }; return l; };
                    s.Drivers.Packs.Clear();
                    break;
                }
                case "drivers#buscando":
                    s.Drivers.NewCatalog = () => new SlowCatalog();
                    _ = s.Drivers.Search();
                    break;
                case "virustotal":
                    AppSettings.Current.VirusTotalKey = null;
                    s.VirusTotal.Programs = new List<VtProgram>();
                    s.VirusTotal.Finished = null;
                    break;
                case "virustotal#local":
                case "virustotal#resultado":
                case "virustotal#meio":
                case "processos#conferidos":
                    AppSettings.Current.VirusTotalKey = page == "virustotal#local" ? null : Secret.Protect(new string('0', 64));
                    var list = new List<VtProgram>
                    {
                        V("Atualizador de Mídia", @"C:\Users\Home\AppData\Local\Temp\mediaupd\mediaupd.exe", SignState.Unsigned, "", 38, true, "trojan.agenttesla/msil"),
                        V("Rufus", @"C:\Users\Home\Downloads\rufus-4.9p.exe", SignState.Signed, "Akeo Consulting", 1),
                        V("Arduino IDE", @"C:\Program Files\Arduino IDE\Arduino IDE.exe", SignState.Signed, "Arduino SA", count: 7), V("Discord", @"C:\Users\Home\AppData\Local\Discord\app-1.0.9219\Discord.exe", SignState.Signed, "Discord Inc.", count: 6),
                        V("Epic Games Launcher", @"C:\Program Files (x86)\Epic Games\Launcher\Portal\Binaries\Win64\EpicGamesLauncher.exe", SignState.Signed, "Epic Games", count: 4), V("Google Chrome", @"C:\Program Files\Google\Chrome\Application\chrome.exe", SignState.Signed, "Google LLC", count: 34),
                        V("Ollama", @"C:\Users\Home\AppData\Local\Programs\Ollama\ollama.exe", SignState.Signed, "Ollama Inc.", count: 2), V("Steam", @"C:\Program Files (x86)\Steam\steam.exe", SignState.Signed, "Valve Corp.", count: 9),
                        V("WireGuard", @"C:\Program Files\WireGuard\wireguard.exe", SignState.Signed, "WireGuard LLC"), V("meu-programa", @"C:\Projetos\meu-programa\meu-programa.exe", SignState.Unsigned, "", 0, false)
                    };
                    for (int i = 0; i < 26; i++) list.Add(V("Programa " + (i + 1), @"C:\Program Files\Programa\p.exe", SignState.Signed, "Fabricante"));
                    for (int i = 0; i < 58; i++) list.Add(V("Serviço do Windows " + (i + 1), @"C:\Windows\System32\svchost.exe", SignState.Microsoft, "Microsoft Windows", state: VtState.Trusted));
                    if (page.EndsWith("meio")) foreach (var p in list.Where(p => p.State == VtState.Done).Skip(5)) { p.State = VtState.Waiting; p.Report = null; }
                    if (page.EndsWith("meio")) list.RemoveAt(0);
                    list.Add(V("svchost", @"C:\Users\Home\AppData\Roaming\svchost.exe", SignState.Unsigned, "", 0, false));
                    if (page.EndsWith("local")) foreach (var p in list.Where(p => p.State == VtState.Done)) { p.State = VtState.Local; p.Report = null; }
                    foreach (var p in list) p.Odd = Suspicion.Of(p.Path, p.Sign, new Suspicion.Places { Windows = @"C:\Windows", Temp = @"C:\Users\Home\AppData\Local\Temp", Roaming = @"C:\Users\Home\AppData\Roaming" });
                    s.VirusTotal.Programs = VirusTotalScan.Sort(list);
                    s.VirusTotal.Finished = DateTime.Now.AddMinutes(-3);
                    ((App.Current.Shell?.CurrentPage as Views.VirusTotalPage)?.FindName("View") as Views.VirusTotalView)?.Rebuild();
                    break;
                case "virustotal#chave":
                    typeof(Views.VirusTotalView).GetMethod("ChangeKeyClick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(((Views.VirusTotalPage)App.Current.Shell!.CurrentPage!).FindName("View"), new object?[] { null, null });
                    break;
                case "automatico":
                case "automatico#desligado":
                    AppSettings.Current.SmartBoost = page == "automatico";
                    break;
                case "suporte":
                    s.Support.Agent = s.Support.Winget = null;
                    break;
                case "suporte#enviando":
                case "suporte#pronto":
                case "suporte#erro":
                    App.Current.Shell!.Go("suporte");
                    var ask = (Views.SupportPage)App.Current.Shell.CurrentPage!;
                    s.Support.Agent = page.EndsWith("enviando") ? new AgentNews { Step = AgentStep.Working, Text = "Baixando o GLPI Agent", Progress = .62 }
                        : page.EndsWith("pronto") ? new AgentNews { Step = AgentStep.Sent, Text = "Enviados à Compuword" }
                        : new AgentNews { Step = AgentStep.Failed, Text = "Não foram enviados, porque você não autorizou" };
                    s.Support.Winget = page.EndsWith("pronto") ? new AgentNews { Part = AgentNews.Winget, Step = AgentStep.Working, Text = "Instalando o winget, da Microsoft. São mais de 200 MB; pode usar o PC normalmente" } : null;
                    ask.Pretend(new SupportRequest { Name = "Maria Souza", Phone = "(11) 98765-4321", IsCompany = true, Company = "Padaria Central", Machine = "RECEPCAO-01", Windows = "Windows 11 Pro 25H2" });
                    break;
            }
            (((App.Current.Shell?.CurrentPage as Views.ToolsPage)?.FindName("SystemTab")) as Views.SystemCheckView)?.Refresh();
        }

        private static NetUser U(string name, int n, params string[] remotes) { var u = new NetUser { Name = name, Connections = n }; u.Remotes.AddRange(remotes); return u; }
        private static HealthItem H(string title, string icon, Level level, string detail, string? action, string? page) => new() { Title = title, Icon = icon, Level = level.ToString(), Detail = detail, Action = action, Page = page };
    }
}
