using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>
    /// Todos os ajustes do Windows que o app sabe fazer. Cada interruptor mostra o estado do recurso:
    /// ligado quer dizer que o recurso do Windows está ligado.
    /// </summary>
    public static class TweakCatalog
    {
        public const string Games = "jogos", Search = "pesquisa", Privacy = "privacidade", Performance = "desempenho", Taskbar = "barra", Explorer = "explorador", Network = "conexao";

        public static readonly TweakGroup[] Groups =
        {
            new(Games, "Jogos", "game-controller", "Modo de Jogo, jogos em janela, gravação e mouse"),
            new(Search, "Pesquisa", "magnifying-glass", "O que a pesquisa do Windows mostra e envia à Microsoft"),
            new(Privacy, "Privacidade e anúncios", "eye-slash", "Sugestões, anúncios, Copilot e dados enviados"),
            new(Performance, "Desempenho e energia", "lightning", "Plano de energia, efeitos visuais e apps em segundo plano"),
            new(Network, "Rede", "network", "Economia de energia da placa e limites de velocidade"),
            new(Taskbar, "Barra de tarefas e Iniciar", "layout", "Botões, posição e recomendações"),
            new(Explorer, "Explorador de Arquivos", "folder", "Extensões, arquivos ocultos e menu do botão direito")
        };

        private const string Adv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        private const string SearchSettings = @"Software\Microsoft\Windows\CurrentVersion\SearchSettings";
        private const string SearchKey = @"Software\Microsoft\Windows\CurrentVersion\Search";
        private const string Content = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
        private const string GpuPrefs = @"Software\Microsoft\DirectX\UserGpuPreferences";
        private const string UserExplorerPolicy = @"Software\Policies\Microsoft\Windows\Explorer";
        private const string CloudPolicy = @"SOFTWARE\Policies\Microsoft\Windows\CloudContent";
        private const string AiPolicy = @"SOFTWARE\Policies\Microsoft\Windows\WindowsAI";
        private const string EdgePolicy = @"SOFTWARE\Policies\Microsoft\Edge";
        private const string Media = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
        private const string Services = @"SYSTEM\CurrentControlSet\Services\";
        private const string FileSystem = @"SYSTEM\CurrentControlSet\Control\FileSystem";
        private const string Priority = @"SYSTEM\CurrentControlSet\Control\PriorityControl";

        public static List<Tweak> Build(WindowsVersion win)
        {
            var list = new List<Tweak>();
            void Add(Tweak t) => list.Add(t);

            // ==================== Jogos ====================
            Add(new ToggleTweak
            {
                Id = "modo-jogo", Group = Games, Title = "Modo de Jogo", Recommended = true, SettingsUri = "ms-settings:gaming-gamemode", When = ApplyWhen.NextOpen,
                Description = "O Windows dá prioridade ao jogo e segura atualizações e avisos enquanto você joga.",
                Values =
                {
                    ValueSpec.User(@"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1, 0, true),
                    ValueSpec.User(@"Software\Microsoft\GameBar", "AllowAutoGameMode", 1, 0, true, false)
                }
            });
            Add(DirectX("jogos-janela", "Otimizações para jogos em janela", "SwapEffectUpgradeEnable", true,
                "Jogos DirectX 10 e 11 em janela ou sem borda respondem mais rápido e ganham suporte a taxa variável e Auto HDR."));
            Add(DirectX("taxa-variavel", "Taxa de atualização variável", "VRROptimizeEnable", true,
                "Usa G-Sync ou FreeSync em jogos que não têm suporte próprio. Só faz diferença com monitor compatível."));
            Add(new ToggleTweak
            {
                Id = "hags", Group = Games, Title = "Agendamento de GPU por hardware", Recommended = null, SettingsUri = "ms-settings:display-advancedgraphics", When = ApplyWhen.Restart,
                Description = "A placa de vídeo cuida da própria fila. É exigido pela geração de quadros do DLSS 3; em placas antigas pode piorar.",
                Values = { ValueSpec.Machine(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2, 1, false) }
            });
            Add(new ToggleTweak
            {
                Id = "gravacao-jogos", Group = Games, Title = "Gravação de jogos da Game Bar", Recommended = false, SettingsUri = "ms-settings:gaming-gamedvr", When = ApplyWhen.NextOpen,
                Description = "Desligar economiza GPU e disco durante o jogo, mas o atalho de gravar (Win + Alt + R) deixa de funcionar.",
                Values =
                {
                    ValueSpec.User(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 1, 0, true),
                    ValueSpec.User(@"System\GameConfigStore", "GameDVR_Enabled", 1, 0, true)
                }
            });
            Add(new ToggleTweak
            {
                Id = "gamebar-controle", Group = Games, Title = "Abrir a Game Bar pelo botão do controle", Recommended = null, SettingsUri = "ms-settings:gaming-gamebar", When = ApplyWhen.NextOpen,
                Description = "O botão Xbox do controle abre a Game Bar por cima do jogo.",
                Values = { ValueSpec.User(@"Software\Microsoft\GameBar", "UseNexusForGameBarEnabled", 1, 0, true) }
            });
            Add(new ToggleTweak
            {
                Id = "precisao-ponteiro", Group = Games, Title = "Aceleração do mouse", Recommended = null, SettingsUri = "ms-settings:mousetouchpad",
                Description = "Chamada de \"Aprimorar precisão do ponteiro\" no Windows. Desligada, a mira anda sempre a mesma distância para o mesmo movimento.",
                Values =
                {
                    new ValueSpec(Hive.CurrentUser, @"Control Panel\Mouse", "MouseSpeed", RegValue.S("1"), RegValue.S("0"), true),
                    new ValueSpec(Hive.CurrentUser, @"Control Panel\Mouse", "MouseThreshold1", RegValue.S("6"), RegValue.S("0"), true, false),
                    new ValueSpec(Hive.CurrentUser, @"Control Panel\Mouse", "MouseThreshold2", RegValue.S("10"), RegValue.S("0"), true, false)
                },
                After = ApplyMouse
            });
            Add(new ToggleTweak
            {
                Id = "teclas-aderencia", Group = Games, Title = "Atalho das Teclas de Aderência", Recommended = false, SettingsUri = "ms-settings:easeofaccess-keyboard",
                Description = "É a janela que aparece ao apertar Shift cinco vezes. Desligar não afeta quem usa o recurso pelas Configurações.",
                Values = { new ValueSpec(Hive.CurrentUser, @"Control Panel\Accessibility\StickyKeys", "Flags", RegValue.S("510"), RegValue.S("506"), true) },
                After = ApplyStickyKeys
            });

            Add(new ToggleTweak
            {
                Id = "reserva-multimidia", Group = Games, Title = "Prioridade extra para jogos e som", Recommended = null, When = ApplyWhen.Restart,
                Description = "O Windows guarda 20% do processador para tarefas de fundo enquanto um jogo ou vídeo roda. Ligado, guarda só 10%, o menor valor que ele aceita. Ganho pequeno.",
                Values =
                {
                    ValueSpec.Machine(Media, "SystemResponsiveness", 10, 20, false),
                    new ValueSpec(Hive.LocalMachine, Media + @"\Tasks\Games", "Scheduling Category", RegValue.S("High"), RegValue.S("Medium"), false, false)
                }
            });
            Add(new ToggleTweak
            {
                Id = "relogio-global", Group = Games, Title = "Relógio de precisão para todos os programas", Recommended = null, Extra = true, When = ApplyWhen.Restart, Supported = v => v.Is11,
                Description = "Desde 2020, quando um programa pede um relógio mais preciso, só ele recebe. Ligado, vale para todos, como antes. Gasta mais energia e só ajuda jogos que engasgam em intervalos regulares.",
                Values = { ValueSpec.Machine(@"SYSTEM\CurrentControlSet\Control\Session Manager\kernel", "GlobalTimerResolutionRequests", 1, 0, false) }
            });

            // ==================== Pesquisa ====================
            if (win.HasSearchSuggestionSwitches)
            {
                Add(new ToggleTweak
                {
                    Id = "pesquisa-web", Group = Search, Title = "Resultados da web (Bing)", Advice = "tirar os resultados do Bing", Recommended = false, SettingsUri = "ms-settings:search",
                    Description = "Desligado, a pesquisa do Iniciar mostra só apps, arquivos e configurações do seu PC.",
                    AnyOffIsOff = true,
                    Values =
                    {
                        ValueSpec.User(SearchSettings, "IsWebSuggestionsEnabled", 1, 0, true),
                        ValueSpec.User(SearchKey, "BingSearchEnabled", 1, 0, true, false)
                    },
                    After = RestartSearch
                });
                Add(new ToggleTweak
                {
                    Id = "pesquisa-loja", Advice = "tirar as sugestões da Microsoft Store", Group = Search, Title = "Sugestões da Microsoft Store", Recommended = false, SettingsUri = "ms-settings:search",
                    Description = "Apps que você não tem, oferecidos no meio dos resultados.",
                    Values = { ValueSpec.User(SearchSettings, "IsStoreSuggestionsEnabled", 1, 0, true) },
                    After = RestartSearch
                });
            }
            else
            {
                Add(new ToggleTweak
                {
                    Id = "pesquisa-web", Group = Search, Title = "Resultados da web (Bing)", Advice = "tirar os resultados do Bing", Recommended = false, SettingsUri = "ms-settings:search",
                    Description = "Desligado, a pesquisa do Iniciar mostra só o que está no seu PC. O Explorador também deixa de sugerir pesquisas recentes.",
                    AnyOffIsOff = true,
                    Values =
                    {
                        ValueSpec.Policy(Hive.CurrentUser, UserExplorerPolicy, "DisableSearchBoxSuggestions", 1),
                        ValueSpec.User(SearchKey, "BingSearchEnabled", 1, 0, true, false)
                    },
                    After = RestartSearch
                });
            }
            Add(new ToggleTweak
            {
                Id = "pesquisa-destaques", Advice = "tirar os destaques da pesquisa", Group = Search, Title = "Destaques da pesquisa", Recommended = false, SettingsUri = "ms-settings:search",
                Description = "Ilustrações, datas comemorativas e notícias na caixa de pesquisa.",
                Values =
                {
                    ValueSpec.User(SearchSettings, "IsDynamicSearchBoxEnabled", 1, 0, true),
                    ValueSpec.User(@"Software\Microsoft\Windows\CurrentVersion\Feeds\DSB", "ShowDynamicContent", 1, 0, true, false)
                },
                After = RestartSearch
            });
            Add(new ToggleTweak
            {
                Id = "pesquisa-nuvem", Group = Search, Title = "Conteúdo da nuvem da sua conta", Recommended = null, SettingsUri = "ms-settings:search",
                Description = "Inclui e-mails do Outlook e arquivos do OneDrive nos resultados.",
                Values =
                {
                    ValueSpec.User(SearchSettings, "IsMSACloudSearchEnabled", 1, 0, true),
                    ValueSpec.User(SearchSettings, "IsAADCloudSearchEnabled", 1, 0, true)
                },
                After = RestartSearch
            });
            Add(new ToggleTweak
            {
                Id = "pesquisa-historico", Group = Search, Title = "Histórico de pesquisa neste PC", Recommended = null, SettingsUri = "ms-settings:search",
                Description = "Guarda o que você pesquisou para sugerir depois.",
                Values = { ValueSpec.User(SearchSettings, "IsDeviceSearchHistoryEnabled", 1, 0, true) },
                After = RestartSearch
            });
            Add(new ToggleTweak
            {
                Id = "pesquisa-cortana", Group = Search, Title = "Cortana na pesquisa", Recommended = false, Supported = v => !v.Is11, When = ApplyWhen.SignOut,
                Description = "A assistente que a Microsoft aposentou, mas que ainda responde na pesquisa do Windows 10.",
                Values = { ValueSpec.Policy(Hive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\Windows Search", "AllowCortana", 0) }
            });
            Add(Choice("pesquisa-caixa", Search, "Pesquisa na barra de tarefas", "Como o botão de pesquisa aparece ao lado do Iniciar.", "ms-settings:taskbar",
                SearchKey, "SearchboxTaskbarMode", win.Is11 ? 2 : 2,
                win.Is11 ? new[] { ("Oculta", 0), ("Só o ícone", 1), ("Caixa de pesquisa", 2), ("Ícone e texto", 3) }
                         : new[] { ("Oculta", 0), ("Só o ícone", 1), ("Caixa de pesquisa", 2) }));

            // ==================== Privacidade e anúncios ====================
            Add(new ToggleTweak
            {
                Id = "anuncios-id", Group = Privacy, Title = "ID de anúncio", Recommended = false, SettingsUri = "ms-settings:privacy-general",
                Description = "Código que os apps usam para mostrar anúncios com base no que você faz.",
                Values = { ValueSpec.User(@"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 1, 0, true) }
            });
            Add(new ToggleTweak
            {
                Id = "sugestoes-windows", Advice = "tirar as dicas e sugestões do Windows", Group = Privacy, Title = "Dicas e sugestões do Windows", Recommended = false, SettingsUri = "ms-settings:notifications",
                Description = "Avisos de \"aproveite melhor o Windows\", conteúdo sugerido nas Configurações e tela de novidades após atualizar.",
                Values =
                {
                    ValueSpec.User(Content, "SubscribedContent-338389Enabled", 1, 0, true),
                    ValueSpec.User(Content, "SubscribedContent-310093Enabled", 1, 0, true),
                    ValueSpec.User(Content, "SubscribedContent-338393Enabled", 1, 0, true),
                    ValueSpec.User(Content, "SubscribedContent-353694Enabled", 1, 0, true),
                    ValueSpec.User(Content, "SubscribedContent-353696Enabled", 1, 0, true),
                    ValueSpec.User(Content, "SoftLandingEnabled", 1, 0, true, false),
                    ValueSpec.User(@"Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement", "ScoobeSystemSettingEnabled", 1, 0, true),
                    ValueSpec.User(@"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\Windows.SystemToast.Suggested", "Enabled", 1, 0, true, false)
                }
            });
            Add(new ToggleTweak
            {
                Id = "apps-sugeridos", Group = Privacy, Title = "Instalação automática de apps sugeridos", Recommended = false,
                Description = "O Windows pode baixar jogos e apps de parceiros sem perguntar.",
                Values =
                {
                    ValueSpec.User(Content, "SilentInstalledAppsEnabled", 1, 0, true),
                    ValueSpec.User(Content, "PreInstalledAppsEnabled", 1, 0, true, false),
                    ValueSpec.User(Content, "OemPreInstalledAppsEnabled", 1, 0, true, false)
                }
            });
            Add(new ToggleTweak
            {
                Id = "anuncios-explorador", Advice = "tirar os anúncios do Explorador", Group = Privacy, Title = "Anúncios no Explorador de Arquivos", Recommended = false,
                Description = "Avisos do OneDrive e do Microsoft 365 dentro das pastas.",
                Values = { ValueSpec.User(Adv, "ShowSyncProviderNotifications", 1, 0, true) }
            });
            Add(new ToggleTweak
            {
                Id = "tela-bloqueio", Group = Privacy, Title = "Curiosidades na tela de bloqueio", Recommended = null, SettingsUri = "ms-settings:lockscreen",
                Description = "Textos e dicas sobre a foto do dia.",
                Values =
                {
                    ValueSpec.User(Content, "SubscribedContent-338387Enabled", 1, 0, true),
                    ValueSpec.User(Content, "RotatingLockScreenOverlayEnabled", 1, 0, true)
                }
            });
            Add(new ToggleTweak
            {
                Id = "experiencias", Group = Privacy, Title = "Experiências personalizadas", Recommended = false, SettingsUri = "ms-settings:privacy-feedback",
                Description = "A Microsoft usa seus dados de diagnóstico para escolher dicas e ofertas.",
                Values = { ValueSpec.User(@"Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 1, 0, true) }
            });
            Add(new ToggleTweak
            {
                Id = "diagnostico", Group = Privacy, Title = "Dados de diagnóstico opcionais", Recommended = false, SettingsUri = "ms-settings:privacy-feedback",
                Description = "Sites visitados, uso de apps e detalhes de erros. Os dados obrigatórios continuam sendo enviados.",
                Values = { ValueSpec.Machine(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\DataCollection", "AllowTelemetry", 3, 1, true) }
            });
            Add(new ToggleTweak
            {
                Id = "servico-telemetria", Group = Privacy, Title = "Serviço de telemetria (DiagTrack)", Recommended = null, When = ApplyWhen.Restart, Present = r => r.KeyExists(Hive.LocalMachine, Services + "DiagTrack"),
                Description = "É quem coleta e envia os dados de diagnóstico. Em PC de empresa, confirme antes: ferramentas de gestão da Microsoft dependem dele.",
                Values = { ValueSpec.Machine(Services + "DiagTrack", "Start", 2, 4, true) }
            });
            Add(new ToggleTweak
            {
                Id = "digitacao", Advice = "parar de enviar o que você digita", Group = Privacy, Title = "Envio do que você digita e escreve", Recommended = false, SettingsUri = "ms-settings:privacy-speechtyping",
                Description = "Amostras de escrita usadas para melhorar o reconhecimento de texto.",
                Values =
                {
                    ValueSpec.User(@"Software\Microsoft\Input\TIPC", "Enabled", 1, 0, true),
                    ValueSpec.User(@"Software\Microsoft\InputPersonalization", "RestrictImplicitInkCollection", 0, 1, true),
                    ValueSpec.User(@"Software\Microsoft\InputPersonalization", "RestrictImplicitTextCollection", 0, 1, true),
                    ValueSpec.User(@"Software\Microsoft\InputPersonalization\TrainedDataStore", "HarvestContacts", 1, 0, true, false)
                }
            });
            Add(new ToggleTweak
            {
                Id = "atividades", Group = Privacy, Title = "Histórico de atividades", Recommended = false, SettingsUri = "ms-settings:privacy-activityhistory", When = ApplyWhen.SignOut,
                Description = "Lista de apps e arquivos que você abriu, com opção de enviar à Microsoft.",
                Values =
                {
                    ValueSpec.Policy(Hive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System", "PublishUserActivities", 0),
                    ValueSpec.Policy(Hive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System", "UploadUserActivities", 0)
                }
            });
            Add(new ToggleTweak
            {
                Id = "opiniao", Advice = "parar os pedidos de opinião", Group = Privacy, Title = "Pedidos de opinião", Recommended = false, SettingsUri = "ms-settings:privacy-feedback",
                Description = "Janelas perguntando o que você acha do Windows.",
                Values = { new ValueSpec(Hive.CurrentUser, @"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", null, RegValue.D(0), true) }
            });
            Add(new ToggleTweak
            {
                Id = "copilot", Group = Privacy, Title = "Copilot no Windows", Recommended = null, Supported = v => v.Is11, When = ApplyWhen.SignOut,
                Description = "Tira o Copilot da barra e do sistema. O app Copilot pode ser removido na página Aplicativos.",
                Values =
                {
                    ValueSpec.Policy(Hive.CurrentUser, @"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1),
                    ValueSpec.User(Adv, "ShowCopilotButton", 1, 0, true, false)
                },
                AnyOffIsOff = true
            });
            Add(new ToggleTweak
            {
                Id = "recall", Group = Privacy, Title = "Recall (fotos da tela)", Recommended = false, Supported = v => v.Build >= 26100, When = ApplyWhen.Restart, SettingsUri = "ms-settings:privacy",
                Description = "Em PCs Copilot+, o Windows fotografa a tela de tempos em tempos para você pesquisar depois. Nos outros PCs, isto só garante que continue desligado.",
                AnyOffIsOff = true,
                Values =
                {
                    ValueSpec.Policy(Hive.LocalMachine, AiPolicy, "DisableAIDataAnalysis", 1),
                    ValueSpec.Policy(Hive.LocalMachine, AiPolicy, "AllowRecallEnablement", 0, false)
                }
            });

            // ==================== Desempenho e energia ====================
            Add(PowerPlan());
            Add(new ToggleTweak
            {
                Id = "primeiro-plano", Advice = "devolver a prioridade ao programa em uso", Group = Performance, Title = "Prioridade para o programa em uso", Recommended = true,
                Description = "O programa que está na sua frente recebe mais tempo do processador. É o normal do Windows, mas alguns otimizadores trocam.",
                CustomRead = r => ((r.GetInt(Hive.LocalMachine, Priority, "Win32PrioritySeparation") ?? 2) & 3) != 0,
                CustomWrite = (tx, on) => tx.Set(Hive.LocalMachine, Priority, "Win32PrioritySeparation", RegValue.D(on ? 38 : 24)), NeedsAdmin = true
            });
            Add(new ToggleTweak
            {
                Id = "suspensao-usb", Group = Performance, Title = "Suspender portas USB paradas", Recommended = null, Present = _ => PowerValue(UsbGroup, UsbSuspend) != null,
                Description = "Na tomada, o Windows corta a energia de portas USB sem uso. Desligue se o mouse, o headset ou uma placa ligada na USB some ou demora a responder.",
                CustomRead = _ => PowerValue(UsbGroup, UsbSuspend) != 0,
                CustomWrite = (tx, on) => PowerChange(tx, UsbGroup, UsbSuspend, on ? 1u : 0u)
            });
            Add(new ToggleTweak
            {
                Id = "economia-apps", Group = Performance, Title = "Limitar programas de fundo para poupar energia", Recommended = null, Extra = true, When = ApplyWhen.Restart, Supported = v => v.Build >= 16299,
                Description = "O Windows roda o que está em segundo plano nos núcleos econômicos. Desligar aumenta o consumo e o calor; em notebook, a bateria dura menos.",
                Values = { new ValueSpec(Hive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", null, RegValue.D(1), true) }
            });
            Add(new ToggleTweak
            {
                Id = "compressao-memoria", Group = Performance, Title = "Compactar a memória dos programas parados", Recommended = null, Extra = true, When = ApplyWhen.Restart, Supported = v => v.Is10, NeedsAdmin = true,
                Description = "Evita usar o disco quando a memória enche, em troca de um pouco de processador. Só desligue com 16 GB ou mais; com menos, o PC fica mais lento.",
                CustomRead = ReadCompression,
                CustomWrite = (tx, on) => tx.Custom("compressao-memoria", "", on ? "0" : "1", on ? "1" : "0", () => SetCompression(on))
            });
            Add(new ToggleTweak
            {
                Id = "transparencia", Group = Performance, Title = "Efeitos de transparência", Recommended = null, SettingsUri = "ms-settings:personalization-colors",
                Description = "O fundo translúcido do Iniciar e da barra. Desligar alivia placas de vídeo simples.",
                Values = { ValueSpec.User(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 1, 0, true) },
                After = _ => Native.BroadcastSetting("ImmersiveColorSet")
            });
            Add(new ToggleTweak
            {
                Id = "animacoes", Group = Performance, Title = "Animações do Windows", Recommended = null, SettingsUri = "ms-settings:easeofaccess-visualeffects",
                Description = "Janelas e menus deslizam ao abrir e fechar. Desligadas, tudo aparece na hora.",
                CustomRead = _ => ReadAnimations(),
                CustomWrite = (tx, on) => tx.Custom("animacoes", "", ReadAnimations() ? "1" : "0", on ? "1" : "0", () => SetAnimations(on))
            });
            Add(new ToggleTweak
            {
                Id = "apps-segundo-plano", Group = Performance, Title = "Apps da Store em segundo plano", Recommended = null, When = ApplyWhen.SignOut, SettingsUri = "ms-settings:appsfeatures",
                Description = "Desligar economiza memória e bateria, mas WhatsApp, Alarmes e Vincular ao Celular deixam de avisar com o app fechado.",
                AnyOffIsOff = true,
                Values = win.Is11
                    ? new List<ValueSpec> { ValueSpec.Policy(Hive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsRunInBackground", 2) }
                    : new List<ValueSpec> { ValueSpec.User(@"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 0, 1, true) }
            });
            Add(new ToggleTweak
            {
                Id = "edge-segundo-plano", Advice = "fechar o Edge de vez ao sair dele", Group = Performance, Title = "Edge em segundo plano", Recommended = false, When = ApplyWhen.NextOpen,
                Description = "O Edge abre junto com o Windows e continua rodando depois de fechado. Desligar vale para quem usa outro navegador.",
                Values =
                {
                    ValueSpec.Policy(Hive.LocalMachine, EdgePolicy, "StartupBoostEnabled", 0),
                    ValueSpec.Policy(Hive.LocalMachine, EdgePolicy, "BackgroundModeEnabled", 0)
                }
            });
            Add(new ToggleTweak
            {
                Id = "inicializacao-rapida", Group = Performance, Title = "Inicialização rápida", Recommended = null, When = ApplyWhen.Restart,
                Description = "Liga o PC mais depressa guardando parte do sistema no disco. Desligue se drivers falham ao ligar ou se você usa outro sistema junto.",
                Values = { ValueSpec.Machine(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", 1, 0, true) }
            });
            Add(new ToggleTweak
            {
                Id = "atraso-inicializacao", Group = Performance, Title = "Espera para abrir os apps da inicialização", Recommended = null, When = ApplyWhen.SignOut,
                Description = "O Windows segura os apps por alguns segundos para a área de trabalho aparecer antes. Em SSD, dá para desligar.",
                Values =
                {
                    new ValueSpec(Hive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "Startupdelayinmsec", null, RegValue.D(0), true),
                    new ValueSpec(Hive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "WaitForIdleState", null, RegValue.D(0), true, false)
                }
            });
            Add(new ToggleTweak
            {
                Id = "entrega-outros-pcs", Advice = "parar de enviar atualizações para outros PCs", Group = Performance, Title = "Enviar atualizações para outros PCs", Recommended = false, SettingsUri = "ms-settings:delivery-optimization",
                Description = "Seu PC usa a internet para mandar pedaços de atualizações a outros computadores.",
                Values = { new ValueSpec(Hive.Users, @"S-1-5-20\Software\Microsoft\Windows\CurrentVersion\DeliveryOptimization\Settings", "DownloadMode", RegValue.D(1), RegValue.D(0), true) }
            });
            Add(new ToggleTweak
            {
                Id = "trim", Advice = "ligar o TRIM do SSD", Group = Performance, Title = "TRIM do SSD", Recommended = true,
                Description = "Avisa o SSD quais blocos ficaram livres, para ele continuar rápido. Já vem ligado; se não estiver, alguém desligou.",
                Values = { ValueSpec.Machine(FileSystem, "DisableDeleteNotification", 0, 1, true) }
            });
            Add(new ToggleTweak
            {
                Id = "ultimo-acesso", Group = Performance, Title = "Anotar quando cada arquivo foi aberto", Recommended = null, When = ApplyWhen.Restart, NeedsAdmin = true,
                Description = "Desligar evita uma gravação no disco a cada arquivo aberto. Alguns programas de cópia de segurança usam essa data.",
                CustomRead = r => ((r.GetInt(Hive.LocalMachine, FileSystem, "NtfsDisableLastAccessUpdate") ?? (win.Is10 ? 0 : 1)) & 1) == 0,
                // Do Windows 10 1803 em diante, o bit mais alto diz que a escolha é da pessoa, e o Windows não troca ao ligar.
                CustomWrite = (tx, on) => tx.Set(Hive.LocalMachine, FileSystem, "NtfsDisableLastAccessUpdate", RegValue.D((win.Build >= 17134 ? int.MinValue : 0) | (on ? 0 : 1)))
            });
            Add(new ToggleTweak
            {
                Id = "servico-mapas", Group = Performance, Title = "Serviço de mapas offline", Recommended = false, When = ApplyWhen.Restart, Supported = v => v.Is10, Present = r => r.KeyExists(Hive.LocalMachine, Services + "MapsBroker"),
                Description = "Fica ligado para atualizar mapas baixados. Desligado, ele só abre se um app de mapas pedir.",
                Values = { ValueSpec.Machine(Services + "MapsBroker", "Start", 2, 3, true) }
            });
            Add(new ToggleTweak
            {
                Id = "sensor-armazenamento", Group = Performance, Title = "Sensor de Armazenamento", Recommended = null, SettingsUri = "ms-settings:storagepolicies",
                Description = "O próprio Windows apaga temporários e itens antigos da Lixeira quando falta espaço.",
                Values = { ValueSpec.User(@"Software\Microsoft\Windows\CurrentVersion\StorageSense\Parameters\StoragePolicy", "01", 1, 0, false) }
            });
            Add(new ToggleTweak
            {
                Id = "hibernacao", Group = Performance, Title = "Hibernação", Recommended = null, NeedsAdmin = true, SettingsUri = "ms-settings:powersleep",
                Description = win.Is8 ? "Reserva no disco C: um arquivo de até 40% da sua memória RAM. Desligar libera esse espaço e também desliga a Inicialização rápida."
                                      : "Reserva no disco C: um arquivo de cerca de 75% da sua memória RAM. Desligar libera esse espaço, e o PC passa a só suspender ou desligar.",
                CustomRead = r => (r.GetInt(Hive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled") ??
                                   r.GetInt(Hive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabledDefault") ?? 0) != 0,
                CustomWrite = (tx, on) => tx.Custom("hibernacao", "", on ? "off" : "on", on ? "on" : "off", () => SetHibernation(on ? "on" : "off"))
            });

            // ==================== Rede ====================
            Add(new ToggleTweak
            {
                Id = "limite-multimidia", Group = Network, Title = "Segurar a rede enquanto toca som ou vídeo", Recommended = null, When = ApplyWhen.Restart,
                Description = "Com som ou vídeo tocando, o Windows processa só 10 pacotes por milissegundo. Desligue se o download cai quando você ouve música, o que só acontece em conexões de 1 Gbps ou mais.",
                Values = { ValueSpec.Machine(Media, "NetworkThrottlingIndex", 10, -1, true) }
            });
            Add(new ToggleTweak
            {
                Id = "energia-rede", Group = Network, Title = "Desligar a placa de rede para poupar energia", Recommended = null, When = ApplyWhen.Restart, NeedsAdmin = true, Present = r => NicKey(r) != null,
                Description = "O Windows pode cortar a energia da placa quando ela fica parada, e a conexão demora a voltar. Desligado, a rede também deixa de acordar o PC.",
                CustomRead = r => ((NicKey(r) is { } k ? r.GetInt(Hive.LocalMachine, k, "PnPCapabilities") : null) ?? 0) is var v && (v & 8) == 0,
                CustomWrite = (tx, on) => tx.Set(Hive.LocalMachine, NeedNic(tx.Registry), "PnPCapabilities", RegValue.D(on ? 0 : 24))
            });
            Add(Nic("ethernet-verde", "Ethernet com economia de energia (EEE)", "*EEE", false,
                "A placa cochila entre um pacote e outro. Desligue se a conexão por cabo cai ou oscila; o consumo sobe menos de 1 watt."));
            Add(Nic("agrupar-pacotes", "Agrupar pacotes antes de avisar o processador", "*InterruptModeration", true,
                "Junta vários pacotes num aviso só. Desligar tira frações de milissegundo do atraso e gasta mais processador; em downloads rápidos, atrapalha."));
            Add(new ToggleTweak
            {
                Id = "confirmar-pacotes", Group = Network, Title = "Confirmar cada pacote na hora", Recommended = null, Extra = true, When = ApplyWhen.Restart, NeedsAdmin = true, Present = r => Nic() != null,
                Description = "O Windows espera juntar dois pacotes antes de confirmar. Ligado, responde a cada um. Só muda jogos que usam TCP, e a maioria usa UDP.",
                CustomRead = r => Nic() is { } id && r.GetInt(Hive.LocalMachine, NicTcp + id, "TcpAckFrequency") == 1,
                CustomWrite = (tx, on) => tx.Put(Hive.LocalMachine, NicTcp + (Nic() ?? throw NoNic()), "TcpAckFrequency", on ? RegValue.D(1) : null)
            });

            // ==================== Barra de tarefas e Iniciar ====================
            Add(Choice("agrupar", Taskbar, "Agrupar janelas do mesmo app", "Separadas, cada janela ganha um botão com o nome.", "ms-settings:taskbar", Adv, "TaskbarGlomLevel", 0,
                new[] { ("Sempre", 0), ("Só com a barra cheia", 1), ("Nunca", 2) }));
            if (win.Is11)
            {
                Add(Choice("alinhamento", Taskbar, "Posição dos ícones", "Onde ficam o Iniciar e os apps na barra.", "ms-settings:taskbar", Adv, "TaskbarAl", 1, new[] { ("Centro", 1), ("Esquerda", 0) }));
                Add(new ToggleTweak
                {
                    Id = "finalizar-tarefa", Group = Taskbar, Title = "\"Finalizar tarefa\" no botão direito", Recommended = true, SettingsUri = "ms-settings:developers", Supported = v => v.Build >= 22621,
                    Description = "Clique com o botão direito num app travado na barra e encerre sem abrir o Gerenciador de Tarefas.",
                    Values = { ValueSpec.User(Adv + @"\TaskbarDeveloperSettings", "TaskbarEndTask", 1, 0, false) },
                    After = Tray
                });
                Add(new ToggleTweak
                {
                    Id = "widgets", Group = Taskbar, Title = "Widgets", Recommended = null, SettingsUri = "ms-settings:taskbar", When = ApplyWhen.SignOut,
                    Description = "Notícias e previsão do tempo no canto da barra. Desligar também encerra o serviço que roda por trás.",
                    Values = { ValueSpec.Policy(Hive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0) }
                });
                Add(new ToggleTweak
                {
                    Id = "iniciar-recomendacoes", Group = Taskbar, Title = "Dicas e apps sugeridos no Iniciar", Recommended = false, SettingsUri = "ms-settings:personalization-start",
                    Description = "Recomendações de apps e lembretes da conta Microsoft no menu Iniciar.",
                    Values =
                    {
                        ValueSpec.User(Adv, "Start_IrisRecommendations", 1, 0, true),
                        ValueSpec.User(Adv, "Start_AccountNotifications", 1, 0, true),
                        ValueSpec.User(Content, "SubscribedContent-338388Enabled", 1, 0, true, false),
                        ValueSpec.User(Content, "SystemPaneSuggestionsEnabled", 1, 0, true, false)
                    }
                });
            }
            else
            {
                Add(new ToggleTweak
                {
                    Id = "iniciar-recomendacoes", Group = Taskbar, Title = "Apps sugeridos no Iniciar", Recommended = false, SettingsUri = "ms-settings:personalization-start",
                    Description = "Propagandas de apps no menu Iniciar.",
                    Values =
                    {
                        ValueSpec.User(Content, "SubscribedContent-338388Enabled", 1, 0, true),
                        ValueSpec.User(Content, "SystemPaneSuggestionsEnabled", 1, 0, true)
                    }
                });
            }
            Add(new ToggleTweak
            {
                Id = "visao-tarefas", Group = Taskbar, Title = "Botão Visão de Tarefas", Recommended = null, SettingsUri = "ms-settings:taskbar",
                Description = "O atalho Win + Tab continua funcionando sem o botão.",
                Values = { ValueSpec.User(Adv, "ShowTaskViewButton", 1, 0, true) },
                After = Tray
            });
            Add(new ToggleTweak
            {
                Id = "segundos", Group = Taskbar, Title = "Segundos no relógio", Recommended = null, SettingsUri = "ms-settings:taskbar", When = win.Is11 ? ApplyWhen.Now : ApplyWhen.Explorer,
                Description = "Mostra os segundos no canto da barra. Gasta um pouco mais de bateria.",
                Values = { ValueSpec.User(Adv, "ShowSecondsInSystemClock", 1, 0, false) },
                After = Tray
            });

            // ==================== Explorador ====================
            Add(new ToggleTweak
            {
                Id = "extensoes", Advice = "mostrar as extensões dos arquivos", Group = Explorer, Title = "Mostrar extensões dos arquivos", Recommended = true,
                Description = "Mostra \"foto.jpg\" em vez de \"foto\". Ajuda a perceber um vírus disfarçado de documento.",
                Values = { new ValueSpec(Hive.CurrentUser, Adv, "HideFileExt", RegValue.D(0), RegValue.D(1), false) },
                After = RefreshExplorer
            });
            Add(new ToggleTweak
            {
                Id = "ocultos", Group = Explorer, Title = "Mostrar arquivos ocultos", Recommended = null,
                Description = "Pastas como AppData e ProgramData aparecem, um pouco apagadas.",
                Values = { new ValueSpec(Hive.CurrentUser, Adv, "Hidden", RegValue.D(1), RegValue.D(2), false) },
                After = RefreshExplorer
            });
            if (win.Is11)
                Add(new ToggleTweak
                {
                    Id = "menu-classico", Group = Explorer, Title = "Menu clássico do botão direito", Recommended = null, When = ApplyWhen.Explorer,
                    Description = "Abre direto o menu completo, sem passar por \"Mostrar mais opções\".",
                    CustomRead = r => r.KeyExists(Hive.CurrentUser, ClassicMenu + @"\InprocServer32"),
                    CustomWrite = (tx, on) =>
                    {
                        if (on) tx.Set(Hive.CurrentUser, ClassicMenu + @"\InprocServer32", "", RegValue.S(""));
                        else tx.DeleteKey(Hive.CurrentUser, ClassicMenu);
                    }
                });
            Add(Choice("abrir-em", Explorer, "O Explorador abre em", "A primeira pasta ao apertar Win + E.", null, Adv, "LaunchTo", 2,
                win.Is11 ? new[] { ("Início", 2), ("Este Computador", 1), ("Downloads", 3) } : new[] { ("Acesso rápido", 2), ("Este Computador", 1), ("Downloads", 3) }));

            // O resto só existe do Windows 10 em diante.
            if (!win.Is10) list.RemoveAll(t => !(OnWindows7.Contains(t.Id) || (win.Is8 && OnWindows8.Contains(t.Id))));
            return list;
        }

        private static readonly HashSet<string> OnWindows7 = new() { "precisao-ponteiro", "teclas-aderencia", "plano-energia", "animacoes", "hibernacao", "agrupar", "extensoes", "ocultos", "primeiro-plano", "suspensao-usb", "reserva-multimidia", "trim", "limite-multimidia", "energia-rede", "ethernet-verde", "agrupar-pacotes", "confirmar-pacotes" };
        private static readonly HashSet<string> OnWindows8 = new() { "inicializacao-rapida", "atraso-inicializacao" };

        private const string ClassicMenu = @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}";

        // ---------- peças ----------

        private static ChoiceTweak Choice(string id, string group, string title, string description, string? uri, string path, string name, int missing, (string Label, int Value)[] options) => new()
        {
            Id = id, Group = group, Title = title, Description = description, SettingsUri = uri,
            Options = () => options.Select(o => o.Label).ToList(),
            Read = r => Array.FindIndex(options, o => o.Value == (r.GetInt(Hive.CurrentUser, path, name) ?? missing)),
            Write = (tx, i) => tx.Set(Hive.CurrentUser, path, name, RegValue.D(options[i].Value)),
            After = Tray
        };

        /// <summary>As opções globais do DirectX moram num texto só: "SwapEffectUpgradeEnable=1;VRROptimizeEnable=0;".</summary>
        private static ToggleTweak DirectX(string id, string title, string flag, bool recommended, string description) => new()
        {
            Id = id, Group = Games, Title = title, Description = description, Recommended = recommended, When = ApplyWhen.NextOpen,
            SettingsUri = "ms-settings:display-advancedgraphics", Supported = v => v.Is11,
            CustomRead = r => ReadFlag(r.GetText(Hive.CurrentUser, GpuPrefs, "DirectXUserGlobalSettings"), flag) == "1",
            CustomWrite = (tx, on) => tx.Set(Hive.CurrentUser, GpuPrefs, "DirectXUserGlobalSettings",
                RegValue.S(WriteFlag(tx.Registry.GetText(Hive.CurrentUser, GpuPrefs, "DirectXUserGlobalSettings"), flag, on ? "1" : "0")))
        };

        internal static string? ReadFlag(string? text, string flag) =>
            (text ?? "").Split(';').Select(p => p.Split(new[] { '=' }, 2)).Where(p => p.Length == 2 && p[0].Trim().Same(flag)).Select(p => p[1].Trim()).FirstOrDefault();

        internal static string WriteFlag(string? text, string flag, string value)
        {
            var parts = (text ?? "").Split(';').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
            int at = parts.FindIndex(p => p.Split('=')[0].Trim().Same(flag));
            if (at >= 0) parts[at] = flag + "=" + value; else parts.Add(flag + "=" + value);
            return string.Join(";", parts) + ";";
        }

        // ---------- aplicar na hora ----------

        private static void Tray(IRegistryStore _) => Native.BroadcastSetting("TraySettings");

        private static void RefreshExplorer(IRegistryStore _)
        {
            Native.SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); // atualiza as janelas abertas
            Native.BroadcastSetting("ShellState");
        }

        /// <summary>A pesquisa lê as opções ao abrir; o Windows a reabre sozinho no próximo uso.</summary>
        private static void RestartSearch(IRegistryStore _)
        {
            foreach (var name in new[] { "SearchHost", "SearchApp" })
                foreach (var p in System.Diagnostics.Process.GetProcessesByName(name))
                    using (p)
                        try { p.Kill(); } catch (Exception ex) { Log.Warn(name + ": " + ex.Message); }
        }

        private static void ApplyMouse(IRegistryStore reg)
        {
            int V(string n) => int.TryParse(reg.GetText(Hive.CurrentUser, @"Control Panel\Mouse", n), out var v) ? v : 0;
            Native.SystemParametersInfo(Native.SPI_SETMOUSE, 0, new[] { V("MouseThreshold1"), V("MouseThreshold2"), V("MouseSpeed") }, Native.SPIF_SENDCHANGE);
        }

        private static void ApplyStickyKeys(IRegistryStore reg)
        {
            var sk = new Native.STICKYKEYS { cbSize = 8 };
            if (!uint.TryParse(reg.GetText(Hive.CurrentUser, @"Control Panel\Accessibility\StickyKeys", "Flags"), out sk.dwFlags)) sk.dwFlags = 510;
            Native.SystemParametersInfo(Native.SPI_SETSTICKYKEYS, sk.cbSize, ref sk, Native.SPIF_SENDCHANGE);
        }

        private static bool ReadAnimations()
        {
            int on = 1;
            Native.SystemParametersInfo(Native.SPI_GETCLIENTAREAANIMATION, 0, ref on, 0);
            return on != 0;
        }

        private static void SetAnimations(bool on)
        {
            const uint save = Native.SPIF_UPDATEINIFILE | Native.SPIF_SENDCHANGE;
            Native.SystemParametersInfo(Native.SPI_SETCLIENTAREAANIMATION, 0, on ? new IntPtr(1) : IntPtr.Zero, save);
            var a = new Native.ANIMATIONINFO { cbSize = 8, iMinAnimate = on ? 1 : 0 };
            Native.SystemParametersInfo(Native.SPI_SETANIMATION, a.cbSize, ref a, save);
        }

        private static void SetHibernation(string mode)
        {
            var r = Runner.Run(Path.Combine(Runner.System32, "powercfg.exe"), "/hibernate " + mode, timeoutMs: 30000).GetAwaiter().GetResult();
            if (!r.Ok) throw new InvalidOperationException("O Windows recusou: " + (r.Output + r.Error).Trim());
        }

        // ---------- valores do plano de energia ----------

        private static readonly Guid UsbGroup = new("2a737441-1930-4402-8d77-b2bebba308a3"), UsbSuspend = new("48e6b7a6-50f5-4782-a5d4-53bb8f07e226");

        /// <summary>O valor que vale na tomada, no plano em uso.</summary>
        internal static uint? PowerValue(Guid group, Guid setting)
        {
            var plan = ActivePlan();
            try { return plan != Guid.Empty && Native.PowerReadACValueIndex(IntPtr.Zero, ref plan, ref group, ref setting, out var v) == 0 ? v : null; }
            catch (EntryPointNotFoundException) { return null; }
        }

        private static void PowerChange(ChangeTransaction tx, Guid group, Guid setting, uint value)
        {
            var plan = ActivePlan();
            var old = PowerValue(group, setting) ?? throw new InvalidOperationException("Este plano de energia não tem essa opção.");
            var target = plan + "|" + group + "|" + setting;
            tx.Custom("valor-energia", target, old.ToString(), value.ToString(), () => WritePower(target, value.ToString()));
        }

        private static void WritePower(string target, string value)
        {
            var p = target.Split('|').Select(Guid.Parse).ToArray();
            var code = Native.PowerWriteACValueIndex(IntPtr.Zero, ref p[0], ref p[1], ref p[2], uint.Parse(value));
            if (code != 0) throw new System.ComponentModel.Win32Exception((int)code);
            if (ActivePlan() == p[0]) SetPlan(p[0]); // só vale depois de escolher o plano de novo
        }

        // ---------- compactação da memória ----------

        /// <summary>O Windows mostra um processo próprio enquanto ela está ligada; depois de mudar, ele só some ao reiniciar.</summary>
        private static bool ReadCompression(IRegistryStore reg)
        {
            var record = AppServices.HasCurrent && ReferenceEquals(AppServices.Current.Registry, reg) ? AppServices.Current.History.ForSource("ajuste:compressao-memoria") : null;
            if (record != null) return record.CustomNew == "1";
            try { return ProcessService.Raw(false).Any(p => p.Name.Same("Memory Compression")); } catch (Exception ex) { Log.Warn("Compactação: " + ex.Message); return true; }
        }

        private static void SetCompression(bool on)
        {
            var r = Runner.PowerShell((on ? "Enable" : "Disable") + "-MMAgent -MemoryCompression -ErrorAction Stop", default, 60_000).GetAwaiter().GetResult();
            if (!r.Ok) throw new InvalidOperationException("O Windows recusou: " + r.Error.Trim());
        }

        // ---------- placa de rede em uso ----------

        private const string NicTcp = Services + @"Tcpip\Parameters\Interfaces\", NicClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";
        private static (DateTime At, string? Id) _nic;
        /// <summary>Os testes escolhem a placa.</summary>
        internal static Func<string?>? NicForTests;

        private static string? Nic()
        {
            if (NicForTests != null) return NicForTests();
            if (DateTime.UtcNow - _nic.At > TimeSpan.FromSeconds(20)) _nic = (DateTime.UtcNow, NetworkService.Primary(WindowsRegistry.Instance)?.Id);
            return _nic.Id;
        }

        /// <summary>Chave do driver da placa, onde ficam as opções da aba Avançado do Gerenciador de Dispositivos.</summary>
        private static string? NicKey(IRegistryStore reg) =>
            Nic() is not { } id ? null : reg.SubKeys(Hive.LocalMachine, NicClass).Where(s => s.Length == 4).Select(s => NicClass + "\\" + s)
                .FirstOrDefault(k => string.Equals(reg.GetText(Hive.LocalMachine, k, "NetCfgInstanceId"), id, StringComparison.OrdinalIgnoreCase));

        private static Exception NoNic() => new InvalidOperationException("Nenhuma rede conectada agora. Conecte e tente de novo.");
        private static string NeedNic(IRegistryStore reg) => NicKey(reg) ?? throw NoNic();

        /// <summary>Opção padronizada do driver da placa: texto "1" ligada e "0" desligada. Só aparece se a placa tiver.</summary>
        private static ToggleTweak Nic(string id, string title, string keyword, bool extra, string description) => new()
        {
            Id = id, Group = Network, Title = title, Description = description, Extra = extra, When = ApplyWhen.Restart, NeedsAdmin = true,
            Present = r => NicKey(r) is { } k && r.Get(Hive.LocalMachine, k, keyword) != null,
            CustomRead = r => NicKey(r) is { } k && r.GetText(Hive.LocalMachine, k, keyword) is not (null or "0"),
            CustomWrite = (tx, on) => tx.Set(Hive.LocalMachine, NeedNic(tx.Registry), keyword, RegValue.S(on ? "1" : "0"))
        };

        // ---------- plano de energia ----------

        private static readonly Guid Ultimate = new("e9a42b02-d5df-448d-aa00-03f14749eb61");

        private static ChoiceTweak PowerPlan()
        {
            List<(Guid Id, string Name)> plans = new();
            return new ChoiceTweak
            {
                Id = "plano-energia", Group = Performance, Title = "Plano de energia", SettingsUri = "ms-settings:powersleep",
                Description = "Alto desempenho mantém o processador sempre rápido e gasta mais energia. Em notebook na bateria, prefira Equilibrado.",
                Options = () => { plans = PowerPlans(); return plans.Select(p => p.Name).ToList(); },
                Read = _ => { if (plans.Count == 0) plans = PowerPlans(); var a = ActivePlan(); return plans.FindIndex(p => p.Id == a); },
                Write = (tx, i) =>
                {
                    var id = plans[i].Id;
                    tx.Custom("plano-energia", "", ActivePlan().ToString(), id.ToString(), () => SetPlan(id));
                }
            };
        }

        internal static Guid ActivePlan()
        {
            try
            {
                if (Native.PowerGetActiveScheme(IntPtr.Zero, out var p) != 0 || p == IntPtr.Zero) return Guid.Empty;
                try { return (Guid)Marshal.PtrToStructure(p, typeof(Guid)); } finally { Native.LocalFree(p); }
            }
            catch (Exception ex) { Log.Warn("Plano de energia: " + ex.Message); return Guid.Empty; }
        }

        internal static List<(Guid, string)> PowerPlans()
        {
            var list = new List<(Guid, string)>();
            try
            {
                for (uint i = 0; i < 32; i++)
                {
                    var id = Guid.Empty;
                    uint size = 16;
                    if (Native.PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 16, i, ref id, ref size) != 0) break;
                    uint n = 0;
                    Native.PowerReadFriendlyName(IntPtr.Zero, ref id, IntPtr.Zero, IntPtr.Zero, null, ref n);
                    var sb = new StringBuilder((int)n / 2 + 1);
                    n = (uint)sb.Capacity * 2;
                    var name = Native.PowerReadFriendlyName(IntPtr.Zero, ref id, IntPtr.Zero, IntPtr.Zero, sb, ref n) == 0 ? sb.ToString() : id.ToString();
                    list.Add((id, name));
                }
            }
            catch (Exception ex) { Log.Warn("Planos de energia: " + ex.Message); }
            return list;
        }

        private static void SetPlan(Guid id)
        {
            var code = Native.PowerSetActiveScheme(IntPtr.Zero, ref id);
            if (code != 0) throw new System.ComponentModel.Win32Exception((int)code);
        }

        /// <summary>Cria o plano "Desempenho máximo", que vem escondido na maioria dos PCs.</summary>
        public static async System.Threading.Tasks.Task<bool> AddUltimatePlan()
        {
            var r = await Runner.Run(Path.Combine(Runner.System32, "powercfg.exe"), "-duplicatescheme " + Ultimate, timeoutMs: 20000);
            return r.Ok;
        }

        // ---------- desfazer o que não é do Registro ----------

        public static void RegisterUndo(ChangeHistory h)
        {
            h.CustomUndo["plano-energia"] = (_, old) => { if (Guid.TryParse(old, out var g) && g != Guid.Empty) SetPlan(g); };
            h.CustomUndo["animacoes"] = (_, old) => SetAnimations(old == "1");
            h.CustomUndo["hibernacao"] = (_, old) => SetHibernation(old);
            h.CustomUndo["dns"] = NetworkService.SetDns;
            h.CustomUndo["valor-energia"] = WritePower;
            h.CustomUndo["compressao-memoria"] = (_, old) => SetCompression(old == "1");
        }
    }
}
