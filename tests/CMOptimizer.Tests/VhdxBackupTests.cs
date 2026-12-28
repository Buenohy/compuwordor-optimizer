using System.Collections.Generic;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    [TestFixture]
    public class VhdxBackupTests
    {
        private static BackupVolume Vol(string letter, long used, bool system = false) =>
            new BackupVolume { Letter = letter, UsedBytes = used, TotalBytes = used * 2, OnSystemDisk = system };

        [Test]
        public void Nome_segue_a_nomenclatura_da_os()
        {
            Assert.That(VhdxBackup.SuggestName("14181", "Adriana Souza", "DESKTOP-OS15EOH"),
                Is.EqualTo("os_14181_adriana_DESKTOP-OS15EOH.vhdx"), "primeiro nome em minúsculo, host como é");
            Assert.That(VhdxBackup.SuggestName("", "João", "PC-LOJA"),
                Is.EqualTo("joao_PC-LOJA.vhdx"), "sem OS a parte os_ some e o acento cai");
            Assert.That(VhdxBackup.SuggestName("", "", ""), Is.EqualTo("backup.vhdx"), "sem nada ainda sai um nome");
        }

        [Test]
        public void Tamanho_plausivel_pega_copia_que_nao_aconteceu()
        {
            Assert.That(VhdxBackup.Plausible(0, 100L << 30), Is.False, "arquivo vazio nunca passa");
            Assert.That(VhdxBackup.Plausible(1 << 20, 100L << 30), Is.False, "1 MB para 100 GB usados é falha");
            Assert.That(VhdxBackup.Plausible(40L << 30, 100L << 30), Is.True, "VHDX comprime, 40 GB é plausível");
            Assert.That(VhdxBackup.Plausible(5 << 20, 0), Is.True, "sem estimativa, arquivo não-vazio passa");
        }

        [Test]
        public void Preflight_barra_sem_volume_sem_destino_e_sem_espaco()
        {
            var (none, _) = VhdxBackup.Preflight(new List<BackupVolume>(), "", null, null, null);
            Assert.That(none, Has.Some.Contains("pelo menos um volume"));
            Assert.That(none, Has.Some.Contains("pasta de destino"));

            var chosen = new List<BackupVolume> { Vol("C:", 100L << 30, system: true) };
            var (unreachable, _) = VhdxBackup.Preflight(chosen, @"\\fs\backup", null, null, null);
            Assert.That(unreachable, Has.Some.Contains("espaço livre"), "destino que não mede espaço é impedimento");

            var (tight, _) = VhdxBackup.Preflight(chosen, @"\\fs\backup", null, 105L << 30, null);
            Assert.That(tight, Has.Some.Contains("Falta espaço"), "100 GB usados pedem 110 GB livres");

            var (fits, warnings) = VhdxBackup.Preflight(chosen, @"\\fs\backup", null, 120L << 30, null);
            Assert.That(fits, Is.Empty);
            Assert.That(warnings, Is.Empty);
        }

        [Test]
        public void Preflight_avisa_bitlocker_e_vss_sem_barrar()
        {
            var chosen = new List<BackupVolume> { Vol("C:", 10L << 30, system: true) };
            var (errors, warnings) = VhdxBackup.Preflight(chosen, @"\\fs\backup", "C: ativo (XTS-AES-128, TPM)",
                100L << 30, "O serviço de Cópias de Sombra (VSS) está desativado: a foto a quente não vai sair. Reative-o em services.msc antes.");
            Assert.That(errors, Is.Empty, "aviso não impede: o técnico decide");
            Assert.That(warnings, Has.Some.Contains("EM CLARO"));
            Assert.That(warnings, Has.Some.Contains("VSS"));
        }
    }
}
