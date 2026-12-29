using System;
using System.IO;
using CMOptimizer.Core;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    public class BenchCleanupTests
    {
        [Test]
        public void Raiz_de_drive_nunca_e_kit_copiado() =>
            Assert.That(BenchCleanup.CopiedKit(Path.GetPathRoot(Environment.SystemDirectory)!), Is.False);

        [Test]
        public void Pasta_sem_o_exe_do_app_nao_e_kit_copiado()
        {
            var dir = Path.Combine(Path.GetTempPath(), "cmo-teste-kit-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try { Assert.That(BenchCleanup.CopiedKit(dir), Is.False); }
            finally { Directory.Delete(dir, true); }
        }

        [Test]
        public void So_o_exe_na_pasta_nao_e_kit_copiado_a_pasta_pode_ser_a_area_de_trabalho()
        {
            var dir = Path.Combine(Path.GetTempPath(), "cmo-teste-kit-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                // O cenário do desastre: o técnico copia só o exe para a Área de Trabalho do
                // cliente. Sem a marca do kit, a limpeza não pode considerar a pasta descartável.
                File.WriteAllText(Path.Combine(dir, Path.GetFileName(AppPaths.Exe)), "x");
                Assert.That(BenchCleanup.CopiedKit(dir), Is.False);
            }
            finally { Directory.Delete(dir, true); }
        }

        [Test]
        public void Pasta_fixa_com_o_exe_e_a_marca_do_kit_e_kit_copiado()
        {
            var dir = Path.Combine(Path.GetTempPath(), "cmo-teste-kit-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                File.WriteAllText(Path.Combine(dir, Path.GetFileName(AppPaths.Exe)), "x");
                File.WriteAllText(Path.Combine(dir, "bancada.bat"), "x");
                Assert.That(BenchCleanup.CopiedKit(dir), Is.True);
            }
            finally { Directory.Delete(dir, true); }
        }
    }

    public class SensorDriverTests
    {
        [TestCase("\"C:\\Program Files\\PawnIO\\uninstall.exe\" -uninstall", @"C:\Program Files\PawnIO\uninstall.exe", "-uninstall")]
        [TestCase(@"C:\x\u.exe -s", @"C:\x\u.exe", "-s")]
        [TestCase(@"C:\x\u.exe", @"C:\x\u.exe", "")]
        public void Separa_o_comando_registrado(string line, string exe, string args)
        {
            var (e, a) = SensorDriver.SplitCommand(line);
            Assert.That(e, Is.EqualTo(exe));
            Assert.That(a, Is.EqualTo(args));
        }
    }
}
