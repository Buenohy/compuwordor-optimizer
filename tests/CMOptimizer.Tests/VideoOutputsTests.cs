using System.Collections.Generic;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    [TestFixture]
    public class VideoOutputsTests
    {
        [Test]
        public void Palavra_do_tipo_cobre_os_conectores_comuns()
        {
            Assert.That(VideoOutputs.KindWord(5), Is.EqualTo("HDMI"));
            Assert.That(VideoOutputs.KindWord(10), Is.EqualTo("DisplayPort"));
            Assert.That(VideoOutputs.KindWord(4), Is.EqualTo("DVI"));
            Assert.That(VideoOutputs.KindWord(0), Is.EqualTo("VGA"));
            Assert.That(VideoOutputs.KindWord(11), Is.EqualTo("interna (eDP)"));
            Assert.That(VideoOutputs.KindWord(0x80000000), Is.EqualTo("interna (tela do notebook)"), "INTERNAL");
            Assert.That(VideoOutputs.KindWord(0xFFFFFFFF), Is.EqualTo("interna (tela do notebook)"), "o -1 de alguns drivers para a tela embutida");
            Assert.That(VideoOutputs.KindWord(15), Is.EqualTo("Miracast (sem fio)"));
            Assert.That(VideoOutputs.KindWord(1234), Is.EqualTo("outra"), "código novo não pode quebrar a lista");
        }

        [Test]
        public void Palavra_do_tipo_cobre_os_codigos_raros()
        {
            Assert.That(VideoOutputs.KindWord(1), Is.EqualTo("analógica antiga"), "S-Video");
            Assert.That(VideoOutputs.KindWord(2), Is.EqualTo("analógica antiga"), "vídeo composto");
            Assert.That(VideoOutputs.KindWord(3), Is.EqualTo("analógica antiga"), "vídeo componente");
            Assert.That(VideoOutputs.KindWord(6), Is.EqualTo("interna (LVDS)"), "o LVDS do wingdi.h");
            Assert.That(VideoOutputs.KindWord(8), Is.EqualTo("interna (LVDS)"));
            Assert.That(VideoOutputs.KindWord(9), Is.EqualTo("analógica antiga"));
            Assert.That(VideoOutputs.KindWord(12), Is.EqualTo("UDI"));
            Assert.That(VideoOutputs.KindWord(14), Is.EqualTo("analógica antiga"), "dongle de TV analógica");
            Assert.That(VideoOutputs.KindWord(16), Is.EqualTo("USB-C/dock"));
            Assert.That(VideoOutputs.KindWord(17), Is.EqualTo("virtual"));
            Assert.That(VideoOutputs.KindWord(18), Is.EqualTo("USB-C/dock"), "DisplayPort por USB4");
            Assert.That(VideoOutputs.KindWord(0xFFFFFFFE), Is.EqualTo("outra"), "OTHER");
        }

        [Test]
        public void Juntar_caminhos_dedupe_por_adaptador_e_alvo()
        {
            var outputs = VideoOutputs.Merge(new List<(long, uint, uint, bool, bool)>
            {
                (1, 100, 5, false, false),        // o HDMI aparece primeiro em um caminho parado...
                (1, 100, 5, true, true),          // ...e depois no caminho ativo: é UMA saída, ativa
                (1, 200, 10, false, false),       // DisplayPort fantasma do driver
                (2, 100, 0x80000000, true, true), // mesmo alvo 100, mas em outra GPU: é outra saída
            });

            Assert.That(outputs, Has.Count.EqualTo(3), "4 caminhos viram 3 saídas");
            Assert.That(outputs[0].AdapterId, Is.EqualTo(1));
            Assert.That(outputs[0].TargetId, Is.EqualTo(100));
            Assert.That(outputs[0].Kind, Is.EqualTo("HDMI"));
            Assert.That(outputs[0].Active, Is.True, "ativo em qualquer um dos caminhos vale");
            Assert.That(outputs[0].Available, Is.True, "disponível em qualquer um dos caminhos vale");
            Assert.That(outputs[1].Kind, Is.EqualTo("DisplayPort"));
            Assert.That(outputs[1].Active, Is.False);
            Assert.That(outputs[1].Available, Is.False, "fantasma segue marcado como indisponível");
            Assert.That(outputs[2].AdapterId, Is.EqualTo(2));
            Assert.That(outputs[2].Kind, Is.EqualTo("interna (tela do notebook)"));
        }
    }
}
