using System.Text.RegularExpressions;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    [TestFixture]
    public class BenchHtmlTests
    {
        [Test]
        public void Html_compara_as_fases_e_escapa_o_que_veio_das_pecas()
        {
            var entry = BenchSample.Report(BenchReport.PhaseIn, r => r.Cpu.Model = "<i5 & co>");
            var exit = BenchSample.Report(BenchReport.PhaseOut);
            var html = BenchHtml.Render(entry, exit);

            Assert.That(html, Does.StartWith("<!DOCTYPE html>").And.Contain("charset=\"utf-8\""));
            Assert.That(html, Does.Contain("&lt;i5 &amp; co&gt;"));
            Assert.That(html, Does.Not.Contain("<i5"), "modelo de peça nunca entra cru no HTML");
            Assert.That(html, Does.Contain(">Entrada<").And.Contain(">Saída<"));
            Assert.That(html, Does.Contain("96,5 °C"), "número em português");
            Assert.That(html, Does.Contain("OS 14181"));
            Assert.That(html, Does.Contain("Atenção"), "o veredito aparece");
        }

        [Test]
        public void Fase_ausente_aparece_como_nao_executada()
        {
            var html = BenchHtml.Render(BenchSample.Report(BenchReport.PhaseIn), null);
            Assert.That(html, Does.Contain("Esta fase não foi executada"));
        }

        [Test]
        public void Mesmo_disco_nas_duas_fases_fica_numa_tabela_so()
        {
            var entry = BenchSample.Report(BenchReport.PhaseIn);
            var exit = BenchSample.Report(BenchReport.PhaseOut, r => r.Disks[0].ReadMBs = 520);
            var html = BenchHtml.Render(entry, exit);
            Assert.That(Regex.Matches(html, "Disco: KINGSTON A400"), Has.Count.EqualTo(1), "casado pela série");
            Assert.That(html, Does.Contain("450 MB/s").And.Contain("520 MB/s"));
        }

        [Test]
        public void Sem_gpu_nem_bateria_as_secoes_nao_aparecem()
        {
            var html = BenchHtml.Render(BenchSample.Report(BenchReport.PhaseIn, r => r.Gpu = null), null);
            Assert.That(html, Does.Not.Contain("Placa de vídeo").And.Not.Contain("Bateria"));
        }
    }
}
