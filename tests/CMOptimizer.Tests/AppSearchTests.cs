using System.Collections.Generic;
using System.Linq;
using CMOptimizer.Views;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    /// <summary>A pesquisa do app: filtra a cada tecla, sem ligar para acento, e ranqueia o título primeiro.</summary>
    [TestFixture]
    public sealed class AppSearchTests
    {
        private static List<SearchHit> Index() => new()
        {
            new SearchHit("temperatura", "Temperatura", "", "Processador, memória e discos", "calor quente"),
            new SearchHit("rede", "Rede", "Consertos", "Testar a conexão e o DNS", "internet wifi"),
            new SearchHit("limpeza", "Limpeza", "Disco", "Temporários e caches", "lixo liberar espaco"),
            new SearchHit("ajustes/privacidade", "Telemetria básica", "Ajustes do Windows — Privacidade", "Reduz o que o Windows conta à Microsoft")
        };

        [Test]
        public void Acha_sem_acento_e_sem_maiusculas()
        {
            var hits = AppSearch.Find(Index(), "TEMPERATURA");
            Assert.That(hits.Single().Address, Is.EqualTo("temperatura"));
            Assert.That(AppSearch.Find(Index(), "temporarios").Single().Address, Is.EqualTo("limpeza"),
                "a descrição com acento casa com o digitado sem acento");
        }

        [Test]
        public void Apelido_resolve_o_que_o_titulo_nao_diz()
        {
            Assert.That(AppSearch.Find(Index(), "wifi").Single().Address, Is.EqualTo("rede"));
            Assert.That(AppSearch.Find(Index(), "lixo").Single().Address, Is.EqualTo("limpeza"));
        }

        [Test]
        public void Titulo_vence_descricao_no_ranque()
        {
            var index = new List<SearchHit>
            {
                new("limpeza", "Limpeza", "", "Os caches que o disco acumula"),
                new("armazenamento/geral", "Disco", "", "Visão geral do espaço")
            };
            var hits = AppSearch.Find(index, "disco");
            Assert.That(hits[0].Address, Is.EqualTo("armazenamento/geral"), "quem tem o termo no TÍTULO vem antes");
            Assert.That(hits[1].Address, Is.EqualTo("limpeza"));
        }

        [Test]
        public void Toda_palavra_digitada_precisa_casar()
        {
            Assert.That(AppSearch.Find(Index(), "windows telemetria").Single().Address, Is.EqualTo("ajustes/privacidade"),
                "as palavras podem estar em campos diferentes do mesmo item");
            Assert.That(AppSearch.Find(Index(), "temperatura wifi"), Is.Empty, "palavras de itens diferentes não casam");
        }

        [Test]
        public void Vazio_e_so_espacos_nao_devolvem_nada()
        {
            Assert.That(AppSearch.Find(Index(), ""), Is.Empty);
            Assert.That(AppSearch.Find(Index(), "   "), Is.Empty);
        }

        [Test]
        public void Lista_limita_em_oito_por_padrao()
        {
            var many = Enumerable.Range(1, 20).Select(i => new SearchHit("p" + i, "Página " + i, "", "")).ToList();
            Assert.That(AppSearch.Find(many, "pagina"), Has.Count.EqualTo(8));
        }

        [Test]
        public void Indice_fixo_cobre_as_paginas_fora_dos_grupos()
        {
            var fixo = AppSearch.Fixed();
            foreach (var address in new[] { "inicio", "saude", "temperatura", "ferramentas", "configuracoes", "suporte" })
                Assert.That(fixo.Any(h => h.Address == address), Is.True, address);
        }

        [Test]
        public void Bancada_entra_com_as_abas_e_o_notebook_so_em_notebook()
        {
            var laptop = AppSearch.Bench(laptop: true);
            var desktop = AppSearch.Bench(laptop: false);
            Assert.That(laptop.Any(h => h.Address == "bancada/notebook"), Is.True);
            Assert.That(desktop.Any(h => h.Address == "bancada/notebook"), Is.False);
            foreach (var address in new[] { "bancada", "bancada/ficha", "bancada/corrida", "bancada/relatorio" })
                Assert.That(desktop.Any(h => h.Address == address), Is.True, address);
            Assert.That(AppSearch.Find(laptop, "touchpad").Single().Address, Is.EqualTo("bancada/notebook"),
                "o apelido da etapa acha a aba certa");
        }

        [Test]
        public void Icone_e_o_mesmo_do_menu_e_a_aba_herda_o_da_pagina()
        {
            Assert.That(new SearchHit("rede", "Rede", "", "").Icon, Is.EqualTo("wifi-high"));
            Assert.That(AppSearch.IconOf("armazenamento/duplicados"), Is.EqualTo("hard-drives"), "a aba usa o ícone da página");
            Assert.That(AppSearch.IconOf("bancada/ficha"), Is.EqualTo("list-checks"));
            Assert.That(new SearchHit("ajustes/privacidade", "Telemetria", "", "", icon: "detective").Icon, Is.EqualTo("detective"),
                "ícone explícito (grupo de ajustes) vence o do endereço");
        }

        [Test]
        public void Segunda_linha_junta_trilha_e_descricao()
        {
            Assert.That(new SearchHit("rede", "Rede", "Consertos", "Testar a conexão").Detail, Is.EqualTo("Consertos — Testar a conexão"));
            Assert.That(new SearchHit("inicio", "Início", "", "O resumo do PC").Detail, Is.EqualTo("O resumo do PC"));
        }

        [Test]
        public void Tab_espaco_fixo_e_espaco_dobrado_nao_escondem_o_resultado()
        {
            var index = new[] { new SearchHit("jogo", "Modo Jogo", "", "") };
            // Texto colado de uma página web vem com tab ou espaço fixo (U+00A0) no lugar do espaço.
            Assert.That(AppSearch.Find(index, "modo\tjogo"), Has.Count.EqualTo(1), "tab separa termos");
            Assert.That(AppSearch.Find(index, "modo\u00A0jogo"), Has.Count.EqualTo(1), "espaço fixo separa termos");
            var two = new[] { new SearchHit("x", "Outro modo jogo aqui", "", ""), new SearchHit("jogo", "Modo Jogo", "", "") };
            Assert.That(AppSearch.Find(two, "modo  jogo")[0].Address, Is.EqualTo("jogo"),
                "espaço dobrado não tira a nota de quem começa pelo digitado");
        }
    }
}
