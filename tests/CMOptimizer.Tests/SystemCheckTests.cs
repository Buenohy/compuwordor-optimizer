using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    [TestFixture]
    public class SystemCheckTests
    {
        private const string Head = "\r\nDeployment Image Servicing and Management tool\r\nVersion: 10.0.26100.5074\r\n\r\nImage Version: 10.0.26200.9278\r\n\r\n";

        [TestCase("[==========================100.0%==========================] No component store corruption detected.\r\nThe operation completed successfully.", 0, Level.Ok)]
        [TestCase("[==========================100.0%==========================] The component store is repairable.\r\nThe operation completed successfully.", 0, Level.Attention)]
        [TestCase("The component store cannot be repaired.\r\nThe operation completed successfully.", 0, Level.Critical)]
        [TestCase("The component store is not repairable.\r\n", 0, Level.Critical)]
        [TestCase("Error: 14098\r\n\r\nThe component store has been corrupted.", 14098, Level.Attention)]
        [TestCase("Error: 740\r\n\r\nElevated permissions are required to run DISM.", 740, Level.Unknown)]
        [TestCase("", 0, Level.Unknown)]
        public void Resposta_do_DISM(string text, int code, Level expected) => Assert.That(SystemChecks.ReadDism(code, Head + text).Value, Is.EqualTo(expected));

        [TestCase("Verificação 100% concluída.\r\n\r\nA Proteção de Recursos do Windows não encontrou nenhuma violação de integridade.", Level.Ok)]
        [TestCase("Verification 100% complete.\r\n\r\nWindows Resource Protection did not find any integrity violations.", Level.Ok)]
        [TestCase("Se completó la comprobación de 100%.\r\n\r\nProtección de recursos de Windows no encontró ninguna infracción de integridad.", Level.Ok)]
        [TestCase("Verificação 100% concluída.\r\n\r\nA Proteção de Recursos do Windows encontrou violações de integridade. Para reparos online, os detalhes estão no log CBS.", Level.Attention)]
        [TestCase("Verification 100% complete.\r\n\r\nWindows Resource Protection found integrity violations.\r\nFor online repairs, details are included in the CBS log file.", Level.Attention)]
        [TestCase("Há um reparo do sistema pendente, cuja conclusão requer a reinicialização. Reinicie o Windows e execute sfc novamente.", Level.Attention)]
        [TestCase("A Proteção de Recursos do Windows não pôde executar a operação solicitada.", Level.Unknown)]
        [TestCase("Você deve ser um administrador que executa uma sessão de console para usar o utilitário sfc.", Level.Unknown)]
        public void Resposta_do_SFC_em_cada_idioma(string text, Level expected)
        {
            Assert.That(SystemChecks.ReadSfc(0, text, new List<string>()).Value, Is.EqualTo(expected));
            // Como chega de verdade: UTF-16 lido com zeros no meio.
            Assert.That(SystemChecks.ReadSfc(0, string.Concat(text.Select(c => c + "\0")), new List<string>()).Value, Is.EqualTo(expected));
        }

        [TestCase("No component store corruption detected.", 0, RepairVerdict.Healthy)]
        [TestCase("The component store is repairable.", 0, RepairVerdict.Repairable)]
        [TestCase("The component store cannot be repaired.", 0, RepairVerdict.Unrepairable)]
        [TestCase("Error: 14098\r\n\r\nThe component store has been corrupted.", 14098, RepairVerdict.Repairable)]
        [TestCase("", 0, RepairVerdict.Unknown)]
        public void Veredito_estruturado_do_DISM(string text, int code, RepairVerdict expected) =>
            Assert.That(SystemChecks.ReadDism(code, Head + text).VerdictValue, Is.EqualTo(expected));

        [TestCase("A Proteção de Recursos do Windows não encontrou nenhuma violação de integridade.", RepairVerdict.Healthy)]
        [TestCase("Windows Resource Protection found integrity violations.", RepairVerdict.Repairable)]
        [TestCase("Há um reparo do sistema pendente, cuja conclusão requer a reinicialização.", RepairVerdict.PendingReboot)]
        [TestCase("Você deve ser um administrador que executa uma sessão de console para usar o utilitário sfc.", RepairVerdict.Unknown)]
        public void Veredito_estruturado_do_SFC(string text, RepairVerdict expected) =>
            Assert.That(SystemChecks.ReadSfc(0, text, new List<string>()).VerdictValue, Is.EqualTo(expected));

        [TestCase("A Proteção de Recursos do Windows não encontrou nenhuma violação de integridade.", RepairVerdict.Healthy)]
        [TestCase("Windows Resource Protection did not find any integrity violations.", RepairVerdict.Healthy)]
        [TestCase("A Proteção de Recursos do Windows encontrou arquivos corrompidos e os reparou com êxito.", RepairVerdict.Repaired)]
        [TestCase("Windows Resource Protection found corrupt files and successfully repaired them.", RepairVerdict.Repaired)]
        [TestCase("A Proteção de Recursos do Windows encontrou arquivos corrompidos, mas não conseguiu corrigir alguns deles.", RepairVerdict.Unrepairable)]
        [TestCase("Windows Resource Protection found corrupt files but was unable to fix some of them.", RepairVerdict.Unrepairable)]
        [TestCase("Protección de recursos de Windows encontró archivos dañados y los reparó correctamente.", RepairVerdict.Repaired)]
        [TestCase("Há um reparo do sistema pendente, cuja conclusão requer a reinicialização.", RepairVerdict.PendingReboot)]
        [TestCase("A Proteção de Recursos do Windows não pôde executar a operação solicitada.", RepairVerdict.Unknown)]
        public void Veredito_do_scannow_em_cada_idioma(string line, RepairVerdict expected) =>
            Assert.That(RepairService.ReadScannow(line), Is.EqualTo(expected));

        [TestCase(0, RepairVerdict.Repaired)]
        [TestCase(3010, RepairVerdict.Repaired)]
        [TestCase(14098, RepairVerdict.Unrepairable)]
        [TestCase(87, RepairVerdict.Unknown)]
        [TestCase(740, RepairVerdict.Unknown)]
        public void Veredito_do_RestoreHealth_sai_do_codigo(int code, RepairVerdict expected) =>
            Assert.That(RepairService.ReadRestoreHealth(code), Is.EqualTo(expected));

        [Test]
        public void Verificacao_guarda_codigo_e_veredito_para_a_bancada()
        {
            var o = SystemChecks.ReadDism(0, Head + "The component store is repairable.");
            Assert.That(o.VerdictValue, Is.EqualTo(RepairVerdict.Repairable));
            Assert.That(CheckOutcome.Of(Level.Ok, "x").VerdictValue, Is.EqualTo(RepairVerdict.Unknown), "sem veredito explícito fica Unknown");
        }

        [Test]
        public void Registro_do_SFC_diz_quais_arquivos()
        {
            const string log =
                "2026-12-22 23:01:00, Info                  CSI    00000311 [SR] Verifying 100 components\r\n" +
                "2026-12-22 23:01:02, Info                  CSI    00000322 [SR] Cannot repair member file [l:10]'opencl.dll' of microsoft-windows-RemoteFX-clientVM, version 10.0.26100.1, arch amd64, nonSxS, pkt {l:8 b:31bf3856ad364e35} in the store, hash mismatch\r\n" +
                "2026-12-22 23:01:03, Info                  CSI    00000323 [SR] Cannot repair member file [l:24{12}]\"settings.ini\" of Microsoft-Windows-Sidebar, Version = 6.0.6001, hash mismatch\r\n" +
                "2026-12-22 23:01:04, Info                  CSI    00000324 [SR] Cannot repair member file [l:10]'OPENCL.dll' of microsoft-windows-RemoteFX-clientVM, hash mismatch\r\n" +
                "2026-12-22 23:01:05, Info                  CBS    Session: 31123 [l:9]'outro.dll' sem relação com o SFC\r\n" +
                "2026-12-22 23:01:09, Info                  CSI    00000330 [SR] Verify complete\r\n";
            var files = SystemChecks.DamagedFiles(log);
            Assert.That(files, Is.EqualTo(new[] { "opencl.dll", "settings.ini" }));
            var o = SystemChecks.ReadSfc(0, "Verification 100% complete.\r\nWindows Resource Protection found integrity violations.", files);
            Assert.That(o.Value, Is.EqualTo(Level.Attention));
            Assert.That(o.Text, Is.EqualTo("2 arquivos do Windows diferentes do original: opencl.dll, settings.ini"));
        }

        [Test]
        public void Resposta_geral_so_diz_nao_quando_tudo_foi_verificado()
        {
            CheckOutcome R(Level l) => CheckOutcome.Of(l, "x");
            Assert.That(SystemCheckRunner.Verdict(new List<CheckOutcome?> { null, null, null }).Level, Is.EqualTo(Level.Unknown));
            var part = SystemCheckRunner.Verdict(new List<CheckOutcome?> { R(Level.Ok), null, R(Level.Unknown) });
            Assert.That(part.Level, Is.EqualTo(Level.Unknown));
            Assert.That(part.Text, Does.StartWith("Nenhum dano até aqui. Faltam 2"));
            Assert.That(SystemCheckRunner.Verdict(new List<CheckOutcome?> { R(Level.Ok), R(Level.Ok), R(Level.Ok) }).Text, Does.StartWith("Não."));
            var bad = SystemCheckRunner.Verdict(new List<CheckOutcome?> { R(Level.Attention), R(Level.Critical), R(Level.Ok) });
            Assert.That(bad.Level, Is.EqualTo(Level.Critical));
            Assert.That(bad.Text, Does.StartWith("Sim."));
        }

        [Test]
        public void Saida_mostrada_nao_tem_porcentagens()
        {
            var t = SystemChecks.Tidy("Iniciando.\r\n\r\n\r\nVerificação 1% concluída.\rVerificação 2% concluída.\r\n\r\nTudo certo.\r\n\r\n");
            Assert.That(t, Is.EqualTo("Iniciando.\r\n\r\nTudo certo."));
            Assert.That(SystemChecks.Tidy("Linha 1\r\nLinha 2\r\n\r\nLinha 3\r\n"), Is.EqualTo("Linha 1\r\nLinha 2\r\n\r\nLinha 3"), "linhas seguidas continuam juntas");
        }

        [Test]
        public void Nenhuma_verificacao_usa_modo_que_conserta()
        {
            foreach (var c in SystemChecks.All)
                foreach (var word in new[] { "restorehealth", "scannow", "startcomponentcleanup", "resetbase", "scanfile" })
                    Assert.That(c.Command.ToLowerInvariant(), Does.Not.Contain(word), c.Title);
        }

        [Test]
        public void Resultado_fica_guardado_e_some_depois_do_reparo()
        {
            using var box = new Sandbox();
            var file = Path.Combine(box.Root, "v.json");
            var r = new SystemCheckRunner(file);
            var fake = new SystemCheck { Id = "sfc", Command = "x", Run = (report, _) => { report(0.5, null); report(null, "linha"); return System.Threading.Tasks.Task.FromResult(CheckOutcome.Of(Level.Ok, "ok")); } };
            r.Run(new[] { fake }).GetAwaiter().GetResult();
            Assert.That(new SystemCheckRunner(file).Last("sfc")!.Value, Is.EqualTo(Level.Ok));
            Assert.That(new SystemCheckRunner(file).Last("sfc")!.Date, Is.GreaterThan(DateTime.Now.AddMinutes(-1)));
            r.Forget();
            Assert.That(new SystemCheckRunner(file).Last("sfc"), Is.Null);
        }
    }
}
