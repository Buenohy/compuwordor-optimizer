using System;
using System.Text;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    [TestFixture]
    public class AudioJacksTests
    {
        // ---------- posição (EPcxGeoLocation do ksmedia.h) ----------

        [Test]
        public void Palavra_da_posicao_cobre_o_mapa_do_ksmedia()
        {
            Assert.That(AudioJacks.LocationWord(1), Is.EqualTo("traseiro"), "eGeoLocRear");
            Assert.That(AudioJacks.LocationWord(2), Is.EqualTo("frontal"), "eGeoLocFront");
            Assert.That(AudioJacks.LocationWord(3), Is.EqualTo("lateral"), "eGeoLocLeft");
            Assert.That(AudioJacks.LocationWord(4), Is.EqualTo("lateral"), "eGeoLocRight");
            Assert.That(AudioJacks.LocationWord(5), Is.EqualTo("em cima"), "eGeoLocTop");
            Assert.That(AudioJacks.LocationWord(6), Is.EqualTo("embaixo"), "eGeoLocBottom");
            Assert.That(AudioJacks.LocationWord(7), Is.EqualTo("traseiro"), "eGeoLocRearPanel (painel traseiro deslizante)");
            Assert.That(AudioJacks.LocationWord(9), Is.EqualTo("interno"), "eGeoLocInsideMobileLid");
            Assert.That(AudioJacks.LocationWord(0x0C), Is.EqualTo("interno"), "eGeoLocOutsideMobileLid");
        }

        [Test]
        public void Posicao_desconhecida_fica_vazia()
        {
            Assert.That(AudioJacks.LocationWord(0), Is.EqualTo(""), "o driver não preencheu");
            Assert.That(AudioJacks.LocationWord(0x0B), Is.EqualTo(""), "eGeoLocHDMI não é posição que ajude a pessoa");
            Assert.That(AudioJacks.LocationWord(0x0E), Is.EqualTo(""), "eGeoLocNotApplicable");
            Assert.That(AudioJacks.LocationWord(99), Is.EqualTo(""), "código novo não pode inventar posição");
        }

        // ---------- cor (KSJACK_DESCRIPTION.Color) ----------

        [Test]
        public void Palavra_da_cor_le_o_colorref_invertido()
        {
            // KSJACK_DESCRIPTION.Color é COLORREF 0x00BBGGRR: azul no byte ALTO e vermelho no BAIXO,
            // o contrário da ordem RGB de ler. Os dois casos com FF num byte só provam a ordem.
            Assert.That(AudioJacks.ColorWord(0x0000FF00), Is.EqualTo("verde"), "G=FF: o verde da saída de som");
            Assert.That(AudioJacks.ColorWord(0x000000FF), Is.EqualTo("vermelho"), "FF no byte baixo é vermelho, não azul");
            Assert.That(AudioJacks.ColorWord(0x00FF0000), Is.EqualTo("azul"), "FF no byte alto é azul, não vermelho");
            Assert.That(AudioJacks.ColorWord(0x00CC66FF), Is.EqualTo("rosa"), "R=FF G=66 B=CC: o rosa do microfone");
            Assert.That(AudioJacks.ColorWord(0x00000000), Is.EqualTo("preto"));
            Assert.That(AudioJacks.ColorWord(0x00FFFFFF), Is.EqualTo("branco"));
            Assert.That(AudioJacks.ColorWord(0x0000FFFF), Is.EqualTo("amarelo"), "vermelho + verde");
            Assert.That(AudioJacks.ColorWord(0x00808080), Is.EqualTo("cinza"));
        }

        [Test]
        public void Cor_fora_do_mapa_vira_a_mais_proxima()
        {
            Assert.That(AudioJacks.ColorWord(0x000080FF), Is.EqualTo("laranja"), "RGB(255,128,0) encosta no laranja");
            Assert.That(AudioJacks.ColorWord(0x00101010), Is.EqualTo("preto"), "cinza bem escuro é quase preto");
            Assert.That(AudioJacks.ColorWord(0x0020E020), Is.EqualTo("verde"), "verde sujo continua verde");
        }

        // ---------- WAV do tom de teste ----------

        [Test]
        public void Wav_tem_cabecalho_e_tamanho_certos()
        {
            var wav = SpeakerTone.Wav(left: true, right: true, seconds: 2, hz: 440);
            Assert.That(wav.Length, Is.EqualTo(44 + 2 * 44100 * 4), "44 de cabeçalho + 2 s de quadros estéreo de 4 bytes");
            Assert.That(Encoding.ASCII.GetString(wav, 0, 4), Is.EqualTo("RIFF"));
            Assert.That(BitConverter.ToInt32(wav, 4), Is.EqualTo(wav.Length - 8), "tamanho do RIFF = arquivo menos os 8 primeiros bytes");
            Assert.That(Encoding.ASCII.GetString(wav, 8, 4), Is.EqualTo("WAVE"));
            Assert.That(Encoding.ASCII.GetString(wav, 12, 4), Is.EqualTo("fmt "));
            Assert.That(BitConverter.ToInt16(wav, 20), Is.EqualTo(1), "PCM");
            Assert.That(BitConverter.ToInt16(wav, 22), Is.EqualTo(2), "estéreo");
            Assert.That(BitConverter.ToInt32(wav, 24), Is.EqualTo(44100), "taxa de amostragem");
            Assert.That(BitConverter.ToInt32(wav, 28), Is.EqualTo(44100 * 4), "bytes por segundo");
            Assert.That(BitConverter.ToInt16(wav, 32), Is.EqualTo(4), "bytes por quadro");
            Assert.That(BitConverter.ToInt16(wav, 34), Is.EqualTo(16), "bits por amostra");
            Assert.That(Encoding.ASCII.GetString(wav, 36, 4), Is.EqualTo("data"));
            Assert.That(BitConverter.ToInt32(wav, 40), Is.EqualTo(2 * 44100 * 4), "tamanho do bloco de dados");
        }

        [Test]
        public void Wav_so_do_lado_esquerdo_deixa_o_direito_mudo()
        {
            var wav = SpeakerTone.Wav(left: true, right: false, seconds: 1, hz: 440);
            int peakLeft = 0, peakRight = 0;
            for (var at = 44; at < wav.Length; at += 4)
            {
                peakLeft = Math.Max(peakLeft, Math.Abs((int)BitConverter.ToInt16(wav, at)));
                peakRight = Math.Max(peakRight, Math.Abs((int)BitConverter.ToInt16(wav, at + 2)));
            }
            Assert.That(peakRight, Is.EqualTo(0), "canal desligado é silêncio de verdade");
            Assert.That(peakLeft, Is.GreaterThan(10000), "canal ligado tem volume de verdade");
        }

        [Test]
        public void Wav_comeca_de_mansinho_para_nao_estalar()
        {
            var wav = SpeakerTone.Wav(left: true, right: true, seconds: 1, hz: 440);
            // Os primeiros 5 ms (220 amostras) ficam dentro da rampa de 10 ms: no máximo meia altura.
            var earlyPeak = 0;
            for (var i = 0; i < 220; i++) earlyPeak = Math.Max(earlyPeak, Math.Abs((int)BitConverter.ToInt16(wav, 44 + i * 4)));
            Assert.That(earlyPeak, Is.LessThan(8000), "a rampa segura o começo abaixo de meia amplitude");
            Assert.That(earlyPeak, Is.GreaterThan(0), "mas o tom já está subindo, não é silêncio");
        }
    }
}
