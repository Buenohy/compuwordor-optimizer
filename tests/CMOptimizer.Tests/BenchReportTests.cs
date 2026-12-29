using System;
using System.Linq;
using CMOptimizer.Core;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    [TestFixture]
    public class BenchReportTests
    {
        private static BenchReport Healthy() => new()
        {
            AppVersion = "2.1.0",
            Phase = BenchReport.PhaseIn,
            CreatedAt = "2026-12-28T10:30:00-03:00",
            Technician = "gabriel",
            TechnicianGlpiId = 42,
            Ticket = "14181",
            Computer = new BenchComputer { Serial = "ABC123", Uuid = "11111111-2222-3333-4444-555555555555", Name = "RECEPCAO-01", Windows = "Windows 11 Pro 25H2" },
            Cpu = new BenchCpu { Model = "i5-9400", IdleTemp = 40, MaxTemp = 71, ReturnTemp = 48, SustainedClockPct = 97, DurationS = 600 },
            Disks =
            {
                new BenchDisk { Model = "SSD Bom", Serial = "S1", Kind = "nvme", Hours = 900, ReadMBs = 2900, WriteMBs = 1100, SelfTest = "ok", Smart = new BenchSmart { Verdict = "ok", LifeUsedPct = 3 } }
            },
            Windows = new BenchWindows { Dism = BenchReport.Token(RepairVerdict.Healthy), Sfc = BenchReport.Token(RepairVerdict.Healthy) }
        };

        [Test]
        public void Json_vai_e_volta_com_os_nomes_do_contrato()
        {
            var report = Healthy();
            report.Disks[0].SurfaceUnreadable = 0;
            report.Evaluate(new BenchLimits());
            var json = Json.Write(report);
            foreach (var key in new[] { "\"origem\"", "\"versao_app\"", "\"fase\"", "\"criado_em\"", "\"tecnico_glpi_id\"", "\"computador\"", "\"discos\"", "\"selftest_curto\"", "\"veredito\"", "\"resultado\"" })
                Assert.That(json, Does.Contain(key));
            Assert.That(json, Does.Not.Contain("\"gpu\""), "sem placa dedicada o campo não aparece");

            var back = Json.Read<BenchReport>(json)!;
            Assert.That(back.AppVersion, Is.EqualTo("2.1.0"));
            Assert.That(back.TechnicianGlpiId, Is.EqualTo(42));
            Assert.That(back.Computer.Serial, Is.EqualTo("ABC123"));
            Assert.That(back.Disks.Single().ReadMBs, Is.EqualTo(2900));
            Assert.That(back.Verdict.Result, Is.EqualTo("aprovado"));
        }

        [Test]
        public void Veredito_aprovado_quando_nada_chama_atencao()
        {
            var report = Healthy();
            report.Evaluate(new BenchLimits());
            Assert.That(report.Verdict.Result, Is.EqualTo("aprovado"));
            Assert.That(report.Verdict.Reasons, Is.Empty);
        }

        [Test]
        public void Veredito_reprova_quando_o_proprio_firmware_reprovou_o_smart()
        {
            // Disco FAILED no status geral, com os contadores que acompanhamos zerados: ainda reprova.
            var report = Healthy();
            report.Disks[0].Smart.Verdict = "reprovado";
            report.Evaluate(new BenchLimits());
            Assert.That(report.Verdict.Result, Is.EqualTo("reprovado"));
            Assert.That(report.Verdict.Reasons.Any(m => m.Contains("firmware")), Is.True);
        }

        [Test]
        public void Veredito_atencao_com_calor_throttling_e_crc()
        {
            var report = Healthy();
            report.Cpu.MaxTemp = 96.5;
            report.Cpu.SustainedClockPct = 71;
            report.Disks[0].Smart.Crc = 12;
            report.Evaluate(new BenchLimits());
            Assert.That(report.Verdict.Result, Is.EqualTo("atencao"));
            Assert.That(report.Verdict.Reasons, Has.Count.EqualTo(3));
            Assert.That(report.Verdict.Reasons[0], Does.Contain("°C"));
            Assert.That(report.Verdict.Reasons.Any(m => m.Contains("CRC")), Is.True);
        }

        [Test]
        public void Veredito_reprovado_por_setor_pendente_e_por_dism_irreparavel()
        {
            var report = Healthy();
            report.Disks[0].Smart.Pending = 1;
            report.Evaluate(new BenchLimits());
            Assert.That(report.Verdict.Result, Is.EqualTo("reprovado"));
            Assert.That(report.Verdict.Reasons.Single(), Does.Contain("backup"));

            var other = Healthy();
            other.Windows.Dism = BenchReport.Token(RepairVerdict.Unrepairable);
            other.Evaluate(new BenchLimits());
            Assert.That(other.Verdict.Result, Is.EqualTo("reprovado"));
        }

        [Test]
        public void Estresse_abortado_por_calor_reprova()
        {
            var report = Healthy();
            report.Cpu.Aborted = true;
            report.Cpu.AbortReason = "A CPU chegou a 99 °C (limite de segurança: 95 °C).";
            report.Evaluate(new BenchLimits());
            Assert.That(report.Verdict.Result, Is.EqualTo("reprovado"));
            Assert.That(report.Verdict.Reasons.Single(), Does.Contain("99 °C"));
        }

        [Test]
        public void Cada_resultado_de_ferramenta_tem_seu_valor_no_contrato()
        {
            Assert.That(BenchReport.Token(RepairVerdict.Healthy), Is.EqualTo("integro"));
            Assert.That(BenchReport.Token(RepairVerdict.Repairable), Is.EqualTo("reparavel"));
            Assert.That(BenchReport.Token(RepairVerdict.Repaired), Is.EqualTo("reparado"));
            Assert.That(BenchReport.Token(RepairVerdict.Unrepairable), Is.EqualTo("irreparavel"));
            Assert.That(BenchReport.Token(RepairVerdict.PendingReboot), Is.EqualTo("reinicio_pendente"));
            Assert.That(BenchReport.Token(RepairVerdict.NotRun), Is.EqualTo("nao_rodou"));
            Assert.That(BenchReport.Token(RepairVerdict.Unknown), Is.EqualTo("desconhecido"));
        }
    }
}
