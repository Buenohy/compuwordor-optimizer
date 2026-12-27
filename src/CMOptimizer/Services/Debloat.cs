using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>Um app que veio com o Windows ou com o PC, com o que ele faz e se costuma fazer falta.</summary>
    public sealed class BundledApp
    {
        public string Title { get; internal set; } = "";
        public string Text { get; internal set; } = "";
        /// <summary>Quase ninguém sente falta: já vem marcado.</summary>
        public bool Suggested { get; internal set; }
        public InstalledApp App { get; internal set; } = null!;
    }

    /// <summary>
    /// Os apps que o Windows e os fabricantes instalam sozinhos. Só entram os que saem sem quebrar nada; a Loja, Fotos,
    /// a segurança e o que outros apps usam por baixo nunca aparecem aqui. Todos voltam pela Microsoft Store.
    /// </summary>
    public static class Debloat
    {
        private sealed class Known
        {
            public string Match = "", Title = "", Text = "";
            public bool Suggested;
        }

        private static Known K(string match, string title, string text, bool suggested) => new() { Match = match, Title = title, Text = text, Suggested = suggested };

        private static readonly Known[] List =
        {
            K("Microsoft.MicrosoftSolitaireCollection", "Solitaire Collection", "Jogos de cartas com anúncios.", true),
            K("Clipchamp.Clipchamp", "Clipchamp", "Editor de vídeo on-line da Microsoft.", true),
            K("Microsoft.BingNews", "Notícias", "Notícias do MSN.", true),
            K("Microsoft.Getstarted", "Dicas", "Apresenta novidades do Windows.", true),
            K("Microsoft.WindowsFeedbackHub", "Hub de Comentários", "Envia sugestões e problemas à Microsoft.", true),
            K("Microsoft.WindowsMaps", "Mapas", "A Microsoft tirou este app da Loja em 2025.", true),
            K("Microsoft.ZuneVideo", "Filmes e TV", "A venda de filmes acabou em 2025. O Reprodutor Multimídia abre os vídeos do PC.", true),
            K("Microsoft.SkypeApp", "Skype", "O serviço foi encerrado em maio de 2025.", true),
            K("Microsoft.549981C3F5F10", "Cortana", "A assistente que a Microsoft aposentou.", true),
            K("Microsoft.People", "Pessoas", "Lista de contatos usada pelo app Email antigo.", true),
            K("Microsoft.MixedReality.Portal", "Portal de Realidade Misturada", "Para óculos de realidade virtual do Windows, que saíram de linha.", true),
            K("Microsoft.Windows.DevHome", "Dev Home", "Painel para programadores, encerrado em 2025.", true),
            K("Microsoft.PowerAutomateDesktop", "Power Automate", "Grava e repete tarefas na tela.", true),
            K("Microsoft.Microsoft3DViewer", "Visualizador 3D", "Abre modelos 3D.", true),
            K("Microsoft.3DBuilder", "3D Builder", "Edita modelos para impressora 3D.", true),
            K("Microsoft.MSPaint", "Paint 3D", "Não é o Paint comum, que continua.", true),
            K("Microsoft.Print3D", "Print 3D", "Imprime em impressora 3D.", true),
            K("Microsoft.OneConnect", "Planos Móveis", "Contrata internet de operadora para tablets com chip.", true),
            K("Microsoft.Messaging", "Mensagens", "SMS para PC com chip.", true),
            K("Microsoft.Wallet", "Carteira", "Sem uso no Brasil.", true),
            K("Microsoft.XboxApp", "Complemento do Console Xbox", "O app Xbox antigo, trocado por um novo.", true),
            K("MicrosoftTeams", "Teams pessoal (antigo)", "A versão velha do Teams para contas pessoais.", true),
            K("king.com", "Jogos da King", "Candy Crush e outros.", true),
            K("BytedancePte", "TikTok", "Atalho para o site instalado pelo Windows.", true),
            K("Facebook.Facebook", "Facebook", "App da rede social.", true),
            K("Facebook.Instagram", "Instagram", "App da rede social.", true),
            K("7EE7776C.LinkedIn", "LinkedIn", "App da rede social.", true),
            K("Disney.", "Disney+", "App do serviço de vídeo.", true),
            K("AmazonVideo.PrimeVideo", "Prime Video", "App do serviço de vídeo.", true),
            K("4DF9E0F8.Netflix", "Netflix", "App do serviço de vídeo. Aqui dá para baixar episódios, o que o site não faz.", false),
            K("5A894077.McAfee", "McAfee", "Propaganda do antivírus que vem em alguns PCs.", true),
            K("AdobeSystemsIncorporated.AdobePhotoshopExpress", "Photoshop Express", "Editor de fotos simples.", true),
            K("Microsoft.BingWeather", "Clima", "Previsão do tempo.", false),
            K("Microsoft.MicrosoftOfficeHub", "Microsoft 365", "Atalho para o Office on-line e o Copilot. O Word e o Excel instalados continuam.", false),
            K("Microsoft.Copilot", "Copilot", "O assistente da Microsoft.", false),
            K("Microsoft.OutlookForWindows", "Outlook (novo)", "Confira antes se você não lê e-mail por ele.", false),
            K("microsoft.windowscommunicationsapps", "Email e Calendário", "O app antigo de e-mail do Windows.", false),
            K("Microsoft.Todos", "Microsoft To Do", "Listas de tarefas.", false),
            K("Microsoft.MicrosoftStickyNotes", "Notas Autoadesivas", "As notas somem deste PC. Só voltam se estiverem na sua conta Microsoft.", false),
            K("Microsoft.Office.OneNote", "OneNote para Windows 10", "O OneNote do Office continua.", false),
            K("Microsoft.WindowsAlarms", "Relógio", "Alarmes, temporizador e sessões de foco.", false),
            K("Microsoft.WindowsSoundRecorder", "Gravador de Som", "Grava pelo microfone. As gravações ficam em Documentos.", false),
            K("Microsoft.YourPhone", "Vincular ao Celular", "Mostra mensagens e fotos do celular no PC.", false),
            K("Microsoft.GamingApp", "Xbox", "Necessário para instalar jogos do Game Pass.", false),
            K("MSTeams", "Microsoft Teams", "Reuniões e chat. Confira antes se o trabalho ou a escola usa.", false),
            K("MicrosoftCorporationII.MicrosoftFamily", "Family Safety", "Controle de tempo de tela das crianças.", false),
            K("MicrosoftCorporationII.QuickAssist", "Assistência Rápida", "Deixa outra pessoa ver e controlar seu PC a distância.", false),
            K("Microsoft.GetHelp", "Obter Ajuda", "No Windows 11, é ele que abre as soluções de problemas.", false),
            K("SpotifyAB.SpotifyMusic", "Spotify", "App de música.", false)
        };

        /// <summary>Quantos apps este arquivo conhece; serve aos testes.</summary>
        internal static int Count => List.Length;

        /// <summary>Junta a lista conhecida com os apps que estão neste PC, os sugeridos primeiro.</summary>
        public static List<BundledApp> Find(IEnumerable<InstalledApp> store)
        {
            var found = new List<BundledApp>();
            foreach (var a in store.Where(a => a.IsStore))
            {
                var k = List.FirstOrDefault(x => Fits(a.PackageFullName, x.Match));
                if (k == null) continue;
                // Os jogos da King têm um pacote por jogo: cada um aparece com o nome dele.
                found.Add(new BundledApp { App = a, Title = k.Match == "king.com" && a.Name.Length > 0 ? a.Name : k.Title, Text = k.Text, Suggested = k.Suggested });
            }
            return found.OrderByDescending(x => x.Suggested).ThenBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>"Microsoft.People_10.2_x64__8we" é Microsoft.People; "Microsoft.PeopleExtra_1.0" não é.</summary>
        internal static bool Fits(string package, string match)
        {
            if (!package.StartsWith(match, StringComparison.OrdinalIgnoreCase)) return false;
            // Nome completo termina no sublinhado da versão; prefixo de fabricante ("king.com", "Disney.") vale para todos os apps dele.
            return package.Length == match.Length || package[match.Length] == '_' || match is "king.com" or "BytedancePte" or "Disney." or "5A894077.McAfee" or "7EE7776C.LinkedIn" or "Facebook.Facebook" or "Facebook.Instagram";
        }

        /// <summary>"Microsoft.Todos_2.1_x64__8wekyb3d8bbwe" vira "Microsoft.Todos_8wekyb3d8bbwe", o nome que a Loja entende.</summary>
        internal static string Family(string package)
        {
            var p = package.Split('_');
            return p.Length >= 2 ? p[0] + "_" + p[p.Length - 1] : package;
        }

        /// <summary>Remove do usuário atual. Devolve os que não saíram, com o motivo.</summary>
        public static async Task<List<(BundledApp App, string Error)>> Remove(InstalledAppsService apps, AppSettings s, IReadOnlyList<BundledApp> list, Action<int>? each, CancellationToken ct)
        {
            var failed = new List<(BundledApp, string)>();
            for (int i = 0; i < list.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                each?.Invoke(i);
                try
                {
                    await apps.Remove(list[i].App, ct);
                    var family = Family(list[i].App.PackageFullName);
                    s.RemovedApps.RemoveAll(x => x.Target == family);
                    s.RemovedApps.Add(new QuickLink { Name = list[i].Title, Target = family });
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { Log.Error("Remover " + list[i].Title, ex); failed.Add((list[i], ex.GetBaseException().Message)); }
            }
            s.Save();
            return failed;
        }

        /// <summary>Página do app na Microsoft Store, para instalar de novo.</summary>
        public static bool OpenStore(string family) => Runner.TryOpen("ms-windows-store://pdp/?PFN=" + Uri.EscapeDataString(family));
    }
}
