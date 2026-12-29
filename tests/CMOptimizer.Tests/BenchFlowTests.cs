using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    [TestFixture]
    public class BenchFlowTests
    {
        [Test]
        public void Etapas_na_ordem_do_trabalho()
        {
            var flow = new BenchFlow(null);
            Assert.That(flow.Steps.Select(s => s.Id), Is.EqualTo(new[] { "winget", "agente", "servidor", "ficha", "bitlocker", "backup", "portas", "corrida", "relatorio", "logs" }));
            Assert.That(flow.Steps.Select(s => s.Title), Is.EqualTo(new[] { "Winget", "Agente GLPI", "Servidor", "Ficha", "BitLocker", "Backup", "Portas", "Corrida", "Relatório", "Logs" }));
            Assert.That(flow.Steps.Select(s => s.State), Is.All.EqualTo(BenchState.Pending), "tudo começa pendente (cinza)");
            Assert.That(flow.Steps.Where(s => s.Optional).Select(s => s.Id), Is.EqualTo(new[] { "backup", "portas", "logs" }), "imagem, conectores e consulta de logs não travam o atendimento");

            var laptop = new BenchFlow(null, notebook: true);
            Assert.That(laptop.Steps.Select(s => s.Id), Is.EqualTo(new[] { "winget", "agente", "servidor", "ficha", "bitlocker", "backup", "portas", "notebook", "corrida", "relatorio", "logs" }),
                "em notebook o checklist físico entra entre as portas e a corrida");
            Assert.That(laptop[BenchFlow.Notebook].Optional, Is.True, "e também não trava o atendimento");
        }

        [Test]
        public void Executar_concluir_e_falhar_mudam_o_estado()
        {
            var flow = new BenchFlow(null);
            var seen = new List<(string Id, BenchState State)>();
            flow.Changed += s => seen.Add((s.Id, s.State));

            flow.Start(BenchFlow.Winget);
            Assert.That(flow[BenchFlow.Winget].State, Is.EqualTo(BenchState.Running), "executando = laranja");

            flow.Finish(BenchFlow.Winget);
            Assert.That(flow[BenchFlow.Winget].State, Is.EqualTo(BenchState.Done), "concluída = verde");

            flow.Fail(BenchFlow.Run, "O estresse foi cancelado no meio.");
            Assert.That(flow[BenchFlow.Run].State, Is.EqualTo(BenchState.Error), "erro = vermelho");
            Assert.That(flow[BenchFlow.Run].Error, Is.EqualTo("O estresse foi cancelado no meio."));

            Assert.That(seen, Is.EqualTo(new[] { ("winget", BenchState.Running), ("winget", BenchState.Done), ("corrida", BenchState.Error) }));
        }

        [Test]
        public void Tentar_de_novo_limpa_o_motivo()
        {
            var flow = new BenchFlow(null);
            flow.Fail(BenchFlow.Server, "Senha recusada.");
            flow.Start(BenchFlow.Server);
            Assert.That(flow[BenchFlow.Server].State, Is.EqualTo(BenchState.Running));
            Assert.That(flow[BenchFlow.Server].Error, Is.Empty);
        }

        [Test]
        public void Novo_atendimento_zera_tudo()
        {
            var flow = new BenchFlow(null);
            flow.Finish(BenchFlow.Winget);
            flow.Fail(BenchFlow.Agent, "Sem internet.");
            var before = flow.StartedAt;

            var seen = new List<string>();
            flow.Changed += s => seen.Add(s.Id);
            flow.Reset();

            Assert.That(flow.Steps.Select(s => s.State), Is.All.EqualTo(BenchState.Pending));
            Assert.That(flow.Steps.Select(s => s.Error), Is.All.Empty);
            Assert.That(flow.StartedAt, Is.GreaterThanOrEqualTo(before));
            Assert.That(seen, Is.EquivalentTo(flow.Steps.Select(s => s.Id)), "a tela fica sabendo de cada etapa zerada");
        }

        [Test]
        public void Quadro_sobrevive_a_fechar_e_reabrir()
        {
            using var box = new Sandbox();
            var file = Path.Combine(box.Root, "bancada", "atendimento.json");

            var first = new BenchFlow(file);
            first.Finish(BenchFlow.Winget);
            first.Start(BenchFlow.Agent);
            first.Fail(BenchFlow.Run, "Disco com setor pendente: estresse pulado.");

            var again = new BenchFlow(file);
            Assert.That(again[BenchFlow.Winget].State, Is.EqualTo(BenchState.Done));
            // O processo novo não está rodando nada: etapa gravada "executando" foi interrompida.
            Assert.That(again[BenchFlow.Agent].State, Is.EqualTo(BenchState.Error), "laranja gravado volta vermelho: o app fechou no meio");
            Assert.That(again[BenchFlow.Agent].Error, Does.Contain("Interrompida"));
            Assert.That(again[BenchFlow.Run].State, Is.EqualTo(BenchState.Error));
            Assert.That(again[BenchFlow.Run].Error, Is.EqualTo("Disco com setor pendente: estresse pulado."));
            Assert.That(again[BenchFlow.Server].State, Is.EqualTo(BenchState.Pending));
            Assert.That(again.StartedAt, Is.EqualTo(first.StartedAt), "o começo do atendimento não muda ao reabrir");
        }

        [Test]
        public void Arquivo_estranho_vira_quadro_novo()
        {
            using var box = new Sandbox();
            var file = box.Text("atendimento.json", "{ isto não é um quadro }");
            var flow = new BenchFlow(file);
            Assert.That(flow.Steps.Select(s => s.State), Is.All.EqualTo(BenchState.Pending));
        }

        [Test]
        public void Etapa_desconhecida_e_erro_de_programacao()
        {
            var flow = new BenchFlow(null);
            Assert.Throws<InvalidOperationException>(() => flow.Start("solda"));
            Assert.That(flow.IndexOf("solda"), Is.EqualTo(-1));
        }
    }
}
