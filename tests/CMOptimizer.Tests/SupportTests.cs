using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using CMOptimizer.Core;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    [TestFixture]
    public class SupportTests
    {
        // ---------- telefone e mensagem ----------

        [TestCase("11 94003-6763", "5511940036763", "(11) 94003-6763")]
        [TestCase("(11)940036763", "5511940036763", "(11) 94003-6763")]
        [TestCase("+55 11 94003 6763", "5511940036763", "(11) 94003-6763")]
        [TestCase("011 4224-1000", "551142241000", "(11) 4224-1000")]
        [TestCase("55 55 99999-1234", "5555999991234", "(55) 99999-1234")]
        [TestCase("(55) 3222-1000", "555532221000", "(55) 3222-1000")]
        [TestCase("+351 912 345 678", "351912345678", "+351912345678")]
        public void Telefone_aceita_do_jeito_que_se_digita(string typed, string digits, string shown)
        {
            Assert.That(PhoneNumber.Digits(typed), Is.EqualTo(digits));
            Assert.That(PhoneNumber.Format(typed), Is.EqualTo(shown));
            Assert.That(PhoneNumber.Digits(shown), Is.EqualTo(digits), "formatar não pode mudar o número");
        }

        [TestCase("")]
        [TestCase("94003-6763")]
        [TestCase("11 9400")]
        [TestCase("11 84003-6763")]
        [TestCase("11 94003-67631")]
        [TestCase("não tenho")]
        public void Telefone_incompleto_e_recusado(string typed) => Assert.That(PhoneNumber.Digits(typed), Is.Null);

        private static SupportRequest Ask(bool company = false, string name = " Maria Souza ") =>
            new() { Name = name, Phone = "11987654321", IsCompany = company, Company = " Padaria Central ", Machine = "RECEPCAO-01", Windows = "Windows 11 Pro 25H2" };

        [Test]
        public void Mensagem_do_WhatsApp_leva_o_que_o_atendente_precisa()
        {
            Assert.That(Ask().Message(), Is.EqualTo("Olá! Preciso de suporte.\n\nNome: Maria Souza\nTelefone: (11) 98765-4321\nAtendimento: individual\nComputador: RECEPCAO-01, Windows 11 Pro 25H2"));
            Assert.That(Ask(true).Message(), Does.Contain("Atendimento: empresa (Padaria Central)\n"));
        }

        [Test]
        public void Pedido_incompleto_diz_o_que_falta()
        {
            Assert.That(Ask().Problem(), Is.Null);
            Assert.That(Ask(name: " ").Problem(), Does.Contain("nome"));
            var r = Ask(); r.Phone = "123";
            Assert.That(r.Problem(), Does.Contain("telefone"));
        }

        // ---------- CRM ----------

        [Test]
        public void CRM_recebe_o_pedido_no_formato_combinado()
        {
            using var s = new MiniServer((path, body) => (201, Encoding.UTF8.GetBytes("{\"numero\":\"1234\"}")));
            var number = Task.Run(() => Crm.Open(Ask(true), s.Url + "/chamados")).GetAwaiter().GetResult();
            Assert.That(number, Is.EqualTo("1234"));
            var (head, sent) = s.Requests.Single();
            Assert.That(head, Does.StartWith("POST /chamados HTTP/1.1").And.Contain("Content-Type: application/json; charset=utf-8"));
            var t = Json.Read<Crm.Ticket>(sent)!;
            Assert.That((t.Source, t.Name, t.Phone, t.Kind, t.Company, t.Machine), Is.EqualTo(("CMOptimizer", "Maria Souza", "5511987654321", "empresa", "Padaria Central", "RECEPCAO-01")));
            Assert.That(DateTimeOffset.Parse(t.Created), Is.EqualTo(DateTimeOffset.Now).Within(TimeSpan.FromMinutes(1)));
            foreach (var field in new[] { "origem", "nome", "telefone", "tipo", "empresa", "computador", "windows", "versao_app", "criado_em" }) Assert.That(sent, Does.Contain("\"" + field + "\""));
        }

        [Test]
        public void CRM_fora_do_ar_vira_erro_e_resposta_sem_numero_vale()
        {
            using var s = new MiniServer((path, body) => path == "/ok" ? (200, Encoding.UTF8.GetBytes("ok")) : (500, new byte[0]));
            Assert.That(async () => await Task.Run(() => Crm.Open(Ask(), s.Url + "/erro")), Throws.Exception.With.Message.Contains("500"));
            Assert.That(Task.Run(() => Crm.Open(Ask(), s.Url + "/ok")).GetAwaiter().GetResult(), Is.Empty);
        }

        [Test]
        public void Enquanto_o_CRM_nao_tem_endereco_o_app_nao_tenta() => Assert.That(Crm.Connected, Is.EqualTo(Compuword.CrmUrl.Length > 0));

        // ---------- GLPI Agent ----------

        // Saídas reais do GLPI Agent 1.17.
        private const string Sent = @"[Wed Dec 23 00:08:45 2026][info] GLPI Agent service starting
[Wed Dec 23 00:08:45 2026][info] target server0: next run: Wed Dec 23 00:08:45 2026 - https://app.compuword.com.br/front/inventory.php
[Wed Dec 23 00:08:45 2026][info] sending contact request to server0
[Wed Dec 23 00:08:48 2026][info] running task Inventory
[Wed Dec 23 00:08:48 2026][info] New inventory from PC-2026-12-23-00-08-45 for server0 (tag=SuporteOS)";
        private const string Next = "\n[Wed Dec 23 00:08:54 2026][info] target server0: next run: Wed Dec 23 23:37:15 2026 - https://app.compuword.com.br/front/inventory.php";
        private const string Offline = @"[info] target server0: server https://app.compuword.com.br/front/inventory.php
[info] sending prolog request to server0
[error] [http client] communication error: 500 Can't connect to app.compuword.com.br:443
[error] Failed to request prolog with server at https://app.compuword.com.br/front/inventory.php";

        private static (AgentStep Step, string? Error) Read(string text, bool ended = false) => AgentLog.Read(text.Replace("\r", "").Split('\n'), ended);

        [Test]
        public void So_diz_que_enviou_depois_que_o_agente_terminou()
        {
            Assert.That(Read(Sent).Step, Is.EqualTo(AgentStep.Working));
            Assert.That(Read(Sent + Next), Is.EqualTo((AgentStep.Sent, (string?)null)));
            Assert.That(Read(Sent, true).Step, Is.EqualTo(AgentStep.Sent));
            Assert.That(Read(Sent + "\n[info] running task Deploy\n[error] [http client] communication error: 400 Bad Request").Step, Is.EqualTo(AgentStep.Sent), "erro de outra tarefa não conta");
        }

        [Test]
        public void Falha_no_envio_aparece_com_o_motivo()
        {
            Assert.That(Read(Offline), Is.EqualTo((AgentStep.Working, (string?)null)), "sem fim, ainda pode tentar");
            Assert.That(Read(Offline, true), Is.EqualTo((AgentStep.Failed, AgentLog.NoServer)));
            Assert.That(Read(Offline + Next), Is.EqualTo((AgentStep.Failed, AgentLog.NoServer)));
            Assert.That(Read(Sent + "\n[error] [http client] communication error: 413 Request Entity Too Large" + Next), Is.EqualTo((AgentStep.Failed, "communication error: 413 Request Entity Too Large")));
            Assert.That(Read(Sent + "\n[error] runtime error in GLPI::Agent::Task::Inventory::Win32::Printers module" + Next).Step, Is.EqualTo(AgentStep.Sent), "uma peça ilegível não impede o envio");
            Assert.That(Read("", true).Step, Is.EqualTo(AgentStep.Failed));
        }

        [Test]
        public void Novidade_atravessa_o_tubo_sem_perder_nada()
        {
            var n = AgentNews.Read(new AgentNews { Step = AgentStep.Working, Text = "Baixando\to GLPI\r\nAgent", Progress = .625 }.Write())!;
            Assert.That((n.Part, n.Step, n.Text, n.Progress), Is.EqualTo((AgentNews.Agent, AgentStep.Working, "Baixando o GLPI Agent", (double?).625)));
            Assert.That(AgentNews.Read(new AgentNews { Part = AgentNews.Winget, Step = AgentStep.Failed, Text = "x" }.Write())!.Progress, Is.Null);
            Assert.That(AgentNews.Read("qualquer coisa"), Is.Null);
        }

        [TestCase(7601, "Windows 7 Professional", false)]
        [TestCase(9600, "Windows 8.1 Pro", false)]
        [TestCase(17134, "Windows 10 Pro", false)]
        [TestCase(17763, "Windows 10 Pro", true)]
        [TestCase(26200, "Windows 10 Pro", true)]
        [TestCase(20348, "Windows Server 2022 Standard", false)]
        [TestCase(26100, "Windows Server 2025 Standard", true)]
        public void Winget_so_e_procurado_onde_funciona(int build, string edition, bool fits) =>
            Assert.That(Winget.Fits(new WindowsVersion { Build = build, Edition = edition }), Is.EqualTo(fits));

        [Test]
        public void Agente_recebe_os_parametros_da_Compuword() =>
            Assert.That(Winget.AgentOptions, Is.EqualTo("SERVER=\"https://app.compuword.com.br/front/inventory.php\" TAG=\"SuporteOS\" RUNNOW=1"));

        // ---------- downloads ----------

        private static readonly byte[] Data = Enumerable.Range(0, 300_000).Select(i => (byte)(i * 7)).ToArray();

        private static string Hash(byte[] b) { using var sha = System.Security.Cryptography.SHA256.Create(); return BitConverter.ToString(sha.ComputeHash(b)).Replace("-", ""); }

        [Test]
        public void Download_so_vale_se_o_arquivo_confere()
        {
            using var box = new Sandbox();
            using var s = new MiniServer((path, body) => (200, Data));
            var file = Path.Combine(box.Root, "a.msi");
            double last = 0;
            Task.Run(() => Web.Download(s.Url + "/a", file, Hash(Data), p => last = p ?? 0)).GetAwaiter().GetResult();
            Assert.That(File.ReadAllBytes(file), Is.EqualTo(Data));
            Assert.That(last, Is.EqualTo(1));
            Assert.That(async () => await Task.Run(() => Web.Download(s.Url + "/a", file, Hash(new byte[1]))), Throws.InstanceOf<InvalidDataException>());
            Assert.That(File.Exists(file), Is.False, "arquivo que não confere não fica no disco");
        }

        [Test]
        public void Download_cortado_no_meio_e_descartado()
        {
            using var box = new Sandbox();
            using var s = new MiniServer((path, body) => (200, Data)) { CutAfter = 1000 };
            var file = Path.Combine(box.Root, "a.msi");
            Assert.That(async () => await Task.Run(() => Web.Download(s.Url + "/a", file, Hash(Data))), Throws.Exception);
            Assert.That(File.Exists(file), Is.False);
        }

        // A TAG vem de regra editável no GLPI e entra em linha de comando elevada: nada de & " ou acento.
        [TestCase("oscliente", true)]
        [TestCase("os cliente", true)]
        [TestCase("Cliente_2.0-x64", true)]
        [TestCase("os&calc", false)]
        [TestCase("x\" RUNNOW=0 y=\"", false)]
        [TestCase(" espaco no comeco", false)]
        [TestCase("acentuação", false)]
        public void Tag_do_agente_so_aceita_caracteres_inofensivos(string tag, bool ok)
        {
            void Make() => _ = new SupportAgent(_ => { }, new WindowsVersion { Build = 19045 }, tag, addWinget: false);
            if (ok) Assert.That(Make, Throws.Nothing);
            else Assert.That(Make, Throws.ArgumentException);
        }
    }
}
