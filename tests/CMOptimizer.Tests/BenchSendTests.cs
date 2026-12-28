using System;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    [TestFixture]
    public class BenchSendTests
    {
        private static byte[] J(string s) => Encoding.UTF8.GetBytes(s.Replace('\'', '"'));

        private static MiniServer Server(Func<string, string, (int, byte[])> rest) => new((path, body) =>
        {
            if (path.StartsWith("/apirest.php/initSession", StringComparison.Ordinal)) return (200, J("{'session_token':'tok1'}"));
            if (path.StartsWith("/apirest.php/killSession", StringComparison.Ordinal)) return (200, J("{}"));
            return rest(path, body);
        });

        private static GlpiSession Open(MiniServer s) =>
            Task.Run(() => GlpiSession.Open(s.Url + "/apirest.php", "bancada", "s3nh4")).GetAwaiter().GetResult();

        private static T Run<T>(Task<T> t) => Task.Run(() => t).GetAwaiter().GetResult();

        private static (int Code, byte[] Body) Found(string path) =>
            path.StartsWith("/apirest.php/search/Computer", StringComparison.Ordinal)
                ? (200, J("{'totalcount':1,'data':[{'2':7,'1':'DESKTOP-OS15EOH','5':'ABC123','47':'UUID-1'}]}"))
                : (404, J("[]"));

        [Test]
        public void Envio_grava_o_bloco_sobe_os_anexos_e_liga_ao_computador_e_ao_chamado()
        {
            int docs = 98;
            using var s = Server((path, body) => true switch
            {
                _ when path.StartsWith("/apirest.php/search/Computer", StringComparison.Ordinal) => Found(path),
                _ when path.StartsWith("/apirest.php/PluginFieldsContainer?", StringComparison.Ordinal) => (200, J("[{'id':4,'name':'bancada'}]")),
                _ when path.StartsWith("/apirest.php/Computer/7", StringComparison.Ordinal) => (200, J("[{'7':true}]")),
                _ when path == "/apirest.php/Document" => (201, Encoding.UTF8.GetBytes("{\"id\":" + ++docs + "}")),
                _ when path == "/apirest.php/Document_Item" => (201, J("{'id':1}")),
                _ => (404, J("[]"))
            });
            using var g = Open(s);

            var done = Run(BenchSend.Send(g, BenchSample.Report(BenchReport.PhaseIn), BenchSample.Report(BenchReport.PhaseOut), "14181"));

            Assert.That((done.ComputerId, done.HtmlDocumentId, done.JsonDocumentId, done.TicketLinked, done.TicketWarning),
                Is.EqualTo((7, 99, 100, true, "")));

            var fields = s.Requests.Single(r => r.Head.StartsWith("PUT /apirest.php/Computer/7 ", StringComparison.Ordinal));
            Assert.That(fields.Body, Does.Contain("\"_plugin_fields_data\":{").And.Contain("\"items_id\":7")
                .And.Contain("\"cputemperaturamaximaentradafield\":96.5").And.Contain("\"bancadatecnicofield\":\"Bueno Gabriel\""));

            var uploads = s.Requests.Where(r => r.Head.StartsWith("POST /apirest.php/Document ", StringComparison.Ordinal)).ToList();
            Assert.That(uploads, Has.Count.EqualTo(2), "um HTML e um JSON");
            Assert.That(uploads[0].Body, Does.Contain("<!DOCTYPE html>").And.Contain(".html"));
            Assert.That(uploads[1].Body, Does.Contain("\"entrada\"").And.Contain("\"saida\"").And.Contain(".json"));

            var links = s.Requests.Where(r => r.Head.StartsWith("POST /apirest.php/Document_Item", StringComparison.Ordinal)).Select(r => r.Body).ToList();
            Assert.That(links.Count(b => b.Contains("\"itemtype\":\"Computer\"") && b.Contains("\"items_id\":7")), Is.EqualTo(2));
            Assert.That(links.Count(b => b.Contains("\"itemtype\":\"Ticket\"") && b.Contains("\"items_id\":14181")), Is.EqualTo(2));

            int fieldsAt = s.Requests.FindIndex(r => r.Head.StartsWith("PUT /apirest.php/Computer/7 ", StringComparison.Ordinal));
            int docAt = s.Requests.FindIndex(r => r.Head.StartsWith("POST /apirest.php/Document ", StringComparison.Ordinal));
            Assert.That(fieldsAt, Is.LessThan(docAt), "os campos valem mais: vão antes dos anexos");
        }

        [Test]
        public void Computador_sem_inventario_vira_erro_pedindo_o_agente()
        {
            using var s = Server((path, body) => path.StartsWith("/apirest.php/search/Computer", StringComparison.Ordinal)
                ? (200, J("{'totalcount':0,'data':[]}"))
                : (404, J("[]")));
            using var g = Open(s);

            var ex = Assert.CatchAsync<GlpiException>(() => BenchSend.Send(g, BenchSample.Report(BenchReport.PhaseIn), null, ""));
            Assert.That(ex!.Problem, Is.EqualTo(GlpiProblem.NotFound));
            Assert.That(ex.Message, Does.Contain("Agente GLPI"));
            Assert.That(s.Requests.Any(r => r.Head.Contains("/Document")), Is.False, "nada sobe sem o computador");
        }

        [Test]
        public void Chamado_errado_nao_derruba_o_envio()
        {
            int docs = 98;
            using var s = Server((path, body) => true switch
            {
                _ when path.StartsWith("/apirest.php/search/Computer", StringComparison.Ordinal) => Found(path),
                _ when path.StartsWith("/apirest.php/PluginFieldsContainer?", StringComparison.Ordinal) => (200, J("[{'id':4,'name':'bancada'}]")),
                _ when path.StartsWith("/apirest.php/Computer/7", StringComparison.Ordinal) => (200, J("[{'7':true}]")),
                _ when path == "/apirest.php/Document" => (201, Encoding.UTF8.GetBytes("{\"id\":" + ++docs + "}")),
                _ when path == "/apirest.php/Document_Item" && body.Contains("\"itemtype\":\"Ticket\"") => (404, J("['ERRO','não achei']")),
                _ when path == "/apirest.php/Document_Item" => (201, J("{'id':1}")),
                _ => (404, J("[]"))
            });
            using var g = Open(s);

            var done = Run(BenchSend.Send(g, null, BenchSample.Report(BenchReport.PhaseOut), "999999"));

            Assert.That(done.TicketLinked, Is.False);
            Assert.That(done.TicketWarning, Does.Contain("999999"));
            Assert.That((done.HtmlDocumentId, done.JsonDocumentId), Is.EqualTo((99, 100)), "o computador recebeu tudo");
        }

        [Test]
        public void Sem_nenhuma_corrida_nem_tenta_a_rede()
        {
            using var s = Server((path, body) => (404, J("[]")));
            using var g = Open(s);

            Assert.CatchAsync<InvalidOperationException>(() => BenchSend.Send(g, null, null, "1"));
            Assert.That(s.Requests, Has.Count.EqualTo(1), "só a abertura da sessão");
        }
    }
}
