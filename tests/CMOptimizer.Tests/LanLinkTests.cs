using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    [TestFixture]
    public class LanLinkTests
    {
        [Test]
        public void Frase_cobre_sem_placa_sem_link_e_link_bom()
        {
            Assert.That(LanLink.Line(new LanState()), Is.EqualTo("sem placa de rede com fio"));
            Assert.That(LanLink.Line(new LanState { Present = true, Name = "Realtek" }),
                Is.EqualTo("sem link (cabo fora, ou porta/cabo ruim)"));
            Assert.That(LanLink.Line(new LanState { Present = true, Up = true, SpeedMbps = 1000, Dhcp = true, Gateway = "10.0.0.1", PingMs = 2 }),
                Is.EqualTo("1 Gb/s, DHCP, gateway 10.0.0.1 em 2 ms"));
        }

        [Test]
        public void Cem_megas_e_gateway_mudo_aparecem_como_sao()
        {
            // Gigabit caindo para 100 denuncia par rompido: a frase precisa mostrar o número cru.
            Assert.That(LanLink.Line(new LanState { Present = true, Up = true, SpeedMbps = 100, Gateway = "192.168.0.1" }),
                Is.EqualTo("100 Mb/s, gateway 192.168.0.1 sem resposta"));
            Assert.That(LanLink.Line(new LanState { Present = true, Up = true, SpeedMbps = 2500 }),
                Is.EqualTo("2,5 Gb/s"), "multigig usa vírgula da casa");
        }
    }
}
