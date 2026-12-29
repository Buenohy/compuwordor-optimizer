using System;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    [TestFixture]
    public class GlpiApiTests
    {
        private const string User = "bancada", Password = "s3nh4";

        /// <summary>JSON legível nos testes: apóstrofo vira aspas.</summary>
        private static byte[] J(string s) => Encoding.UTF8.GetBytes(s.Replace('\'', '"'));

        /// <summary>Servidor de mentira que já sabe abrir e fechar sessão; o resto é de cada teste.</summary>
        private static MiniServer Glpi(Func<string, string, (int, byte[])>? rest = null) => new((path, body) =>
        {
            if (path.StartsWith("/apirest.php/initSession", StringComparison.Ordinal)) return (200, J("{'session_token':'tok1'}"));
            if (path.StartsWith("/apirest.php/killSession", StringComparison.Ordinal)) return (200, J("{}"));
            return rest?.Invoke(path, body) ?? (404, J("['ERRO','não mapeado no teste']"));
        });

        private static GlpiSession Open(MiniServer s) =>
            Task.Run(() => GlpiSession.Open(s.Url + "/apirest.php", User, Password)).GetAwaiter().GetResult();

        private static T Run<T>(Task<T> t) => Task.Run(() => t).GetAwaiter().GetResult();
        private static void Run(Task t) => Task.Run(() => t).GetAwaiter().GetResult();

        // ---------- sessão ----------

        [Test]
        public void Sessao_abre_com_usuario_e_senha_e_avisa_o_servidor_ao_fechar()
        {
            using var s = Glpi();
            using (var g = Open(s)) Run(g.Close());
            var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes(User + ":" + Password));
            Assert.That(s.Requests[0].Head, Does.StartWith("GET /apirest.php/initSession").And.Contain("Authorization: Basic " + basic));
            Assert.That(s.Requests[1].Head, Does.StartWith("GET /apirest.php/killSession").And.Contain("Session-Token: tok1"));
            Assert.That(s.Requests, Has.Count.EqualTo(2), "fechar duas vezes não pode avisar duas vezes");
        }

        [Test]
        public void Login_recusado_vira_erro_claro()
        {
            using var s = new MiniServer((path, body) => (401, J("['ERROR_GLPI_LOGIN','login inválido']")));
            var ex = Assert.CatchAsync<GlpiException>(() => GlpiSession.Open(s.Url + "/apirest.php", User, "errada"));
            Assert.That(ex!.Problem, Is.EqualTo(GlpiProblem.BadLogin));
            Assert.That(ex.Message, Does.Contain("usuário ou a senha"));
        }

        [Test]
        public void GLPI_fora_do_ar_vira_erro_de_rede() =>
            Assert.That(Assert.CatchAsync<GlpiException>(() => GlpiSession.Open("http://127.0.0.1:9/apirest.php", User, Password))!.Problem,
                Is.EqualTo(GlpiProblem.Offline));

        // ---------- computador ----------

        [Test]
        public void Computador_e_achado_por_serie_e_uuid_sem_ligar_para_maiusculas()
        {
            using var s = Glpi((path, body) => path.StartsWith("/apirest.php/search/Computer", StringComparison.Ordinal)
                ? (200, J("{'totalcount':2,'data':[{'2':8,'1':'OUTRO','5':'ABC123','47':'OUTRO-UUID'},{'2':7,'1':'DESKTOP-OS15EOH','5':'ABC123','47':'UUID-1'}]}"))
                : (404, J("[]")));
            using var g = Open(s);
            var pc = Run(g.FindComputer(" abc123", "uuid-1 "));
            Assert.That((pc?.Id, pc?.Name), Is.EqualTo((7, "DESKTOP-OS15EOH")));
            Assert.That(s.Requests[1].Head.Split(' ')[1],
                Does.Contain("criteria[0][field]=5").And.Contain("criteria[1][field]=47").And.Contain("[value]=%20abc123"));
        }

        [Test]
        public void Computador_sem_inventario_vem_nulo()
        {
            using var s = Glpi((path, body) => (200, J("{'totalcount':0,'count':0,'data':[]}")));
            using var g = Open(s);
            Assert.That(Run(g.FindComputer("ABC", "U1")), Is.Null);
        }

        [Test]
        public void Busca_sem_serie_e_sem_uuid_nem_sai_do_app()
        {
            // VM sem SMBIOS preenchido: a busca vazia traria a frota inteira e poderia "casar" PC alheio.
            using var s = Glpi((path, body) => (200, J("{'totalcount':0,'count':0,'data':[]}")));
            using var g = Open(s);
            Assert.That(Run(g.FindComputer("  ", "")), Is.Null);
            Assert.That(s.Requests, Has.Count.EqualTo(1), "só o initSession: nenhuma busca foi feita");
        }

        [Test]
        public void Renomear_e_tecnico_vao_juntos_num_PUT_com_input()
        {
            using var s = Glpi((path, body) => (200, J("[{'7':true,'message':''}]")));
            using var g = Open(s);
            Run(g.UpdateComputer(7, "os_14181_adriana_DESKTOP-OS15EOH", 42));
            Assert.That(s.Requests[1].Head, Does.StartWith("PUT /apirest.php/Computer/7"));
            Assert.That(s.Requests[1].Body, Is.EqualTo("{\"input\":{\"name\":\"os_14181_adriana_DESKTOP-OS15EOH\",\"users_id_tech\":42}}"));
        }

        // ---------- listas que vêm do GLPI ----------

        [Test]
        public void Tecnicos_vem_da_lista_do_GLPI_com_nome_ou_login()
        {
            using var s = Glpi((path, body) => path.StartsWith("/apirest.php/search/User", StringComparison.Ordinal)
                ? (200, J("{'data':[{'2':42,'1':'gabriel','34':'Bueno','9':'Gabriel'},{'2':43,'1':'ana','34':null,'9':null}]}"))
                : (404, J("[]")));
            using var g = Open(s);
            var list = Run(g.Technicians("Técnico"));
            Assert.That(list.Select(u => (u.Id, u.Name)), Is.EqualTo(new[] { (43, "ana"), (42, "Bueno Gabriel") }));
            var query = s.Requests[1].Head.Split(' ')[1];
            Assert.That(query, Does.Contain("criteria[0][field]=8").And.Contain("criteria[1][field]=20"), "filtra ativos e o perfil");
        }

        [Test]
        public void Marcas_de_memoria_vem_sem_repetir_e_em_ordem_alfabetica()
        {
            using var s = Glpi((path, body) => path.StartsWith("/apirest.php/DeviceMemory", StringComparison.Ordinal)
                ? (200, J("[{'manufacturers_id':'Kingston'},{'manufacturers_id':'kingston'},{'manufacturers_id':'Crucial'}]"))
                : (404, J("[]")));
            using var g = Open(s);
            Assert.That(Run(g.MemoryMakers()), Is.EqualTo(new[] { "Crucial", "Kingston" }), "sem repetir maiúsculas, fica a primeira grafia");
            Assert.That(s.Requests[1].Head.Split(' ')[1],
                Does.StartWith("/apirest.php/DeviceMemory").And.Contain("expand_dropdowns=true").And.Contain("range=0-199"));
        }

        [Test]
        public void Marcas_de_memoria_pedem_outra_pagina_so_quando_a_atual_vem_cheia()
        {
            var cheia = string.Join(",", Enumerable.Range(0, 200).Select(i => $"{{'manufacturers_id':'Marca {i:000}'}}"));
            using var s = Glpi((path, body) => true switch
            {
                // 206 é como o GLPI avisa que a página não é tudo; a última vem 200.
                _ when path.Contains("range=0-199") => (206, J("[" + cheia + "]")),
                _ when path.Contains("range=200-399") => (200, J("[{'manufacturers_id':'Marca 200'},{'manufacturers_id':'Marca 201'}]")),
                _ => (404, J("[]"))
            });
            using var g = Open(s);
            var makers = Run(g.MemoryMakers());
            Assert.That(makers, Has.Count.EqualTo(202));
            Assert.That((makers[0], makers[201]), Is.EqualTo(("Marca 000", "Marca 201")));
            Assert.That(s.Requests, Has.Count.EqualTo(3), "a página pela metade é a última: não pede a terceira");
        }

        [Test]
        public void Marca_de_memoria_numerica_vazia_ou_nbsp_fica_de_fora()
        {
            // Sem marca o GLPI expande para "&nbsp;" (ou deixa 0); sem expand_dropdowns viria só o id numérico.
            using var s = Glpi((path, body) => path.StartsWith("/apirest.php/DeviceMemory", StringComparison.Ordinal)
                ? (200, J("[{'manufacturers_id':17},{'manufacturers_id':0},{'manufacturers_id':'&nbsp;'},{'manufacturers_id':''},{'manufacturers_id':' Corsair '},{}]"))
                : (404, J("[]")));
            using var g = Open(s);
            Assert.That(Run(g.MemoryMakers()), Is.EqualTo(new[] { "Corsair" }), "número não é nome de marca, e o nome vem aparado");
        }

        [Test]
        public void GLPI_sem_pentes_cadastrados_vem_lista_vazia_sem_erro()
        {
            using (var s = Glpi((path, body) => (200, J("[]"))))
            using (var g = Open(s))
                Assert.That(Run(g.MemoryMakers()), Is.Empty);
            // O GLPI também responde 400 ERROR_RANGE_EXCEED_TOTAL quando o range já começa depois do fim.
            using (var s = Glpi((path, body) => (400, J("['ERROR_RANGE_EXCEED_TOTAL','Range exceed total']"))))
            using (var g = Open(s))
                Assert.That(Run(g.MemoryMakers()), Is.Empty, "o 400 do range além do fim não é erro");
        }

        [Test]
        public void Regras_de_TAG_ficam_na_ordem_do_GLPI_e_a_primeira_que_casa_vence()
        {
            using var s = Glpi((path, body) => true switch
            {
                _ when path.StartsWith("/apirest.php/RuleImportEntity?", StringComparison.Ordinal) =>
                    (200, J("[{'id':1,'name':'Neppe','ranking':2,'is_active':1},{'id':2,'name':'Bancada','ranking':1,'is_active':1},{'id':3,'name':'Por nome','ranking':3,'is_active':1},{'id':4,'name':'Velha','ranking':0,'is_active':0}]")),
                // O GLPI 11 só deixa ler critérios e ações pela lista plana (todas as regras juntas, por rules_id).
                _ when path.StartsWith("/apirest.php/RuleCriteria?", StringComparison.Ordinal) => (200, J(
                    "[{'rules_id':1,'criteria':'tag','condition':0,'pattern':'NEPPE'}," +
                    "{'rules_id':2,'criteria':'tag','condition':2,'pattern':'OS'}," +
                    "{'rules_id':3,'criteria':'name','condition':2,'pattern':'x'}]")),
                _ when path.StartsWith("/apirest.php/RuleAction?", StringComparison.Ordinal) => (200, J(
                    "[{'rules_id':1,'field':'entities_id','value':'9'},{'rules_id':2,'field':'entities_id','value':'3'}]")),
                _ when path.Contains("/Entity/9") => (200, J("{'id':9,'completename':'Entidade raiz > Compuword Soluções > Neppe'}")),
                _ when path.Contains("/Entity/3") => (200, J("{'id':3,'completename':'Entidade raiz > Assistência Técnica > OS'}")),
                _ => (404, J("[]"))
            });
            using var g = Open(s);
            var routes = Run(g.TagRoutes());

            Assert.That(routes.Select(r => (r.Tag, r.Entity)), Is.EqualTo(new[]
            {
                ("OS", "Entidade raiz > Assistência Técnica > OS"),
                ("NEPPE", "Entidade raiz > Compuword Soluções > Neppe")
            }), "só as regras de TAG ativas, na ordem de avaliação");

            Assert.That(GlpiSession.Match(routes, "minhaOSx")?.EntityId, Is.EqualTo(3), "contém, sem diferenciar maiúsculas");
            Assert.That(GlpiSession.Match(routes, " neppe ")?.EntityId, Is.EqualTo(9), "igualdade exata, sem diferenciar maiúsculas");
            Assert.That(GlpiSession.Match(routes, "zzz"), Is.Null);
        }

        // ---------- bloco do plugin Fields ----------

        [Test]
        public void Campos_da_bancada_vao_no_update_do_computador_para_o_hook_do_plugin()
        {
            // O plugin Fields não aceita POST/PUT no tipo do bloco (canCreate falso até para o admin):
            // o app grava pelo update do Computer com "_plugin_fields_data", que cria ou atualiza a linha.
            using var s = Glpi((path, body) => true switch
            {
                _ when path.StartsWith("/apirest.php/PluginFieldsContainer?", StringComparison.Ordinal) =>
                    (200, J("[{'id':9,'name':'ordemdeservio'},{'id':4,'name':'bancada'}]")),
                _ when path.StartsWith("/apirest.php/Computer/7", StringComparison.Ordinal) => (200, J("[{'7':true}]")),
                _ => (404, J("[]"))
            });
            using var g = Open(s);
            var values = new[] { new System.Collections.Generic.KeyValuePair<string, object?>("cputemperaturamaximaentradafield", 96.5) };

            Run(g.SaveFields("bancada", 7, values));
            Assert.That(s.Requests[2].Head, Does.StartWith("PUT /apirest.php/Computer/7 "));
            Assert.That(s.Requests[2].Body, Does.Contain("\"_plugin_fields_data\":{").And.Contain("\"plugin_fields_containers_id\":4")
                .And.Contain("\"items_id\":7").And.Contain("\"cputemperaturamaximaentradafield\":96.5"));

            var ex = Assert.CatchAsync<GlpiException>(() => g.SaveFields("inexistente", 7, values));
            Assert.That(ex!.Problem, Is.EqualTo(GlpiProblem.NotFound), "bloco que não existe no GLPI vira erro claro");
        }

        // ---------- documento ----------

        [Test]
        public void Relatorio_sobe_em_multipart_e_e_ligado_ao_computador()
        {
            using var s = Glpi((path, body) => true switch
            {
                _ when path == "/apirest.php/Document" => (201, J("{'id':99}")),
                _ when path == "/apirest.php/Document_Item" => (201, J("{'id':1}")),
                _ => (404, J("[]"))
            });
            using var g = Open(s);
            var html = Encoding.UTF8.GetBytes("<html>relatório</html>");

            Assert.That(Run(g.UploadDocument("Bancada os 14181", "relatorio.html", html)), Is.EqualTo(99));
            var up = s.Requests[1];
            Assert.That(up.Head, Does.StartWith("POST /apirest.php/Document ").And.Contain("multipart/form-data"));
            Assert.That(up.Body, Does.Contain("{\"input\":{\"name\":\"Bancada os 14181\",\"_filename\":[\"relatorio.html\"]}}"));
            Assert.That(up.Body, Does.Contain("relatório</html>").And.Contain("filename[0]"));

            Run(g.LinkDocument(99, "Computer", 7));
            Assert.That(s.Requests[2].Body, Does.Contain("\"documents_id\":99").And.Contain("\"items_id\":7"));
        }

        // ---------- montagem do input ----------

        [Test]
        public void Texto_com_aspas_e_quebra_de_linha_vai_escapado()
        {
            var json = GlpiSession.Input(new[] { new System.Collections.Generic.KeyValuePair<string, object?>("obs", "linha 1\n\"aspas\"") });
            Assert.That(json, Is.EqualTo("{\"input\":{\"obs\":\"linha 1\\n\\\"aspas\\\"\"}}"));
        }
    }
}
