using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    public sealed class ToolItem
    {
        public string Name { get; }
        public string Icon { get; }
        public string Hint { get; }
        /// <summary>Cada opção é "programa|argumentos"; a primeira que abrir vale.</summary>
        public string[] Targets { get; }
        /// <summary>Ação feita pelo próprio app, em vez de abrir algo.</summary>
        public string? BuiltIn { get; }

        public ToolItem(string name, string icon, string hint, params string[] targets) { Name = name; Icon = icon; Hint = hint; Targets = targets; }
        private ToolItem(string name, string icon, string hint, string builtIn, bool _) { Name = name; Icon = icon; Hint = hint; Targets = new string[0]; BuiltIn = builtIn; }
        public static ToolItem Internal(string name, string icon, string hint, string id) => new(name, icon, hint, id, true);

        public bool Open()
        {
            foreach (var t in Targets)
            {
                // Num Windows antigo, um endereço desconhecido abre a Store em vez de falhar.
                if (t.StartsWith("ms-", StringComparison.Ordinal) && !WindowsVersion.Current.Is10) continue;
                var p = t.Split(new[] { '|' }, 2);
                if (Runner.TryOpen(p[0], p.Length > 1 ? p[1] : null)) return true;
            }
            return false;
        }
    }

    public sealed class ToolGroup { public string Title { get; } public ToolItem[] Items { get; } public ToolGroup(string title, params ToolItem[] items) { Title = title; Items = items; } }

    public static class ToolCatalog
    {
        public static List<ToolGroup> Build(WindowsVersion win)
        {
            var capture = new List<ToolItem> { new("Captura de tela", "crop", "Recorta um pedaço da tela", "ms-screenclip:", "SnippingTool.exe") };
            if (win.Is10) capture.Add(ToolItem.Internal("Copiar texto da tela", "text-t", "Seleciona uma área e copia o texto que aparece nela", "ocr"));
            if (win.Is11) capture.Add(new("Gravar a tela", "video-camera", "Na Ferramenta de Captura, escolha o ícone de vídeo e clique em Novo", "SnippingTool.exe", "ms-screenclip:"));
            if (win.Is8) capture.Add(ToolItem.Internal("Pasta de capturas", "folder-open", "Onde o Windows guarda as capturas", "capturas"));
            if (!win.Is10) capture.Add(new("Gravador de som", "microphone", "Grava pelo microfone", "SoundRecorder.exe"));
            else capture.Add(new("Gravador de som", "microphone", "Grava pelo microfone", @"shell:AppsFolder\Microsoft.WindowsSoundRecorder_8wekyb3d8bbwe!App", "ms-windows-store://pdp/?ProductId=9WZDNCRFHWKN"));
            if (win.Build >= 22621) capture.Add(new("Legendas ao vivo", "closed-captioning", "Transcreve o áudio do PC na tela", Path.Combine(Runner.System32, "LiveCaptions.exe")));

            var list = new List<ToolGroup>
            {
                new("Captura e texto", capture.ToArray()),
                new("Dia a dia",
                    new ToolItem("Bloco de notas", "note", "", "notepad.exe"),
                    new ToolItem("Calculadora", "calculator", "", "calc.exe"),
                    new ToolItem("Relógio e alarmes", "clock", "", "ms-clock:"),
                    new ToolItem("Calendário", "calendar-blank", "", "outlookcal:", "https://outlook.live.com/calendar/"),
                    new ToolItem("Clima", "cloud-sun", "", "https://www.climatempo.com.br/"),
                    new ToolItem("Tradutor", "translate", "", "https://translate.google.com.br/?sl=auto&tl=pt"),
                    new ToolItem("Conversor de moedas", "currency-dollar", "", "https://www.google.com/search?q=conversor+de+moedas"),
                    new ToolItem("Busca por imagem", "image", "", "https://lens.google.com/")),
                new("Windows",
                    new ToolItem("Gerenciador de Tarefas", "pulse", "", "taskmgr.exe"),
                    new ToolItem("Gerenciador de Dispositivos", "plug", "", "devmgmt.msc"),
                    new ToolItem("Gerenciamento de Disco", "hard-drives", "", "diskmgmt.msc"),
                    new ToolItem("Serviços", "gear-six", "", "services.msc"),
                    new ToolItem("Agendador de Tarefas", "calendar-blank", "", "taskschd.msc"),
                    new ToolItem("Visualizador de Eventos", "list-bullets", "", "eventvwr.msc"),
                    new ToolItem("Monitor de Recursos", "chart-bar", "", "resmon.exe"),
                    new ToolItem("Histórico de confiabilidade", "heartbeat", "Travamentos e instalações dia a dia", "perfmon.exe|/rel"),
                    new ToolItem("Informações do sistema", "info", "", "msinfo32.exe"),
                    new ToolItem("Diagnóstico do DirectX", "graphics-card", "", "dxdiag.exe"),
                    new ToolItem("Diagnóstico de memória", "memory", "Testa a RAM ao reiniciar", "mdsched.exe"),
                    new ToolItem("Configuração do sistema", "sliders-horizontal", "", "msconfig.exe"),
                    new ToolItem("Editor do Registro", "tree-structure", "", "regedit.exe"),
                    new ToolItem("Painel de Controle", "squares-four", "", "control.exe"),
                    new ToolItem("Variáveis de ambiente", "code", "", "rundll32.exe|sysdm.cpl,EditEnvironmentVariables"),
                    new ToolItem("Terminal", "terminal-window", "", "wt.exe", "powershell.exe"),
                    new ToolItem("Todas as configurações", "list-checks", "A pasta com todos os atalhos do Painel de Controle", "explorer.exe|shell:::{ED7BA470-8E54-465E-825C-99712043E01C}"))
            };
            // Some com o que não teria como abrir neste Windows.
            return win.Is10 ? list : list.Select(g => new ToolGroup(g.Title, g.Items.Where(t => t.BuiltIn != null || t.Targets.Any(x => !x.StartsWith("ms-", StringComparison.Ordinal))).ToArray())).ToList();
        }

        public static string ScreenshotsFolder()
        {
            var p = Native.KnownFolder(Native.ScreenshotsFolder) ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");
            return Directory.Exists(p) ? p : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        }

        /// <summary>Aceita endereço de site, pasta, arquivo ou programa. Devolve null se não der para usar.</summary>
        public static string? NormalizeLink(string text)
        {
            var t = Environment.ExpandEnvironmentVariables(text.Trim().Trim('"'));
            if (t.Length == 0) return null;
            if (File.Exists(t) || Directory.Exists(t)) return t;
            if (Uri.TryCreate(t, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" or "ms-settings" or "mailto") return t;
            if (t.IndexOf(' ') < 0 && t.IndexOf('.') > 0 && t.IndexOf('\\') < 0 && Uri.TryCreate("https://" + t, UriKind.Absolute, out _)) return "https://" + t;
            return null;
        }
    }

    /// <summary>Tudo que as telas usam, montado uma vez só.</summary>
    public sealed class AppServices
    {
        public IRegistryStore Registry { get; }
        public ChangeHistory History { get; }
        public TweakService Tweaks { get; }
        public StartupService Startup { get; }
        public HealthService Health { get; }
        public InstalledAppsService Apps { get; }
        public WindowsVersion Windows { get; }
        public SystemCheckRunner SystemCheck { get; }
        public VirusTotalScan VirusTotal { get; }
        public DriverCheck Drivers { get; }
        public HeatMonitor Heat { get; }
        public LiveMeter Live { get; } = new();
        public SupportSession Support { get; } = new();
        public Updater Updater { get; } = new();
        public AutoCare Care { get; }
        public GameMode Game { get; }
        public AppTuner Tuner { get; }

        public AppServices(IRegistryStore registry, string? historyFile, WindowsVersion windows)
        {
            Registry = registry;
            Windows = windows;
            History = new ChangeHistory(registry, historyFile);
            Tweaks = new TweakService(registry, History, windows);
            Startup = new StartupService(registry, History, windows);
            Health = new HealthService(registry, Startup);
            Apps = new InstalledAppsService(registry);
            SystemCheck = new SystemCheckRunner(AppPaths.LastSystemCheckFile);
            VirusTotal = new VirusTotalScan(AppPaths.VirusTotalFile);
            Drivers = new DriverCheck(registry, windows.Build, historyFile == null ? null : AppPaths.DriversFile);
            Heat = new HeatMonitor(registry, windows);
            Care = new AutoCare(historyFile == null ? null : AppPaths.CareFile);
            Game = new GameMode(new GameLibrary(registry), historyFile == null ? null : AppPaths.GameStateFile, historyFile == null ? null : AppPaths.GamesFile);
            Tuner = new AppTuner(this);
        }

        private static AppServices? _current;
        internal static bool HasCurrent => _current != null;
        public static AppServices Current
        {
            get => _current ??= new AppServices(WindowsRegistry.Instance, AppPaths.HistoryFile, WindowsVersion.Current);
            internal set => _current = value;
        }
    }
}
