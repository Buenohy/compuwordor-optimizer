using System;
using System.Collections.Generic;
using System.Linq;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    [TestFixture]
    public class BenchFieldsTests
    {
        private static object? V(List<KeyValuePair<string, object?>> values, string key) =>
            values.Single(p => p.Key == key).Value;

        [Test]
        public void Sao_24_campos_no_contrato_da_arquitetura()
        {
            var values = BenchFields.For(BenchSample.Report(BenchReport.PhaseIn), BenchSample.Report(BenchReport.PhaseOut));
            Assert.That(values, Has.Count.EqualTo(24));
            Assert.That(values.Select(p => p.Key), Is.Unique);
            foreach (var pair in new[] { "cpu_temp_ocioso", "cpu_temp_max", "cpu_clock_sustentado_pct", "gpu_temp_max",
                "disco_temp_max", "disco_leitura_mbs", "disco_estado", "dism_resultado", "sfc_resultado", "veredito", "bancada_data" })
                Assert.That(values.Select(p => p.Key), Contains.Item(pair + "_entrada").And.Contain(pair + "_saida"));
            Assert.That(V(values, "bancada_tecnico"), Is.EqualTo("Bueno Gabriel"));
            Assert.That((string)V(values, "bancada_obs")!, Does.Contain("Entrada:").And.Contain("Saída:"));
        }

        [Test]
        public void Fase_que_nao_rodou_vai_nula_para_limpar_o_que_sobrou_no_bloco()
        {
            var values = BenchFields.For(BenchSample.Report(BenchReport.PhaseIn), null);
            Assert.That(V(values, "cpu_temp_max_entrada"), Is.EqualTo(96.5));
            Assert.That(V(values, "cpu_temp_max_saida"), Is.Null);
            Assert.That(V(values, "veredito_saida"), Is.Null);
            Assert.That(V(values, "bancada_tecnico"), Is.EqualTo("Bueno Gabriel"), "sem saída, o técnico vem da entrada");
        }

        [Test]
        public void Pior_disco_decide_os_campos_de_disco()
        {
            var report = BenchSample.Report(BenchReport.PhaseIn, r => r.Disks.Add(new BenchDisk
            {
                Model = "WD BLUE",
                Serial = "S2",
                Kind = "hdd",
                MaxTemp = 55,
                ReadMBs = 80,
                SelfTest = "ok",
                Smart = new BenchSmart { Verdict = "falhando", Pending = 5 }
            }));
            var values = BenchFields.For(report, null);
            Assert.That(V(values, "disco_estado_entrada"), Is.EqualTo("Falhando"), "o SSD saudável não esconde o HD com setores pendentes");
            Assert.That(V(values, "disco_leitura_mbs_entrada"), Is.EqualTo(80d));
            Assert.That(V(values, "disco_temp_max_entrada"), Is.EqualTo(55d));
        }

        [Test]
        public void Estado_do_disco_separa_ok_atencao_e_falhando()
        {
            var limits = new BenchLimits();
            Assert.That(BenchFields.Health(new BenchDisk { Smart = new BenchSmart() }, limits), Is.EqualTo("OK"));
            Assert.That(BenchFields.Health(new BenchDisk { Smart = new BenchSmart { Crc = 3 } }, limits), Is.EqualTo("Atenção"));
            Assert.That(BenchFields.Health(new BenchDisk { Smart = new BenchSmart { Reallocated = 7 } }, limits), Is.EqualTo("Atenção"));
            Assert.That(BenchFields.Health(new BenchDisk { Smart = new BenchSmart { Reallocated = 50 } }, limits), Is.EqualTo("Falhando"));
            Assert.That(BenchFields.Health(new BenchDisk { SelfTest = "falhou", Smart = new BenchSmart() }, limits), Is.EqualTo("Falhando"));
            Assert.That(BenchFields.Health(new BenchDisk { SurfaceUnreadable = 1, Smart = new BenchSmart() }, limits), Is.EqualTo("Falhando"));
        }

        [Test]
        public void Rotulos_de_dism_sfc_e_veredito_sao_os_das_listas_do_glpi()
        {
            var values = BenchFields.For(BenchSample.Report(BenchReport.PhaseIn), null);
            Assert.That(V(values, "dism_resultado_entrada"), Is.EqualTo("Reparável"));
            Assert.That(V(values, "sfc_resultado_entrada"), Is.EqualTo("Sem violações"));
            Assert.That(V(values, "veredito_entrada"), Is.EqualTo("Atenção"), "DISM reparável e tela azul chamam atenção");
            Assert.That(BenchFields.SfcLabel("irreparavel"), Is.EqualTo("Não conseguiu"));
            Assert.That(BenchFields.DismLabel("nao_rodou"), Is.EqualTo("Não rodou"));
        }

        [Test]
        public void Data_vai_no_formato_que_o_glpi_grava()
        {
            var expected = DateTimeOffset.Parse("2026-12-27T10:30:00-03:00").ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
            var values = BenchFields.For(BenchSample.Report(BenchReport.PhaseIn), null);
            Assert.That(V(values, "bancada_data_entrada"), Is.EqualTo(expected));
            Assert.That(BenchFields.GlpiDate("isso não é data"), Is.Null);
        }
    }
}
