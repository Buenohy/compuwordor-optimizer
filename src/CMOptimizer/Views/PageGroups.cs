using System.Collections.Generic;
using System.Linq;
using CMOptimizer.Services;

namespace CMOptimizer.Views
{
    /// <summary>Uma linha dentro de um grupo do menu compacto.</summary>
    public sealed class PageEntry
    {
        public string Address { get; }
        public string Icon { get; }
        public string Title { get; }
        public string Text { get; }
        public PageEntry(string address, string icon, string title, string text) { Address = address; Icon = icon; Title = title; Text = text; }
    }

    public sealed class PageGroup
    {
        public string Id { get; }
        public string Title { get; }
        public string Text { get; }
        public PageEntry[] Entries { get; }
        public PageGroup(string id, string title, string text, params PageEntry[] entries) { Id = id; Title = title; Text = text; Entries = entries; }
    }

    /// <summary>
    /// O menu compacto tem poucos ícones: cada um abre uma página ou um grupo com a lista de páginas.
    /// Os endereços são os mesmos da janela completa, como "armazenamento/duplicados".
    /// </summary>
    internal static class PageGroups
    {
        public const string Prefix = "grupo/";

        private static readonly PageGroup[] Fixed =
        {
            new("desempenho", "Desempenho", "Deixar o PC mais rápido, para jogar ou para trabalhar.",
                new("turbo", "engine", "Turbo", "Os ajustes que fazem diferença neste PC"),
                new("jogo/jogos", "game-controller", "Modo Jogo", "Prepara o PC quando um jogo abre"),
                new("apps", "faders", "Ajustes por app", "Cache e opções de cada programa"),
                new("memoria", "memory", "Memória", "Quem usa mais e o botão de reduzir"),
                new("automatico", "gauge", "Automático", "O que ele faz sozinho, com a janela fechada"),
                new("jogo/relogio", "timer", "Relógio do Windows", "A precisão do tempo nos jogos"),
                new("pc", "desktop-tower", "Este PC", "Peças, BIOS e o que dá para melhorar")),
            new("protecao", "Proteção", "Defesas do Windows e atualizações.",
                new("seguranca", "shield-check", "Segurança", "Antivírus, firewall e as outras proteções"),
                new("atualizacoes", "arrows-clockwise", "Windows Update", "Procurar e instalar atualizações"),
                new("drivers", "plug", "Drivers", "Comparar com a internet e atualizar cada um"),
                new("virustotal", "scan", "VirusTotal", "Achar processos estranhos em execução")),
            new("disco", "Disco", "O que ocupa espaço e o que dá para apagar.",
                new("limpeza", "broom", "Limpeza", "Temporários e caches que o Windows recria"),
                new("armazenamento/geral", "chart-bar", "Visão geral", "Quanto cada pasta ocupa e a saúde dos discos"),
                new("armazenamento/grandes", "file", "Arquivos grandes", "Os maiores arquivos do disco"),
                new("armazenamento/duplicados", "copy", "Duplicados", "Arquivos iguais em mais de um lugar"),
                new("armazenamento/downloads", "download-simple", "Downloads", "O que ficou na pasta Downloads")),
            new("programas", "Aplicativos", "O que está aberto, instalado e abre sozinho.",
                new("processos", "cpu", "Processos", "O que está rodando agora"),
                new("inicializacao", "rocket-launch", "Inicialização", "O que abre junto com o Windows"),
                new("aplicativos/desinstalar", "trash", "Desinstalar", "Remover programas e apps da Store"),
                new("aplicativos/windows", "package", "Vieram com o Windows", "Tirar os apps que você não pediu"),
                new("aplicativos/padrao", "app-window", "Aplicativos padrão", "Quem abre cada tipo de arquivo")),
            new("consertos", "Reparo", "Para quando algo no Windows não funciona direito.",
                new("reparo/barra", "layout", "Barra de tarefas", "Barra travada, ícones sumidos ou fora do padrão"),
                new("reparo/sistema", "first-aid-kit", "Consertar o Windows", "SFC, DISM, Windows Update e pontos de restauração"),
                new("rede", "wifi-high", "Rede", "Testar a conexão, a velocidade e o DNS"),
                new("backups", "floppy-disk", "Backups", "Pontos de restauração e o registro do que mudou"),
                new("reparo/mudancas", "clock-counter-clockwise", "Mudanças feitas", "Desfazer o que o Compuword Optimizer mudou"))
        };

        // Página que pertence a cada ícone do menu, quando ela não está sozinha nele.
        private static readonly Dictionary<string, string> Owner = new()
        {
            ["inicio"] = "inicio", ["saude"] = "inicio", ["temperatura"] = "inicio",
            ["turbo"] = "desempenho", ["jogo"] = "desempenho", ["apps"] = "desempenho", ["memoria"] = "desempenho", ["automatico"] = "desempenho", ["pc"] = "desempenho",
            ["seguranca"] = "protecao", ["atualizacoes"] = "protecao", ["drivers"] = "protecao", ["virustotal"] = "protecao",
            ["limpeza"] = "disco", ["armazenamento"] = "disco",
            ["processos"] = "programas", ["inicializacao"] = "programas", ["aplicativos"] = "programas",
            ["ajustes"] = "windows", ["reparo"] = "consertos", ["rede"] = "consertos", ["backups"] = "consertos"
        };

        public static PageGroup? Find(string id) => id == "windows" ? Tweaks() : Fixed.FirstOrDefault(g => g.Id == id) is { } g ? ForThisWindows(g) : null;

        /// <summary>Os grupos fixos, já sem o que este Windows não tem: a pesquisa indexa por aqui.</summary>
        public static IEnumerable<PageGroup> All() => Fixed.Select(ForThisWindows);

        /// <summary>Os apps que vêm com o Windows começaram no 10: antes dele, essa linha não aparece.</summary>
        private static PageGroup ForThisWindows(PageGroup g) =>
            AppServices.Current.Windows.Is10 || g.Entries.All(e => e.Address != "aplicativos/windows") ? g : new PageGroup(g.Id, g.Title, g.Text, g.Entries.Where(e => e.Address != "aplicativos/windows").ToArray());

        private static PageGroup Tweaks()
        {
            var tweaks = AppServices.Current.Tweaks;
            return new PageGroup("windows", "Ajustes do Windows", "Cada chave mostra o estado real e dá para desfazer.", tweaks.Groups.Select(g =>
            {
                int n = tweaks.Suggestions(g.Id).Count;
                return new PageEntry("ajustes/" + g.Id, g.Icon, g.Title, n == 0 ? "Como sugerido" : n == 1 ? "1 sugestão" : n + " sugestões");
            }).ToArray());
        }

        /// <summary>Ícone do menu compacto em que um endereço fica.</summary>
        public static string RailOf(string address)
        {
            if (address.StartsWith(Prefix)) return address.Substring(Prefix.Length);
            var page = address.Split('/')[0];
            return Owner.TryGetValue(page, out var o) ? o : page;
        }

        /// <summary>O que abre ao clicar num ícone do menu compacto: a lista do grupo ou a própria página.</summary>
        public static string HomeOf(string rail) => Find(rail) != null ? Prefix + rail : rail;

        /// <summary>Um grupo só existe na janela compacta; na completa, vale a primeira página dele.</summary>
        public static string ForFull(string address) => address.StartsWith(Prefix) && Find(address.Substring(Prefix.Length)) is { } g ? g.Entries[0].Address : address;
    }
}
