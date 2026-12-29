using System;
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
        public void Inicios_e_paradas_saem_do_atributo_4_ou_caem_no_12()
        {
            string Sata(string table) => J(@"{'device':{'protocol':'ATA'},'model_name':'X','ata_smart_attributes':{'table':[" + table + "]}}");
            Assert.That(SmartCtl.Parse(Sata(@"{'id':4,'value':98,'raw':{'value':3482}},{'id':12,'value':99,'raw':{'value':812}}"))!.StartStop,
                Is.EqualTo(3482), "com o atributo 4 preenchido, é ele que vale");
            Assert.That(SmartCtl.Parse(Sata(@"{'id':12,'value':99,'raw':{'value':812}}"))!.StartStop,
                Is.EqualTo(812), "sem o 4, valem os ciclos de energia do 12");
            Assert.That(SmartCtl.Parse(Sata(@"{'id':4,'value':100,'raw':{'value':0}},{'id':12,'value':99,'raw':{'value':812}}"))!.StartStop,
                Is.EqualTo(812), "atributo 4 zerado não conta");
            Assert.That(SmartCtl.Parse(Sata(@"{'id':4,'value':100,'raw':{'value':999999999999}},{'id':12,'value':99,'raw':{'value':812}}"))!.StartStop,
                Is.EqualTo(812), "atributo 4 com lixo de firmware não anula o 12 bom");
            Assert.That(SmartCtl.Parse(Sata(@"{'id':9,'value':90,'raw':{'value':12345}}"))!.StartStop,
                Is.Null, "sem o 4 e sem o 12, fica sem o dado");
        }

        [Test]
        public void Gravacao_total_respeita_a_unidade_que_o_nome_do_atributo_241_declara()
        {
            string Sata(string attr) => J(@"{'device':{'protocol':'ATA'},'model_name':'X','ata_smart_attributes':{'table':[" + attr + "]}}");
            Assert.That(SmartCtl.Parse(Sata(@"{'id':241,'name':'Total_LBAs_Written','value':99,'raw':{'value':1000}}"))!.WrittenBytes,
                Is.EqualTo(1000L * 512), "sem pista no nome, vale o clássico: setores de 512");
            Assert.That(SmartCtl.Parse(Sata(@"{'id':241,'name':'Total_Writes_GiB','value':99,'raw':{'value':1000}}"))!.WrittenBytes,
                Is.EqualTo(1000L << 30), "SandForce/Kingston contam em GiB — 512 subestimaria 2 milhões de vezes");
            Assert.That(SmartCtl.Parse(Sata(@"{'id':241,'name':'Host_Writes_32MiB','value':99,'raw':{'value':1000}}"))!.WrittenBytes,
                Is.EqualTo(1000L * (32L << 20)), "Intel conta em blocos de 32 MiB");
        }

        [Test]
        public void Inicios_e_paradas_do_nvme_vem_do_power_cycles()
        {
            var d = SmartCtl.Parse(J(@"{
                'device':{'protocol':'NVMe'},'model_name':'X',
                'nvme_smart_health_information_log':{'critical_warning':0,'percentage_used':3,'power_cycles':812}}"));
            Assert.That(d!.StartStop, Is.EqualTo(812));
        }

        [Test]
        public void Inicios_e_paradas_fora_da_faixa_viram_nulo()
        {
            string Sata(long raw) => J(@"{'device':{'protocol':'ATA'},'model_name':'X','ata_smart_attributes':{'table':[{'id':4,'value':100,'raw':{'value':" + raw + @"}}]}}");
            Assert.That(SmartCtl.Parse(Sata(0))!.StartStop, Is.Null, "contador zerado não diz nada");
            Assert.That(SmartCtl.Parse(Sata(100_000_001))!.StartStop, Is.Null, "acima de 100 milhões é lixo de firmware");
            Assert.That(SmartCtl.Parse(Sata(100_000_000))!.StartStop, Is.EqualTo(100_000_000), "o teto ainda é aceito");
            Assert.That(SmartCtl.Parse(J(@"{'device':{'protocol':'NVMe'},'model_name':'X','nvme_smart_health_information_log':{'power_cycles':0}}"))!.StartStop,
                Is.Null, "a sanidade vale igual para o NVMe");
        }

        [Test]
        public void Tabela_completa_sata_alinha_as_colunas_e_marca_quem_falhou()
        {
            var d = SmartCtl.Parse(J(@"{
                'device':{'protocol':'ATA'},'model_name':'X',
                'ata_smart_attributes':{'table':[
                    {'id':5,'name':'Reallocated_Sector_Ct','value':100,'worst':100,'thresh':36,'when_failed':'','raw':{'value':0,'string':'0'}},
                    {'id':1,'name':'Raw_Read_Error_Rate','value':1,'worst':1,'thresh':51,'when_failed':'now','raw':{'value':77}},
                    {'id':10,'value':30,'worst':30,'thresh':97,'raw':{'value':12}}]}}"));
            var lines = SmartCtl.FullTable(d!).TrimEnd('\r', '\n').Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);

            Assert.That(lines[0], Is.EqualTo("ID  Atributo" + new string(' ', 24) + "Valor  Pior  Limite  Estado  Bruto"));
            Assert.That(lines[1], Is.EqualTo("  5 " + "Reallocated Sector Ct".PadRight(30) + "    100   100      36  ok      0"),
                "nome com espaço no lugar do _, colunas alinhadas e o bruto formatado do smartctl");
            Assert.That(lines[2], Is.EqualTo("  1 " + "Raw Read Error Rate".PadRight(30) + "      1     1      51  FALHOU AGORA  77"),
                "when_failed=now grita na hora; sem raw.string, vale o raw.value");
            Assert.That(lines[3], Is.EqualTo(" 10 " + "Atributo 10".PadRight(30) + "     30    30      97  FALHOU AGORA  12"),
                "valor normalizado no piso falha mesmo sem when_failed; sem nome, vale o número");
            Assert.That(lines.Length, Is.EqualTo(4), "cabeçalho + um atributo por linha");
        }

        [Test]
        public void Tabela_completa_nvme_e_a_pagina_de_saude_em_portugues()
        {
            var d = SmartCtl.Parse(J(@"{
                'device':{'protocol':'NVMe'},'model_name':'X','power_on_time':{'hours':1234},
                'nvme_smart_health_information_log':{'critical_warning':0,'temperature':36,'available_spare':100,
                'available_spare_threshold':10,'percentage_used':3,'data_units_read':9000000,'data_units_written':2000000,
                'host_read_commands':123456789,'host_write_commands':98765432,'controller_busy_time':741,
                'unsafe_shutdowns':7,'media_errors':0,'num_err_log_entries':2,'power_cycles':812}}"));
            var expected = new[]
            {
                "Avisos críticos: 0",
                "Temperatura: 36 °C",
                "Reserva disponível: 100% (limite 10%)",
                "Vida usada: 3%",
                "Total lido: 4,19 TB",
                "Total gravado: 954 GB",
                "Comandos de leitura: 123.456.789",
                "Comandos de escrita: 98.765.432",
                "Tempo ocupado: 741 min",
                "Desligamentos inseguros: 7",
                "Erros de mídia: 0",
                "Entradas no log de erros: 2",
                "Ciclos de energia: 812",
                "Horas ligado: 1.234"
            };
            Assert.That(SmartCtl.FullTable(d!).TrimEnd('\r', '\n').Split(new[] { "\r\n", "\n" }, StringSplitOptions.None),
                Is.EqualTo(expected), "data_units × 512.000 viram bytes legíveis");
        }

        [Test]
        public void Tabela_completa_sem_dado_nenhum_fica_vazia()
        {
            Assert.That(SmartCtl.FullTable(new SmartData()), Is.Empty);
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
