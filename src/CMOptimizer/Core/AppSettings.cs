using System;
using System.Collections.Generic;

namespace CMOptimizer.Core
{
    public sealed class QuickLink
    {
        public string Name { get; set; } = "";
        public string Target { get; set; } = "";
    }

    /// <summary>Preferências do usuário, gravadas em configuracoes.json.</summary>
    public sealed class AppSettings
    {
        /// <summary>sistema, claro ou escuro.</summary>
        public string Theme { get; set; } = "sistema";
        public bool StartWithWindows { get; set; }
        public bool CloseToTray { get; set; }
        public bool AlwaysAdmin { get; set; }
        public bool DesktopBar { get; set; }
        public double? DesktopBarLeft { get; set; }
        public double? DesktopBarTop { get; set; }

        /// <summary>Otimização automática em segundo plano; os campos Care dizem do que ela cuida.</summary>
        public bool SmartBoost { get; set; }
        public bool CareMemory { get; set; } = true;
        public int SmartBoostRamPercent { get; set; } = 80;
        public bool CareTemp { get; set; } = true;
        public int CareTempMB { get; set; } = 1024;
        public bool CareDisk { get; set; } = true;
        public bool CareCpu { get; set; } = true;
        public bool CareNotify { get; set; } = true;
        /// <summary>Liberar a memória de tantos em tantos minutos, mesmo sem passar do limite. Zero: não.</summary>
        public int MemoryEvery { get; set; }
        /// <summary>Até que versão das escolhas iniciais este arquivo já passou (2: otimização automática ligada).</summary>
        public int Revision { get; set; }
        public bool CareIntroSeen { get; set; }
        public bool TrayHintSeen { get; set; }

        public bool BoostCleansTemp { get; set; } = true;
        public bool BoostPurgesStandby { get; set; }

        /// <summary>Procurar versão nova ao abrir, baixar e trocar sozinho.</summary>
        public bool AutoUpdate { get; set; } = true;
        /// <summary>Versão que não abriu neste PC e foi desfeita: não tenta essa de novo.</summary>
        public string? BadVersion { get; set; }

        /// <summary>Para que a pessoa usa o PC: fps, resposta, internet, tudo ou trabalho. Vazio: ainda não disse.</summary>
        public string Goal { get; set; } = "";
        /// <summary>Ajustes que mudaram depois de aplicados e a pessoa preferiu deixar assim (o número de cada registro).</summary>
        public List<string> DriftKept { get; set; } = new();
        /// <summary>A primeira abertura (objetivo, análise e combinado) já passou.</summary>
        public bool WelcomeSeen { get; set; }
        /// <summary>Passos feitos da lista "Comece por aqui", na tela inicial.</summary>
        public List<string> FirstSteps { get; set; } = new();
        public bool FirstStepsHidden { get; set; }

        /// <summary>Modo Jogo: preparar o PC quando um jogo abre e desfazer quando ele fecha.</summary>
        public bool GameMode { get; set; }
        public bool GamePower { get; set; } = true;
        public bool GameBackground { get; set; } = true;
        public bool GameMemory { get; set; } = true;
        public bool GameTimer { get; set; }
        /// <summary>Programas (caminho completo) para fechar quando o jogo abre, e se voltam depois.</summary>
        public List<string> GameClose { get; set; } = new();
        public bool GameReopen { get; set; } = true;
        /// <summary>Jogos que a pessoa pôs na lista à mão e os que ela tirou.</summary>
        public List<string> GameAdded { get; set; } = new();
        public List<string> GameIgnored { get; set; } = new();

        /// <summary>Apps do Windows que a pessoa removeu por aqui, para achar de novo na Microsoft Store.</summary>
        public List<QuickLink> RemovedApps { get; set; } = new();

        /// <summary>Avisos ao lado do relógio: o interruptor geral e cada assunto.</summary>
        public bool Notices { get; set; } = true;
        public bool NoticeGame { get; set; } = true;
        /// <summary>Nada de avisos com um jogo ou uma apresentação em tela cheia.</summary>
        public bool NoticeQuiet { get; set; } = true;
        public bool Sounds { get; set; }
        /// <summary>Combinação que abre ou esconde o app de qualquer lugar, como "Ctrl+Alt+M". Vazio: nenhuma.</summary>
        public string Hotkey { get; set; } = "";

        public bool WarnTemp { get; set; } = true;
        public bool WarnNewStartup { get; set; } = true;
        public bool RestorePointBeforeBulk { get; set; } = true;

        public List<QuickLink> Links { get; set; } = new();
        /// <summary>Alvos de limpeza desmarcados ou marcados por escolha do usuário.</summary>
        public Dictionary<string, bool> CleanSelection { get; set; } = new();
        /// <summary>Executáveis (sem .exe) que a otimização nunca toca.</summary>
        public List<string> BoostIgnore { get; set; } = new();

        /// <summary>Chave da conta da pessoa no VirusTotal, protegida pelo Windows (nunca em texto puro).</summary>
        public string? VirusTotalKey { get; set; }
        /// <summary>Conferir também o que a Microsoft assinou.</summary>
        public bool VirusTotalAll { get; set; }

        /// <summary>Quem pediu suporte da última vez, para não digitar de novo.</summary>
        public string SupportName { get; set; } = "";
        public string SupportPhone { get; set; } = "";
        public bool SupportIsCompany { get; set; }
        public string SupportCompany { get; set; } = "";

        /// <summary>Janela pequena, com menu de ícones. Nulo: a pessoa ainda não escolheu, e o tamanho da tela decide.</summary>
        public bool? Compact { get; set; }
        public double CompactWidth { get; set; } = 460;
        public double CompactHeight { get; set; } = 660;
        /// <summary>Onde a janela compacta ficou da última vez; ela costuma morar num canto da tela.</summary>
        public double? CompactLeft { get; set; }
        public double? CompactTop { get; set; }
        public double WindowWidth { get; set; } = 1180;
        public double WindowHeight { get; set; } = DefaultHeight;
        /// <summary>Cabe o menu inteiro sem rolar.</summary>
        internal const double DefaultHeight = 880;
        public string? LastBoost { get; set; }
        public long TotalFreed { get; set; }

        private static AppSettings? _current;
        public static AppSettings Current => _current ??= Load();
        public static event Action? Saved;

        private static AppSettings Load() => Tidy(Json.Load<AppSettings>(AppPaths.SettingsFile) ?? new AppSettings());

        internal static AppSettings Tidy(AppSettings s)
        {
            s.Links ??= new List<QuickLink>();
            s.CleanSelection ??= new Dictionary<string, bool>();
            s.BoostIgnore ??= new List<string>();
            s.FirstSteps ??= new List<string>();
            s.DriftKept ??= new List<string>();
            s.RemovedApps ??= new List<QuickLink>();
            s.GameClose ??= new List<string>();
            s.GameAdded ??= new List<string>();
            s.GameIgnored ??= new List<string>();
            s.Goal ??= "";
            s.Hotkey ??= "";
            s.MemoryEvery = s.MemoryEvery is 15 or 30 or 60 ? s.MemoryEvery : 0;
            s.SupportName ??= "";
            s.SupportPhone ??= "";
            s.SupportCompany ??= "";
            // Até a 1.4 a janela nascia com 780 de altura; quem nunca mexeu nela ganha a nova, em que o menu cabe.
            if (Math.Abs(s.WindowHeight - 780) < 1 && Math.Abs(s.WindowWidth - 1180) < 1) s.WindowHeight = DefaultHeight;
            s.SmartBoostRamPercent = s.SmartBoostRamPercent.Clamp(60, 95);
            s.CareTempMB = s.CareTempMB.Clamp(100, 100_000);
            return s;
        }

        private static readonly object Gate = new();

        /// <summary>Pode vir da tela ou do trabalho de fundo; um de cada vez.</summary>
        public void Save()
        {
            try { lock (Gate) Json.Save(AppPaths.SettingsFile, this); }
            catch (Exception ex) { Log.Error("Não deu para gravar as configurações", ex); }
            Saved?.Invoke();
        }
    }
}
