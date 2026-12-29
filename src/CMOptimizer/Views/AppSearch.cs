using System;
using System.Collections.Generic;
using System.Linq;
using CMOptimizer.Services;

namespace CMOptimizer.Views
{
    /// <summary>Um resultado da pesquisa do app: para onde ir e como se apresentar na lista.</summary>
    internal sealed class SearchHit
    {
        public string Address { get; }
        public string Title { get; }
        /// <summary>O mesmo ícone do item no menu lateral (nome do Phosphor).</summary>
        public string Icon { get; }
        /// <summary>A segunda linha da lista: a trilha e a descrição, sem repetir o que o título já diz.</summary>
        public string Detail { get; }
        /// <summary>Título normalizado, para o ranque.</summary>
        internal string Plain { get; }
        /// <summary>Tudo em que a busca procura, já minúsculo e sem acento.</summary>
        internal string Haystack { get; }

        public SearchHit(string address, string title, string where, string text, string keywords = "", string? icon = null)
        {
            Address = address;
            Title = title;
            Icon = icon ?? AppSearch.IconOf(address);
            Detail = where.Length > 0 ? where + " — " + text : text;
            Plain = BenchNaming.PlainLower(title);
            Haystack = Plain + " " + BenchNaming.PlainLower(where + " " + text + " " + keywords);
        }
    }

    /// <summary>
    /// A pesquisa global: um índice com tudo o que o app tem (páginas, abas, cada ajuste do Windows e,
    /// no modo bancada, as etapas) e a busca que filtra a cada tecla. Tudo puro, para os testes.
    /// </summary>
    internal static class AppSearch
    {
        /// <summary>
        /// O índice completo desta janela. Nada aqui muda com o app aberto; <paramref name="settled"/>
        /// avisa quando ele ainda não pode ser guardado (modo bancada com as peças ainda sendo lidas —
        /// bloquear a tecla esperando o WMI congelaria a janela).
        /// </summary>
        public static List<SearchHit> Index(out bool settled)
        {
            var s = AppServices.Current;
            var pc = PcInfo.Known; // nunca bloqueia; nulo = a leitura das peças ainda não terminou
            settled = !BenchPage.Enabled || pc != null;
            var hits = Fixed();
            foreach (var g in PageGroups.All())
                foreach (var e in g.Entries)
                    hits.Add(new SearchHit(e.Address, e.Title, g.Title, e.Text, KeysOf(e.Address)));
            foreach (var g in s.Tweaks.Groups)
            {
                hits.Add(new SearchHit("ajustes/" + g.Id, g.Title, "Ajustes do Windows", g.Summary, icon: g.Icon));
                // O mesmo recorte da página de destino: ajuste que este PC não tem não entra na oferta.
                foreach (var t in s.Tweaks.All.Where(t => t.Group == g.Id && s.Tweaks.Here(t)))
                    hits.Add(new SearchHit("ajustes/" + g.Id, t.Title, "Ajustes do Windows — " + g.Title, t.Description, icon: g.Icon));
            }
            if (BenchPage.Enabled) hits.AddRange(Bench(pc?.IsLaptop == true));
            return hits;
        }

        /// <summary>As páginas que não estão nos grupos do menu compacto.</summary>
        internal static List<SearchHit> Fixed() => new List<SearchHit>
        {
            new("inicio", "Início", "", "O resumo do PC e as ações do dia", "home principal comeco"),
            new("saude", "Exame de saúde", "", "Confere o PC de ponta a ponta e dá o veredito", "diagnostico check"),
            new("temperatura", "Temperatura", "", "Processador, memória, placa de vídeo e discos", "calor quente esquentando sensores cpu gpu ventoinha"),
            new("ferramentas", "Ferramentas", "", "Captura de tela, ler texto da tela e os seus links", "print screenshot ocr atalho"),
            new("configuracoes", "Configurações", "", "Tema, bandeja, abrir com o Windows e os avisos", "opcoes preferencias escuro claro"),
            new("suporte", "Suporte", "", "Pedir ajuda à equipe da Compuword", "contato duvida")
        };

        /// <summary>As etapas da bancada, na ordem e com a regra (Notebook só em notebook) do próprio quadro.</summary>
        internal static List<SearchHit> Bench(bool laptop)
        {
            var hits = new List<SearchHit>
            {
                new("bancada", "Bancada", "", "Os testes técnicos do atendimento, na ordem", "tecnico atendimento os cliente")
            };
            foreach (var step in new BenchFlow(null, laptop).Steps)
                hits.Add(new SearchHit("bancada/" + step.Id, step.Title, "Bancada", BenchText(step.Id), BenchKeys(step.Id)));
            return hits;
        }

        /// <summary>O que cada etapa faz, na frase curta da lista (o id vem de BenchFlow).</summary>
        private static string BenchText(string id) => id switch
        {
            BenchFlow.Winget => "Os programas base do atendimento",
            BenchFlow.Agent => "Inventário com a TAG do cliente e registro",
            BenchFlow.Server => "A conexão com o servidor de arquivos da bancada",
            BenchFlow.Spec => "O hardware no modelo da OS, com SMART e saúde dos discos",
            BenchFlow.BitLocker => "Se o disco tem criptografia e se está ativa",
            BenchFlow.Backup => "A imagem VHDX do disco no servidor",
            BenchFlow.Ports => "USB, áudio, saídas de vídeo e o cabo de rede",
            BenchFlow.Notebook => "Câmera, tela, Wi-Fi, teclado, touchpad e o checklist físico",
            BenchFlow.Run => "O estresse de CPU, vídeo e discos com o veredito",
            BenchFlow.Report => "Conferir e enviar o atendimento ao GLPI",
            BenchFlow.Logs => "Os eventos do Windows que importam na bancada",
            _ => ""
        };

        private static string BenchKeys(string id) => id switch
        {
            BenchFlow.Winget => "instalar programas base",
            BenchFlow.Agent => "inventario tag registrar computador glpi",
            BenchFlow.Server => "fs compartilhamento pasta rede",
            BenchFlow.Spec => "conta azul smart hd ssd fonte bateria ram marca disco",
            BenchFlow.BitLocker => "chave recuperacao",
            BenchFlow.Backup => "disk2vhd vhdx imagem copia",
            BenchFlow.Ports => "usb jack p2 hdmi displayport vga rj45",
            BenchFlow.Notebook => "camera tela wifi bluetooth teclado touchpad checklist bateria",
            BenchFlow.Run => "estresse stress teste benchmark temperatura",
            BenchFlow.Report => "enviar glpi anexo html chamado",
            BenchFlow.Logs => "eventos erros whea kernel",
            _ => ""
        };

        /// <summary>O ícone da página no menu lateral, pela primeira parte do endereço (aba herda o da página).</summary>
        internal static string IconOf(string address)
        {
            var slash = address.IndexOf('/');
            return (slash < 0 ? address : address.Substring(0, slash)) switch
            {
                "inicio" => "house",
                "pc" => "desktop-tower",
                "saude" => "heartbeat",
                "temperatura" => "thermometer",
                "turbo" => "engine",
                "jogo" => "game-controller",
                "apps" => "faders",
                "memoria" => "memory",
                "automatico" => "gauge",
                "processos" => "cpu",
                "inicializacao" => "rocket-launch",
                "ajustes" => "sliders-horizontal",
                "limpeza" => "broom",
                "armazenamento" => "hard-drives",
                "aplicativos" => "squares-four",
                "atualizacoes" => "arrows-clockwise",
                "drivers" => "plug",
                "seguranca" => "shield-check",
                "virustotal" => "scan",
                "rede" => "wifi-high",
                "reparo" => "wrench",
                "backups" => "floppy-disk",
                "ferramentas" => "toolbox",
                "bancada" => "list-checks",
                "configuracoes" => "gear-six",
                "suporte" => "lifebuoy",
                _ => "magnifying-glass"
            };
        }

        /// <summary>Apelidos que o técnico digita e o título não diz (ex.: "wifi" para a Rede).</summary>
        private static string KeysOf(string address) => address switch
        {
            "turbo" => "desempenho rapido lento otimizar ganho",
            "jogo/jogos" => "game fps jogar",
            "jogo/relogio" => "timer resolution precisao",
            "apps" => "cache navegador chrome discord spotify",
            "memoria" => "ram uso reduzir",
            "automatico" => "segundo plano sozinho manutencao agendado",
            "pc" => "hardware pecas bios placa mae upgrade serial",
            "seguranca" => "antivirus defender firewall smartscreen",
            "atualizacoes" => "atualizar patch",
            "drivers" => "placa de video rede atualizar",
            "virustotal" => "virus malware suspeito estranho",
            "limpeza" => "temporarios lixo cache espaco liberar limpar",
            "armazenamento/geral" => "armazenamento disco espaco ssd hd saude pastas ocupado cheio",
            "armazenamento/grandes" => "pesados espaco",
            "armazenamento/duplicados" => "repetidos iguais copia",
            "armazenamento/downloads" => "baixados",
            "processos" => "tarefas gerenciador rodando aberto cpu",
            "inicializacao" => "startup boot abrir junto demora ligar lento",
            "aplicativos/desinstalar" => "uninstall",
            "aplicativos/windows" => "bloatware store fabrica",
            "aplicativos/padrao" => "abrir com navegador pdf associacao",
            "reparo/barra" => "travada icones sumiu",
            "reparo/sistema" => "sfc dism corrompido restauracao",
            "rede" => "internet wifi wi-fi velocidade ping dns conexao caindo",
            "backups" => "ponto de restauracao desfazer registro",
            "reparo/mudancas" => "desfazer historico voltar",
            _ => ""
        };

        /// <summary>
        /// Filtra e ranqueia a cada tecla: toda palavra digitada tem de aparecer em algum campo, sem
        /// ligar para maiúsculas nem acento. Título que começa pelo digitado vem antes; depois, quem
        /// tem tudo no título; por fim, quem só casa na descrição. Empates ficam na ordem do índice.
        /// </summary>
        public static List<SearchHit> Find(IReadOnlyList<SearchHit> index, string query, int max = 8)
        {
            // Split(null) separa por qualquer espaço: tab e espaço fixo colados de uma página também.
            var terms = BenchNaming.PlainLower(query).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (terms.Length == 0) return new List<SearchHit>();
            var joined = string.Join(" ", terms); // espaço dobrado não tira a nota de "começa pelo digitado"
            int Score(SearchHit h) => h.Plain.StartsWith(joined, StringComparison.Ordinal) ? 0 : terms.All(t => h.Plain.Contains(t)) ? 1 : 2;
            return index
                .Where(h => terms.All(t => h.Haystack.Contains(t)))
                .OrderBy(Score) // ordenação estável: o empate preserva a ordem do índice
                .Take(max).ToList();
        }
    }
}
