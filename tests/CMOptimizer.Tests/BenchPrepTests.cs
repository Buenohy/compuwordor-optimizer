using System.Linq;
using CMOptimizer.Services;
using CMOptimizer.Views.Bench;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    /// <summary>A preparação da bancada: o nome composto, as opções do agente e a TAG tirada das regras.</summary>
    [TestFixture]
    public class BenchPrepTests
    {
        // ---------- o nome composto da nomenclatura ----------

        [Test]
        public void Nome_na_nomenclatura_da_bancada()
        {
            Assert.That(BenchNaming.Compose("14181", "Adriana", "", "DESKTOP-OS15EOH"), Is.EqualTo("os_14181_adriana_DESKTOP-OS15EOH"));
        }

        [Test]
        public void Sem_numero_da_os_entram_pessoa_e_empresa()
        {
            Assert.That(BenchNaming.Compose("", "Adriana", "Padaria Central", "PC-BALCAO"), Is.EqualTo("adriana_padaria-central_PC-BALCAO"));
        }

        [Test]
        public void Acentos_e_simbolos_somem_mas_o_host_fica_como_e()
        {
            Assert.That(BenchNaming.Compose("OS nº 14.181", "João D'Ávila", "", "Notebook-João"), Is.EqualTo("os_14181_joao-d-avila_Notebook-João"));
        }

        [Test]
        public void Numero_da_os_sem_digitos_nao_vira_os_()
        {
            Assert.That(BenchNaming.Compose("sem numero", "Ana", "", "PC"), Is.EqualTo("ana_PC"));
        }

        [Test]
        public void Sem_nada_preenchido_sobra_o_host()
        {
            Assert.That(BenchNaming.Compose("", "  ", "", " DESKTOP-1 "), Is.EqualTo("DESKTOP-1"));
        }

        [Test]
        public void Simbolos_seguidos_viram_um_hifen_so()
        {
            Assert.That(BenchNaming.Slug("a__b  c!!d"), Is.EqualTo("a-b-c-d"));
            Assert.That(BenchNaming.Slug("  ***  "), Is.Empty, "só símbolo não deixa resto");
        }

        // ---------- as opções do instalador do agente ----------

        [Test]
        public void Opcoes_do_agente_levam_a_tag_escolhida()
        {
            var options = Winget.Options("NEPPE");
            Assert.That(options, Does.Contain("TAG=\"NEPPE\""));
            Assert.That(options, Does.Contain("SERVER=\"" + Compuword.GlpiServer + "\""));
            Assert.That(options, Does.Contain("RUNNOW=1"));
            Assert.That(Winget.AgentOptions, Is.EqualTo(Winget.Options(Compuword.GlpiTag)), "o suporte continua com a TAG padrão");
        }

        // ---------- a TAG que cai em cada regra ----------

        [Test]
        public void Tag_de_regra_simples_e_o_proprio_padrao()
        {
            Assert.That(AgentGlpiTab.TagFor(Route(("OS", false))), Is.EqualTo("OS"));
            Assert.That(AgentGlpiTab.TagFor(Route(("neppe", true))), Is.EqualTo("neppe"), "igualdade exata também");
        }

        [Test]
        public void Regra_de_dois_contem_vira_tag_composta()
        {
            Assert.That(AgentGlpiTab.TagFor(Route(("loja", false), ("sp", false))), Is.EqualTo("loja sp"));
        }

        [Test]
        public void Regra_impossivel_de_satisfazer_fica_sem_tag()
        {
            Assert.That(AgentGlpiTab.TagFor(Route(("a", true), ("b", true))), Is.Null, "duas igualdades exatas diferentes nunca casam com uma TAG só");
            Assert.That(AgentGlpiTab.TagFor(new TagRoute()), Is.Null, "regra sem teste não entra na lista");
        }

        private static TagRoute Route(params (string Pattern, bool Exact)[] tests) => new TagRoute
        {
            Tests = tests.Select(t => new TagTest { Pattern = t.Pattern, Exact = t.Exact }).ToList()
        };

        // ---------- a marca escolhida pelo técnico vence a do SMBIOS ----------

        [Test]
        public void Marca_de_pente_escolhida_vence_a_do_inventario()
        {
            var d = new SpecData();
            d.Ram.Add(new SpecRam { Maker = "" });
            d.Ram.Add(new SpecRam { Maker = "Samsung" });
            d.Ram.Add(new SpecRam { Maker = "" });
            SpecTab.ApplyRamMakers(d, "Kingston|Crucial|");
            Assert.That(d.Ram[0].Maker, Is.EqualTo("Kingston"));
            Assert.That(d.Ram[1].Maker, Is.EqualTo("Crucial"), "a escolha do técnico vale mais que o SMBIOS");
            Assert.That(d.Ram[2].Maker, Is.EqualTo(""), "pedaço vazio não apaga nem inventa");
            SpecTab.ApplyRamMakers(d, null);
            Assert.That(d.Ram[0].Maker, Is.EqualTo("Kingston"), "sem escolha guardada, nada muda");
        }

        [Test]
        public void Marca_guardada_por_slot_nao_escorrega_quando_um_pente_sai()
        {
            // Gravado com 2 pentes: ChannelA=Kingston, ChannelB=Crucial. O da A saiu para teste.
            var d = new SpecData();
            d.Ram.Add(new SpecRam { Slot = "ChannelB-DIMM0", Maker = "" });
            SpecTab.ApplyRamMakers(d, "ChannelA-DIMM0=Kingston|ChannelB-DIMM0=Crucial");
            Assert.That(d.Ram[0].Maker, Is.EqualTo("Crucial"), "a marca segue o slot, não a posição na lista");

            // Placa que não nomeia slots: a chave sintética #n casa pela posição.
            var semNome = new SpecData();
            semNome.Ram.Add(new SpecRam { Slot = "", Maker = "" });
            semNome.Ram.Add(new SpecRam { Slot = "", Maker = "" });
            SpecTab.ApplyRamMakers(semNome, "#2=Smart");
            Assert.That(semNome.Ram[0].Maker, Is.EqualTo(""));
            Assert.That(semNome.Ram[1].Maker, Is.EqualTo("Smart"));
        }

        // ---------- pessoa e empresa entram minúsculas e sem acento ----------

        [Test]
        public void Pessoa_e_empresa_perdem_maiusculas_e_acentos()
        {
            Assert.That(BenchNaming.PlainLower("João D'Ávila"), Is.EqualTo("joao d'avila"));
            Assert.That(BenchNaming.PlainLower("AÇOUGUE São José"), Is.EqualTo("acougue sao jose"));
            Assert.That(BenchNaming.PlainLower("ja minusculo 123"), Is.EqualTo("ja minusculo 123"), "o que já está certo passa reto");
            Assert.That(BenchNaming.PlainLower(""), Is.EqualTo(""));
        }
    }
}
