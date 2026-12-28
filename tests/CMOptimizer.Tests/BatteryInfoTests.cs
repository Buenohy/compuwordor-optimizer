using System;
using System.Collections.Generic;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    [TestFixture]
    public class BatteryInfoTests
    {
        /// <summary>Uma linha no mesmo formato em que o Wmi.Query devolve as consultas.</summary>
        private static List<Dictionary<string, object?>> Rows(params (string Name, object? Value)[] values)
        {
            var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, value) in values) row[name] = value;
            return new List<Dictionary<string, object?>> { row };
        }

        private static List<Dictionary<string, object?>> Empty => new();

        [Test]
        public void Caso_completo_calcula_o_desgaste_com_uma_casa()
        {
            var d = BatteryInfo.From(
                Rows(("DesignedCapacity", 60000u), ("ManufactureName", "SMP"), ("DeviceName", "L19M4PC2"), ("SerialNumber", " 1234 "), ("Chemistry", "LION")),
                Rows(("FullChargedCapacity", 41000u)),
                Rows(("CycleCount", 210u)),
                Rows(("Voltage", 12500u), ("PowerOnline", true), ("Charging", true)),
                Rows(("EstimatedChargeRemaining", (ushort)87)));
            Assert.That(d, Is.Not.Null);
            Assert.That(d!.WearPct, Is.EqualTo(31.7).Within(0.0001), "100 × (1 − 41000/60000) = 31,666… arredonda para 31,7");
            Assert.That(d.DesignedMwh, Is.EqualTo(60000));
            Assert.That(d.FullMwh, Is.EqualTo(41000));
            Assert.That(d.CycleCount, Is.EqualTo(210));
            Assert.That(d.ChargePct, Is.EqualTo(87));
            Assert.That(d.AcOnline, Is.True);
            Assert.That(d.Charging, Is.True);
            Assert.That(d.Maker, Is.EqualTo("SMP"));
            Assert.That(d.Model, Is.EqualTo("L19M4PC2"));
            Assert.That(d.Serial, Is.EqualTo("1234"), "o espaço de enchimento do firmware sai");
        }

        [Test]
        public void Frase_comeca_pela_identificacao_quando_o_firmware_conta()
        {
            var d = new BatteryData { Maker = "SMP", Model = "L19M4PC2", Serial = "1234", DesignedMwh = 60000, FullMwh = 41000 };
            Assert.That(BatteryInfo.Line(d),
                Is.EqualTo("SMP L19M4PC2 (série 1234) — 31,7% de desgaste (projeto 60.000 mWh, carga real 41.000 mWh)"),
                "é o que o técnico anota para pedir a bateria certa");
            Assert.That(BatteryInfo.Line(new BatteryData { Serial = "9X" }), Is.EqualTo("(série 9X)"), "só a série também vale");
        }

        [Test]
        public void Carga_real_maior_que_o_projeto_zera_o_desgaste()
        {
            var d = BatteryInfo.From(Rows(("DesignedCapacity", 50000u)), Rows(("FullChargedCapacity", 52000u)), Empty, Empty, Empty);
            Assert.That(d!.WearPct, Is.EqualTo(0), "bateria que carrega acima do projeto não é desgaste negativo");
        }

        [Test]
        public void Contagem_de_ciclos_zero_e_firmware_que_nao_conta()
        {
            var d = BatteryInfo.From(Rows(("DesignedCapacity", 60000u)), Empty, Rows(("CycleCount", 0u)), Empty, Empty);
            Assert.That(d!.CycleCount, Is.Null);
        }

        [Test]
        public void Texto_que_chega_como_vetor_de_numeros_vira_texto_limpo()
        {
            var smp = new ushort[] { 'S', 'M', 'P', 0, 0xFFFF }; // terminador e enchimento como alguns firmwares mandam
            var d = BatteryInfo.From(Rows(("DesignedCapacity", 60000u), ("ManufactureName", smp)), Empty, Empty, Empty, Empty);
            Assert.That(d!.Maker, Is.EqualTo("SMP"));
        }

        [Test]
        public void Listas_vazias_significam_maquina_sem_bateria()
        {
            Assert.That(BatteryInfo.From(Empty, Empty, Empty, Empty, Empty), Is.Null);
        }

        [Test]
        public void Sem_a_carga_total_o_desgaste_fica_nulo_e_o_resto_fica()
        {
            var d = BatteryInfo.From(Rows(("DesignedCapacity", 60000u), ("ManufactureName", "SMP")), Empty, Empty, Empty, Empty);
            Assert.That(d!.WearPct, Is.Null);
            Assert.That(d.DesignedMwh, Is.EqualTo(60000));
            Assert.That(d.Maker, Is.EqualTo("SMP"));
        }

        [Test]
        public void Frase_completa_junta_desgaste_ciclos_e_carga()
        {
            var d = new BatteryData { DesignedMwh = 60000, FullMwh = 40800, CycleCount = 210, ChargePct = 87, AcOnline = true, Charging = true };
            Assert.That(BatteryInfo.Line(d),
                Is.EqualTo("32% de desgaste (projeto 60.000 mWh, carga real 40.800 mWh) — 210 ciclos — 87%, carregando na tomada"));
        }

        [Test]
        public void So_o_desgaste_sai_sozinho_e_com_a_virgula_do_pt_br()
        {
            var d = new BatteryData { DesignedMwh = 60000, FullMwh = 41000 };
            Assert.That(BatteryInfo.Line(d), Is.EqualTo("31,7% de desgaste (projeto 60.000 mWh, carga real 41.000 mWh)"));
        }

        [Test]
        public void Na_tomada_sem_carregar_e_na_bateria_tem_frase_propria()
        {
            Assert.That(BatteryInfo.Line(new BatteryData { ChargePct = 100, AcOnline = true, Charging = false }), Is.EqualTo("100%, na tomada"));
            Assert.That(BatteryInfo.Line(new BatteryData { ChargePct = 54, AcOnline = false }), Is.EqualTo("54%, na bateria"));
        }

        [Test]
        public void Sem_nenhum_dado_a_frase_e_sem_leitura()
        {
            Assert.That(BatteryInfo.Line(new BatteryData()), Is.EqualTo("sem leitura"));
        }
    }
}
