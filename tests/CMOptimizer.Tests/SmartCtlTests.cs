using System.IO;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    [TestFixture]
    public class SmartCtlTests
    {
        /// <summary>JSON legível nos testes: aspas simples viram aspas de verdade.</summary>
        private static string J(string json) => json.Replace('\'', '"');

        [Test]
        public void Nvme_saudavel_sai_com_vida_e_horas()
        {
            var d = SmartCtl.Parse(J(@"{
                'device':{'protocol':'NVMe'},'model_name':'Kingston NV2 500GB','serial_number':'ABC123',
                'smart_status':{'passed':true},'power_on_time':{'hours':100},'temperature':{'current':36},
                'nvme_smart_health_information_log':{'critical_warning':0,'percentage_used':3,'media_errors':0}}"));

            Assert.That(d, Is.Not.Null);
            Assert.That(d!.Kind, Is.EqualTo("NVMe"));
            Assert.That(d.Model, Is.EqualTo("Kingston NV2 500GB"));
            Assert.That(d.Serial, Is.EqualTo("ABC123"));
            Assert.That(d.Hours, Is.EqualTo(100));
            Assert.That(d.Temp, Is.EqualTo(36));
            Assert.That(d.Smart.Verdict, Is.EqualTo("aprovado"));
            Assert.That(d.Smart.LifeUsedPct, Is.EqualTo(3));
            Assert.That(d.Smart.Uncorrectable, Is.EqualTo(0));
            Assert.That(d.SelfTest, Is.EqualTo("desconhecido"), "sem registro de self-test no JSON");
        }

        [Test]
        public void Hd_sata_com_defeito_traz_os_contadores()
        {
            var d = SmartCtl.Parse(J(@"{
                'device':{'protocol':'ATA'},'model_name':'WDC WD10EZEX','serial_number':'WD-X','rotation_rate':7200,
                'smart_status':{'passed':false},
                'ata_smart_attributes':{'table':[
                    {'id':5,'value':100,'raw':{'value':8}},
                    {'id':9,'value':90,'raw':{'value':12345}},
                    {'id':194,'value':110,'raw':{'value':38}},
                    {'id':197,'value':100,'raw':{'value':2}},
                    {'id':198,'value':100,'raw':{'value':1}},
                    {'id':199,'value':200,'raw':{'value':3}}]}}"));

            Assert.That(d, Is.Not.Null);
            Assert.That(d!.Kind, Is.EqualTo("HD"), "7200 rpm gira: é HD");
            Assert.That(d.Smart.Verdict, Is.EqualTo("reprovado"));
            Assert.That(d.Smart.Reallocated, Is.EqualTo(8));
            Assert.That(d.Smart.Pending, Is.EqualTo(2));
            Assert.That(d.Smart.Uncorrectable, Is.EqualTo(1));
            Assert.That(d.Smart.Crc, Is.EqualTo(3));
            Assert.That(d.Hours, Is.EqualTo(12345), "sem power_on_time, vale o atributo 9");
            Assert.That(d.Temp, Is.EqualTo(38), "o byte baixo do atributo 194 é a temperatura");
        }

        [Test]
        public void Ssd_sata_diz_a_vida_usada_pelo_atributo()
        {
            var d = SmartCtl.Parse(J(@"{
                'device':{'protocol':'ATA'},'model_name':'SSD Teste','rotation_rate':0,'smart_status':{'passed':true},
                'ata_smart_attributes':{'table':[{'id':231,'value':97,'raw':{'value':0}}]}}"));

            Assert.That(d!.Kind, Is.EqualTo("SSD"));
            Assert.That(d.Smart.LifeUsedPct, Is.EqualTo(3), "97% de vida restante = 3% usada");
        }

        [Test]
        public void Selftest_nas_duas_linguagens_do_smartctl()
        {
            string Base(string extra) => J(@"{'device':{'protocol':'ATA'},'model_name':'X'," + extra + "}");
            Assert.That(SmartCtl.Parse(Base(@"'ata_smart_data':{'self_test':{'status':{'remaining_percent':40}}}"))!.SelfTest,
                Is.EqualTo("andamento"));
            Assert.That(SmartCtl.Parse(Base(@"'ata_smart_data':{'self_test':{'status':{'passed':true}}}"))!.SelfTest,
                Is.EqualTo("ok"));
            Assert.That(SmartCtl.Parse(Base(@"'ata_smart_data':{'self_test':{'status':{'passed':false}}}"))!.SelfTest,
                Is.EqualTo("falhou"));

            string Nvme(string extra) => J(@"{'device':{'protocol':'NVMe'},'model_name':'X'," + extra + "}");
            Assert.That(SmartCtl.Parse(Nvme(@"'nvme_self_test_log':{'current_self_test_operation':{'value':1}}"))!.SelfTest,
                Is.EqualTo("andamento"));
            Assert.That(SmartCtl.Parse(Nvme(@"'nvme_self_test_log':{'current_self_test_operation':{'value':0},'table':[{'self_test_result':{'value':0}}]}"))!.SelfTest,
                Is.EqualTo("ok"));
            Assert.That(SmartCtl.Parse(Nvme(@"'nvme_self_test_log':{'current_self_test_operation':{'value':0},'table':[{'self_test_result':{'value':5}}]}"))!.SelfTest,
                Is.EqualTo("falhou"));
            Assert.That(SmartCtl.Parse(Nvme(@"'nvme_self_test_log':{'current_self_test_operation':{'value':0},'table':[{'self_test_result':{'value':1}}]}"))!.SelfTest,
                Is.EqualTo("nao_rodou"), "teste interrompido não é falha do disco");
        }

        [Test]
        public void Resposta_ilegivel_ou_sem_disco_vira_nulo()
        {
            Assert.That(SmartCtl.Parse(""), Is.Null);
            Assert.That(SmartCtl.Parse("{ isto não é json"), Is.Null);
            Assert.That(SmartCtl.Parse(J(@"{'smartctl':{'exit_status':2}}")), Is.Null, "sem device nem modelo não há o que aproveitar");
        }

        [Test]
        public void Dispositivo_do_windows_e_o_pd()
        {
            Assert.That(SmartCtl.Device(0), Is.EqualTo("/dev/pd0"));
            Assert.That(SmartCtl.Device(3), Is.EqualTo("/dev/pd3"));
        }
    }

    [TestFixture]
    public class BenchToolsTests
    {
        [Test]
        public void Acha_na_pasta_e_na_subpasta()
        {
            using var box = new Sandbox();
            var direct = box.Text("smartctl.exe", "x");
            Assert.That(BenchTools.Find(box.Root, "smartctl.exe"), Is.EqualTo(direct));

            var inside = box.Text(Path.Combine("memtest", "memtest_vulkan.exe"), "x");
            Assert.That(BenchTools.Find(box.Root, "memtest_vulkan.exe"), Is.EqualTo(inside));
        }

        [Test]
        public void Ferramenta_ausente_ou_pasta_inexistente_vira_nulo()
        {
            using var box = new Sandbox();
            Assert.That(BenchTools.Find(box.Root, "nada.exe"), Is.Null);
            Assert.That(BenchTools.Find(Path.Combine(box.Root, "nao-existe"), "smartctl.exe"), Is.Null);
            Assert.That(BenchTools.Find("", "smartctl.exe"), Is.Null);
        }
    }
}
