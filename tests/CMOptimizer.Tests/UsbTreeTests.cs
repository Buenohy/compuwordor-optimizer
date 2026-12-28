using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    /// <summary>Só os mapeadores puros do UsbTree: nada aqui encosta em USB de verdade.</summary>
    [TestFixture]
    public class UsbTreeTests
    {
        [Test]
        public void Palavra_da_velocidade_cobre_as_geracoes()
        {
            Assert.That(UsbTree.SpeedWord(0), Is.EqualTo(""), "porta livre não fala de velocidade");
            Assert.That(UsbTree.SpeedWord(1), Is.EqualTo("1,5/12 Mb/s (USB 1.x)"), "low speed");
            Assert.That(UsbTree.SpeedWord(12), Is.EqualTo("1,5/12 Mb/s (USB 1.x)"), "full speed divide a frase com o low");
            Assert.That(UsbTree.SpeedWord(480), Is.EqualTo("480 Mb/s (USB 2.0)"));
            Assert.That(UsbTree.SpeedWord(5000), Is.EqualTo("5 Gb/s (USB 3.x)"));
            Assert.That(UsbTree.SpeedWord(10000), Is.EqualTo("10 Gb/s (USB 3.x gen 2)"));
            Assert.That(UsbTree.SpeedWord(20000), Is.EqualTo("20 Gb/s (USB 3.x gen 2x2)"));
        }

        [Test]
        public void Nivel_do_driver_vira_megabit()
        {
            Assert.That(UsbTree.SpeedFromLevel(0), Is.EqualTo(1), "low: 1,5 Mb/s representado como 1");
            Assert.That(UsbTree.SpeedFromLevel(1), Is.EqualTo(12), "full");
            Assert.That(UsbTree.SpeedFromLevel(2), Is.EqualTo(480), "high");
            Assert.That(UsbTree.SpeedFromLevel(3), Is.EqualTo(5000), "super");
            Assert.That(UsbTree.SpeedFromLevel(4), Is.EqualTo(0), "nível que não conhecemos não inventa velocidade");
            Assert.That(UsbTree.SpeedFromLevel(-1), Is.EqualTo(0), "valor impossível idem");
        }

        [Test]
        public void Flag_superspeedplus_sobe_so_quem_ja_e_super()
        {
            Assert.That(UsbTree.SpeedFromV2(true, 5000), Is.EqualTo(10000), "super + flag = 10 Gb/s");
            Assert.That(UsbTree.SpeedFromV2(false, 5000), Is.EqualTo(5000), "sem a flag fica no valor do EX");
            Assert.That(UsbTree.SpeedFromV2(true, 480), Is.EqualTo(480), "flag sem base super é dado inconsistente: fica o EX");
            Assert.That(UsbTree.SpeedFromV2(false, 0), Is.EqualTo(0), "porta livre não muda");
        }
    }
}
