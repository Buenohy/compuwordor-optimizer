namespace CMOptimizer.Views
{
    /// <summary>Uma pergunta frequente, com a resposta e, quando ajuda, a página que resolve.</summary>
    public sealed class Faq
    {
        public string Question { get; }
        public string Answer { get; }
        public string? Action { get; }
        public string? Page { get; }
        private Faq(string question, string answer, string? action = null, string? page = null) { Question = question; Answer = answer; Action = action; Page = page; }

        public static readonly Faq[] All =
        {
            new("Como desfaço um ajuste?", "Em Reparo, na aba Mudanças feitas, cada ajuste tem o próprio Desfazer, e há um botão para todos. Se o Windows não ficou bem depois de uma mudança maior, volte a um ponto de restauração em Backups.", "Ver mudanças feitas", "reparo/mudancas"),
            new("Meus ajustes mudaram depois de uma atualização do Windows. E agora?", "Atualizações grandes devolvem algumas opções ao padrão. O Turbo percebe e mostra quais foram, com o botão Aplicar de novo.", "Abrir o Turbo", "turbo"),
            new("Por que o app pede administrador?", "Limpar pastas do sistema, trocar o DNS e mudar opções que valem para o PC todo são coisas que o Windows só deixa um administrador fazer. O resto funciona no modo comum."),
            new("Reduzir a memória deixa o PC mais rápido?", "Só quando ela está perto de encher. Memória livre não acelera nada sozinha: o Windows usa a que sobra para guardar o que você abre mais. O botão ajuda antes de um jogo ou de um programa pesado.", "Ver a memória", "memoria"),
            new("O que a otimização automática faz?", "A cada 30 segundos ela olha a memória, o processador, os temporários e o disco, e só age quando algo passa do limite que você escolheu. Não fecha programas, não esvazia a Lixeira e não apaga documentos. Tudo que ela fez fica anotado.", "Ver os limites", "automatico"),
            new("O Modo Jogo pode causar banimento?", "Ele não toca no jogo: não lê a memória dele, não muda arquivos e não põe nada dentro. Só troca o plano de energia e a prioridade dos outros programas, como você faria pelo próprio Windows."),
            new("O Modo Jogo não percebeu o meu jogo. O que faço?", "Abra Modo Jogo, clique em Adicionar jogo e escolha o programa dele. Também dá para preparar o PC na hora com Preparar agora.", "Abrir o Modo Jogo", "jogo/jogos"),
            new("Por que a temperatura do processador não aparece?", "O Windows não informa essa temperatura para os programas. A página Temperatura explica como instalar o leitor de sensores, que é opcional e gratuito.", "Ver temperaturas", "temperatura"),
            new("Como fecho o app de vez?", "Clique no ícone dele ao lado do relógio e escolha Sair. Fechar a janela só a esconde, para a otimização automática e o Modo Jogo continuarem."),
            new("O app envia meus dados para alguém?", "Dados de uso, não. Ao pedir suporte, a Compuword recebe o que está descrito acima. Na conferência do VirusTotal, vai só a impressão digital de cada programa, e nunca o arquivo.")
        };
    }
}
