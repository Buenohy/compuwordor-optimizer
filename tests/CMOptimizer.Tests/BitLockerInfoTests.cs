using System.Collections.Generic;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    [TestFixture]
    public class BitLockerInfoTests
    {
        [Test]
        public void Palavra_da_protecao_cobre_os_tres_estados()
        {
            Assert.That(BitLockerInfo.ProtectionWord(0), Is.EqualTo("desligado"));
            Assert.That(BitLockerInfo.ProtectionWord(1), Is.EqualTo("ativo"));
            Assert.That(BitLockerInfo.ProtectionWord(2), Is.EqualTo("desconhecido"));
            Assert.That(BitLockerInfo.ProtectionWord(9), Is.EqualTo("desconhecido"), "código novo não pode quebrar a frase");
        }

        [Test]
        public void Dado_criptografado_cobre_suspenso_convertendo_e_pausado()
        {
            Assert.That(BitLockerInfo.HoldsEncryptedData(new BitLockerVolume { Protection = 1 }), Is.True, "proteção ligada");
            Assert.That(BitLockerInfo.HoldsEncryptedData(new BitLockerVolume { Protection = 0, Conversion = 1 }), Is.True, "criptografado com a proteção suspensa (chave em claro)");
            Assert.That(BitLockerInfo.HoldsEncryptedData(new BitLockerVolume { Protection = 0, Conversion = 3 }), Is.True, "descriptografando ainda tem dado cifrado no disco");
            Assert.That(BitLockerInfo.HoldsEncryptedData(new BitLockerVolume { Protection = 0, Conversion = 5 }), Is.True, "pausado idem");
            Assert.That(BitLockerInfo.HoldsEncryptedData(new BitLockerVolume { Protection = 0, Conversion = 0 }), Is.False, "volume em claro");
        }

        [Test]
        public void Palavra_do_metodo_cobre_todos_os_codigos()
        {
            Assert.That(BitLockerInfo.MethodWord(0), Is.EqualTo(""), "sem criptografia não há método para mostrar");
            Assert.That(BitLockerInfo.MethodWord(1), Is.EqualTo("AES-128 com difusor"));
            Assert.That(BitLockerInfo.MethodWord(2), Is.EqualTo("AES-256 com difusor"));
            Assert.That(BitLockerInfo.MethodWord(3), Is.EqualTo("AES-128"));
            Assert.That(BitLockerInfo.MethodWord(4), Is.EqualTo("AES-256"));
            Assert.That(BitLockerInfo.MethodWord(5), Is.EqualTo("criptografia do próprio disco"));
            Assert.That(BitLockerInfo.MethodWord(6), Is.EqualTo("XTS-AES-128"));
            Assert.That(BitLockerInfo.MethodWord(7), Is.EqualTo("XTS-AES-256"));
            Assert.That(BitLockerInfo.MethodWord(42), Is.EqualTo("desconhecido"));
        }

        [Test]
        public void Palavra_do_protetor_cobre_todos_os_tipos()
        {
            Assert.That(BitLockerInfo.ProtectorWord(1), Is.EqualTo("TPM"));
            Assert.That(BitLockerInfo.ProtectorWord(2), Is.EqualTo("chave USB"));
            Assert.That(BitLockerInfo.ProtectorWord(3), Is.EqualTo("senha de recuperação"));
            Assert.That(BitLockerInfo.ProtectorWord(4), Is.EqualTo("TPM+PIN"));
            Assert.That(BitLockerInfo.ProtectorWord(5), Is.EqualTo("TPM+chave"));
            Assert.That(BitLockerInfo.ProtectorWord(6), Is.EqualTo("TPM+PIN+chave"));
            Assert.That(BitLockerInfo.ProtectorWord(8), Is.EqualTo("frase-senha"));
            Assert.That(BitLockerInfo.ProtectorWord(10), Is.EqualTo("conta do domínio"));
            Assert.That(BitLockerInfo.ProtectorWord(99), Is.EqualTo("desconhecido"));
        }

        [Test]
        public void Linha_de_volume_ativo_mostra_metodo_e_protetores()
        {
            var v = new BitLockerVolume { Letter = "C:", Protection = 1, Conversion = 1, Method = 6, Protectors = { 1, 3 } };
            Assert.That(BitLockerInfo.VolumeLine(v), Is.EqualTo("C: ativo (XTS-AES-128, TPM, senha de recuperação)"));
        }

        [Test]
        public void Linha_de_volume_criptografando_mostra_o_andamento()
        {
            var v = new BitLockerVolume { Letter = "C:", Protection = 0, Conversion = 2, EncryptionPct = 43 };
            Assert.That(BitLockerInfo.VolumeLine(v), Is.EqualTo("C: criptografando (43%)"));
        }

        [Test]
        public void Resumo_junta_os_volumes_com_ponto_do_meio()
        {
            var volumes = new List<BitLockerVolume>
            {
                new() { Letter = "C:", Protection = 1, Conversion = 1, Method = 6, Protectors = { 1 } },
                new() { Letter = "D:", Protection = 0, Conversion = 0 },
            };
            Assert.That(BitLockerInfo.Summary(volumes), Is.EqualTo("C: ativo (XTS-AES-128, TPM) · D: desligado"));
            Assert.That(BitLockerInfo.Summary(new List<BitLockerVolume>()), Is.EqualTo("nenhum volume"));
        }
    }
}
