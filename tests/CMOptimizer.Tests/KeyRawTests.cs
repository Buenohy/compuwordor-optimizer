using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    /// <summary>Só as partes puras do KeyRaw: nada aqui registra RawInput de verdade.</summary>
    [TestFixture]
    public class KeyRawTests
    {
        [Test]
        public void Caminho_do_aparelho_diz_se_o_teclado_e_interno()
        {
            Assert.That(KeyRaw.LooksInternal(@"\\?\ACPI#PNP0303#4&2f31e9&0#{884b96c3-56ef-11d1-bc8c-00a0c91405dd}"), Is.True,
                "teclado declarado pela ACPI é o interno do notebook");
            Assert.That(KeyRaw.LooksInternal(@"\\?\acpi#pnp0303#4&2f31e9&0"), Is.True,
                "caixa baixa não muda o veredito");
            Assert.That(KeyRaw.LooksInternal(@"\\?\8042prt#Teclado#1&0"), Is.True,
                "o controlador PS/2 (i8042) também denuncia o interno");
            Assert.That(KeyRaw.LooksInternal(@"\\?\HID#VID_046D&PID_C31C&MI_00#8&b3a349e&0&0000"), Is.False,
                "HID com fabricante é teclado USB externo");
            Assert.That(KeyRaw.LooksInternal(@"\\?\BTHENUM#{00001124-0000-1000-8000-00805f9b34fb}_VID&0002046d"), Is.False,
                "Bluetooth é externo");
            Assert.That(KeyRaw.LooksInternal(""), Is.False,
                "sem caminho (tecla injetada por programa) não dá para afirmar que é interno");
        }

        [Test]
        public void Normaliza_scan_code_com_prefixos()
        {
            Assert.That(KeyRaw.Normalize(0x1E, 0), Is.EqualTo(0x1E), "tecla comum fica com o scan code cru");
            Assert.That(KeyRaw.Normalize(0x48, 2), Is.EqualTo(0x148), "E0 soma 0x100: a seta não colide com o 8 do numérico");
            Assert.That(KeyRaw.Normalize(0x1D, 4), Is.EqualTo(0x145), "E1 só existe no Pause: vira o sintético 0x145");
            Assert.That(KeyRaw.Normalize(0x45, 4), Is.EqualTo(0x145), "qualquer make code com E1 é o mesmo Pause");
            Assert.That(KeyRaw.Normalize(0, 0), Is.EqualTo(-1), "sem scan code não há tecla para marcar: descarta");
            Assert.That(KeyRaw.Normalize(0, 2), Is.EqualTo(-1), "E0 não salva um make code vazio");
        }
    }
}
