using System;
using System.Collections.Generic;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    [TestFixture]
    public class EventLogScanTests
    {
        private static readonly DateTime Base = new DateTime(2026, 12, 20, 8, 0, 0);

        private static EventRow Row(string provider, int id, int level = 2, int minutes = 0, string message = "mensagem") =>
            new EventRow(provider, id, level, Base.AddMinutes(minutes), message);

        [Test]
        public void Curadoria_acha_whea_e_disco_inclusive_pelo_nome_completo_do_provider()
        {
            Assert.That(EventLogScan.Hint("WHEA-Logger", 18), Does.Contain("hardware"));
            Assert.That(EventLogScan.Hint("Microsoft-Windows-WHEA-Logger", 18), Is.Not.Null, "no log o provider vem com o nome completo");
            Assert.That(EventLogScan.Hint("disk", 153), Does.Contain("disco"));
        }

        [Test]
        public void Curadoria_devolve_null_para_id_fora_da_lista_e_para_barulho_comum()
        {
            Assert.That(EventLogScan.Hint("WHEA-Logger", 99), Is.Null);
            Assert.That(EventLogScan.Hint("DistributedCOM", 10016), Is.Null);
        }

        [Test]
        public void Tres_linhas_do_mesmo_evento_viram_um_grupo_com_contagem_datas_e_exemplo()
        {
            var recente = new string('x', 300) + "\r\nsegunda linha";
            var groups = EventLogScan.Group(new[]
            {
                Row("disk", 153, minutes: 10, message: "antiga"),
                Row("disk", 153, minutes: 30, message: recente),
                Row("disk", 153, minutes: 20, message: "do meio")
            });
            Assert.That(groups, Has.Count.EqualTo(1));
            Assert.That(groups[0].Count, Is.EqualTo(3));
            Assert.That(groups[0].First, Is.EqualTo(Base.AddMinutes(10)));
            Assert.That(groups[0].Last, Is.EqualTo(Base.AddMinutes(30)));
            Assert.That(groups[0].Sample, Is.EqualTo(new string('x', 200)), "1ª linha da mensagem mais recente, truncada em 200");
        }

        [Test]
        public void Nivel_do_grupo_e_o_pior_visto()
        {
            var groups = EventLogScan.Group(new[]
            {
                Row("Kernel-Power", 41, level: 2),
                Row("Kernel-Power", 41, level: 1, minutes: 5)
            });
            Assert.That(groups[0].Level, Is.EqualTo("Crítico"));
        }

        [Test]
        public void Grupos_curados_vem_antes_mesmo_com_contagem_menor()
        {
            var rows = new List<EventRow>();
            for (var i = 0; i < 5; i++) rows.Add(Row("DistributedCOM", 10016, level: 3, minutes: i));
            rows.Add(Row("WHEA-Logger", 18, level: 1, minutes: 50));
            var groups = EventLogScan.Group(rows);
            Assert.That(groups, Has.Count.EqualTo(2));
            Assert.That(groups[0].Provider, Is.EqualTo("WHEA-Logger"));
            Assert.That(groups[0].Hint, Is.Not.Null);
            Assert.That(groups[1].Hint, Is.Null, "sem curadoria, fica depois mesmo repetindo mais");
        }

        [Test]
        public void Mensagem_de_varias_linhas_entra_so_com_a_primeira_no_exemplo()
        {
            var groups = EventLogScan.Group(new[] { Row("Ntfs", 55, message: "O volume C: está corrompido.\r\nExecute o chkdsk.") });
            Assert.That(groups[0].Sample, Is.EqualTo("O volume C: está corrompido."));
        }

        [Test]
        public void Resumo_junta_so_os_grupos_curados()
        {
            var groups = new List<EventGroup>
            {
                new EventGroup { Provider = "WHEA-Logger", Id = 18, Count = 3, Hint = "hardware" },
                new EventGroup { Provider = "disk", Id = 153, Count = 12, Hint = "disco" },
                new EventGroup { Provider = "DistributedCOM", Id = 10016, Count = 40 }
            };
            Assert.That(EventLogScan.Summary(groups), Is.EqualTo("WHEA-Logger 18: 3×; disk 153: 12×"));
        }

        [Test]
        public void Resumo_fica_vazio_sem_grupo_curado()
        {
            var groups = new List<EventGroup> { new EventGroup { Provider = "DistributedCOM", Id = 10016, Count = 40 } };
            Assert.That(EventLogScan.Summary(groups), Is.EqualTo(""));
        }
    }
}
