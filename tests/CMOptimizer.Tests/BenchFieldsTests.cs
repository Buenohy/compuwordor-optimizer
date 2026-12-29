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
        public void Sao_30_campos_no_contrato_da_arquitetura()
        {
            var values = BenchFields.For(BenchSample.Report(BenchReport.PhaseIn), BenchSample.Report(BenchReport.PhaseOut));
            Assert.That(values, Has.Count.EqualTo(30));
            Assert.That(values.Select(p => p.Key), Is.Unique);
            foreach (var pair in new[] { "cputemperaturaociosa", "cputemperaturamaxima", "cpuclocksustentadopct", "gputemperaturamaxima",
                "discotemperaturamaxima", "discoleiturambs", "discoestado", "dismresultado", "sfcresultado", "veredito", "bancadadata" })
                Assert.That(values.Select(p => p.Key), Contains.Item(pair + "entradafield").And.Contain(pair + "saidafield"));
            Assert.That(V(values, "bancadatecnicofield"), Is.EqualTo("Bueno Gabriel"));
            Assert.That((string)V(values, "bancadaobservacoefield")!, Does.Contain("Entrada:").And.Contain("Saída:"));
            foreach (var single in new[] { "bancadabateriadesgastefield", "bancadabateriaciclofield", "bancadanotebookchecklistfield",
                "bancadaportafield", "bancadabitlockerfield", "bancadabackupfield" })
                Assert.That(values.Select(p => p.Key), Contains.Item(single), "os únicos da parte 2 sempre vão (nulos limpam)");
        }

        [Test]
        public void Extras_preenchem_os_campos_da_parte_2_e_sem_eles_vai_nulo()
        {
            var extras = new BenchExtras
            {
                BatteryWearPct = 23.5,
                BatteryCycles = 210,
                NotebookText = "Tela: OK — com risco no canto",
                Ports = "USB 6/6 · jacks OK",
                BitLocker = "C: ativo (XTS-AES-128, TPM)",
                Backup = @"\\fs\backup\bancada\os_14181.vhdx (120 GB) em 28/12"
            };
            var with = BenchFields.For(BenchSample.Report(BenchReport.PhaseIn), null, extras);
            Assert.That(V(with, "bancadabateriadesgastefield"), Is.EqualTo(23.5));
            Assert.That(V(with, "bancadabateriaciclofield"), Is.EqualTo(210));
            Assert.That(V(with, "bancadanotebookchecklistfield"), Is.EqualTo("Tela: OK — com risco no canto"));
            Assert.That(V(with, "bancadaportafield"), Is.EqualTo("USB 6/6 · jacks OK"));
            Assert.That(V(with, "bancadabitlockerfield"), Is.EqualTo("C: ativo (XTS-AES-128, TPM)"));
            Assert.That((string)V(with, "bancadabackupfield")!, Does.Contain("os_14181.vhdx"));

            var without = BenchFields.For(BenchSample.Report(BenchReport.PhaseIn), null);
            Assert.That(V(without, "bancadabateriadesgastefield"), Is.Null, "sem extra, o campo vai nulo para limpar o anterior");
            Assert.That(V(without, "bancadabitlockerfield"), Is.Null);
        }

        [Test]
        public void Fase_que_nao_rodou_vai_nula_para_limpar_o_que_sobrou_no_bloco()
        {
            var values = BenchFields.For(BenchSample.Report(BenchReport.PhaseIn), null);
            Assert.That(V(values, "cputemperaturamaximaentradafield"), Is.EqualTo(96.5));
            Assert.That(V(values, "cputemperaturamaximasaidafield"), Is.Null);
            Assert.That(V(values, "vereditosaidafield"), Is.Null);
            Assert.That(V(values, "bancadatecnicofield"), Is.EqualTo("Bueno Gabriel"), "sem saída, o técnico vem da entrada");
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
            Assert.That(V(values, "discoestadoentradafield"), Is.EqualTo("Falhando"), "o SSD saudável não esconde o HD com setores pendentes");
            Assert.That(V(values, "discoleiturambsentradafield"), Is.EqualTo(80d));
            Assert.That(V(values, "discotemperaturamaximaentradafield"), Is.EqualTo(55d));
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
            Assert.That(BenchFields.Health(new BenchDisk { Smart = new BenchSmart { Verdict = "reprovado" } }, limits),
                Is.EqualTo("Falhando"), "firmware que reprova o SMART nunca pode sair OK, mesmo com contadores zerados");
            Assert.That(BenchFields.Health(new BenchDisk { SurfaceUnreadable = 1, Smart = new BenchSmart() }, limits), Is.EqualTo("Falhando"));
        }

        [Test]
        public void Rotulos_de_dism_sfc_e_veredito_sao_os_das_listas_do_glpi()
        {
            var values = BenchFields.For(BenchSample.Report(BenchReport.PhaseIn), null);
            Assert.That(V(values, "dismresultadoentradafield"), Is.EqualTo("Reparável"));
            Assert.That(V(values, "sfcresultadoentradafield"), Is.EqualTo("Sem violações"));
            Assert.That(V(values, "vereditoentradafield"), Is.EqualTo("Atenção"), "DISM reparável e tela azul chamam atenção");
            Assert.That(BenchFields.SfcLabel("irreparavel"), Is.EqualTo("Não conseguiu"));
            Assert.That(BenchFields.DismLabel("nao_rodou"), Is.EqualTo("Não rodou"));
        }

        [Test]
        public void Data_vai_no_formato_que_o_glpi_grava()
        {
            var expected = DateTimeOffset.Parse("2026-12-27T10:30:00-03:00").ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
            var values = BenchFields.For(BenchSample.Report(BenchReport.PhaseIn), null);
            Assert.That(V(values, "bancadadataentradafield"), Is.EqualTo(expected));
            Assert.That(BenchFields.GlpiDate("isso não é data"), Is.Null);
        }
    }
}
