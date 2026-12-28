using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    /// <summary>Só as partes puras do CameraPreview: nada aqui liga câmera de verdade nem grava quadro algum.</summary>
    [TestFixture]
    public class CameraPreviewTests
    {
        // ---------- teto do preview (ClampSize) ----------

        [Test]
        public void Clamp_encolhe_full_hd_para_o_teto()
        {
            Assert.That(CameraPreview.ClampSize(1920, 1080), Is.EqualTo((1280, 720)), "paisagem 16:9");
            Assert.That(CameraPreview.ClampSize(1080, 1920), Is.EqualTo((720, 1280)), "retrato: o teto vale para o maior lado");
            Assert.That(CameraPreview.ClampSize(2560, 1440), Is.EqualTo((1280, 720)), "QHD cai para o mesmo teto");
            Assert.That(CameraPreview.ClampSize(3840, 2160), Is.EqualTo((1280, 720)), "4K não ajuda num preview");
        }

        [Test]
        public void Clamp_nao_mexe_no_que_ja_cabe()
        {
            Assert.That(CameraPreview.ClampSize(640, 480), Is.EqualTo((640, 480)));
            Assert.That(CameraPreview.ClampSize(1280, 720), Is.EqualTo((1280, 720)), "exatamente no teto passa inteiro");
            Assert.That(CameraPreview.ClampSize(320, 240), Is.EqualTo((320, 240)));
        }

        [Test]
        public void Clamp_mantem_a_proporcao()
        {
            Assert.That(CameraPreview.ClampSize(1600, 1200), Is.EqualTo((1280, 960)), "4:3 grande continua 4:3");
            Assert.That(CameraPreview.ClampSize(2560, 2560), Is.EqualTo((1280, 1280)), "quadrado continua quadrado");
        }

        [Test]
        public void Clamp_trata_medida_invalida_como_vga()
        {
            Assert.That(CameraPreview.ClampSize(0, 0), Is.EqualTo((640, 480)));
            Assert.That(CameraPreview.ClampSize(-1920, 1080), Is.EqualTo((640, 480)), "largura negativa");
            Assert.That(CameraPreview.ClampSize(1280, 0), Is.EqualTo((640, 480)), "altura zerada");
        }

        // ---------- quadro bottom-up (stride negativo do Media Foundation) ----------

        [Test]
        public void CopyFlipped_desvira_uma_imagem_2x2()
        {
            // 2×2 em RGB32: 8 bytes por linha. Com stride negativo o buffer vem bottom-up,
            // ou seja, a linha de BAIXO da imagem é a primeira do buffer.
            var bottomUp = new byte[]
            {
                3, 3, 3, 3, 4, 4, 4, 4, // linha de baixo da imagem
                1, 1, 1, 1, 2, 2, 2, 2, // linha de cima da imagem
            };
            var frame = new byte[16];
            CameraPreview.CopyFlipped(bottomUp, -8, 2, frame);
            Assert.That(frame, Is.EqualTo(new byte[]
            {
                1, 1, 1, 1, 2, 2, 2, 2,
                3, 3, 3, 3, 4, 4, 4, 4,
            }), "a linha de cima tem de voltar para cima");
        }

        [Test]
        public void CopyFlipped_so_olha_o_tamanho_da_linha_nao_o_sinal()
        {
            var src = new byte[] { 9, 9, 8, 8 }; // duas linhas de 2 bytes
            var negative = new byte[4];
            var positive = new byte[4];
            CameraPreview.CopyFlipped(src, -2, 2, negative);
            CameraPreview.CopyFlipped(src, 2, 2, positive);
            Assert.That(negative, Is.EqualTo(new byte[] { 8, 8, 9, 9 }), "sempre inverte: quem decide chamar é o leitor");
            Assert.That(positive, Is.EqualTo(negative), "o sinal do stride não muda a cópia");
        }

        [Test]
        public void CopyFlipped_com_uma_linha_so_e_copia_simples()
        {
            var src = new byte[] { 1, 2, 3, 4 };
            var dst = new byte[4];
            CameraPreview.CopyFlipped(src, -4, 1, dst);
            Assert.That(dst, Is.EqualTo(src), "uma linha não tem o que inverter");
        }
    }
}
