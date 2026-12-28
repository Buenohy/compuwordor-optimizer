using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    /// <summary>
    /// Só as partes puras do WifiProbe: nada aqui liga rádio, cria perfil no Windows ou grava arquivo.
    /// O XML do perfil carrega a senha, então os testes o conferem SÓ em memória — nunca em disco.
    /// </summary>
    [TestFixture]
    public class WifiProbeTests
    {
        [Test]
        public void Banda_pela_frequencia_central_do_canal()
        {
            Assert.That(WifiProbe.BandWord(2412000), Is.EqualTo("2,4 GHz"), "canal 1");
            Assert.That(WifiProbe.BandWord(5180000), Is.EqualTo("5 GHz"), "canal 36");
            Assert.That(WifiProbe.BandWord(6115000), Is.EqualTo("6 GHz"), "canal do 6 GHz");
            Assert.That(WifiProbe.BandWord(900000), Is.EqualTo(""), "fora das faixas de Wi-Fi não ganha nome");
        }

        [Test]
        public void Padrao_pelo_melhor_phy_anunciado()
        {
            Assert.That(WifiProbe.StandardWord(7), Is.EqualTo("n"), "ht");
            Assert.That(WifiProbe.StandardWord(8), Is.EqualTo("ac"), "vht");
            Assert.That(WifiProbe.StandardWord(10), Is.EqualTo("ax"), "he");
            Assert.That(WifiProbe.StandardWord(3), Is.EqualTo(""), "irbaseband não vira sigla de roteador");
        }

        [Test]
        public void Perfil_protegido_leva_wpa2_e_escapa_ssid_e_senha()
        {
            var xml = WifiProbe.ProfileXml("Loja & Cia", "abc<123>&", true);
            Assert.That(xml, Does.Contain("<name>Loja &amp; Cia</name>"), "o SSID escapado, dentro de SSIDConfig");
            Assert.That(xml, Does.Contain("<authentication>WPA2PSK</authentication>"));
            Assert.That(xml, Does.Contain("<encryption>AES</encryption>"));
            Assert.That(xml, Does.Contain("<keyMaterial>abc&lt;123&gt;&amp;</keyMaterial>"), "a senha escapada");
            Assert.That(xml, Does.Contain("<protected>false</protected>"), "a senha vai em claro, por isso o XML nunca toca o disco");
            Assert.That(xml, Does.Not.Contain("abc<123>&"), "a senha crua quebraria o XML");
        }

        [Test]
        public void Perfil_aberto_nao_leva_chave()
        {
            var xml = WifiProbe.ProfileXml("CafeDaEsquina", "", false);
            Assert.That(xml, Does.Contain("<authentication>open</authentication>"));
            Assert.That(xml, Does.Contain("<encryption>none</encryption>"));
            Assert.That(xml, Does.Not.Contain("sharedKey"), "rede aberta não tem o bloco da senha");
            Assert.That(xml, Does.Not.Contain("keyMaterial"));
        }

        [Test]
        public void Nome_do_perfil_temporario_identifica_o_dono_e_o_ssid()
        {
            Assert.That(WifiProbe.TempProfileName("Oficina"), Is.EqualTo("CMOptimizer temporario: Oficina"));
        }
    }
}
