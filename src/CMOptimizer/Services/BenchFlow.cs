using System;
using System.Collections.Generic;
using System.Linq;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>Em que pé está uma etapa da bancada.</summary>
    public enum BenchState { Pending = 0, Running = 1, Done = 2, Error = 3 }

    /// <summary>Uma etapa do atendimento de bancada.</summary>
    public sealed class BenchStep
    {
        public string Id { get; }
        public string Title { get; }
        /// <summary>Etapa de consulta: pode ficar pendente sem atrapalhar o atendimento (ex.: Logs).</summary>
        public bool Optional { get; }
        public BenchState State { get; internal set; }
        /// <summary>Por que a etapa falhou, em frase simples. Vazio fora do estado de erro.</summary>
        public string Error { get; internal set; } = "";
        internal BenchStep(string id, string title, bool optional = false) { Id = id; Title = title; Optional = optional; }
    }

    /// <summary>
    /// A ordem do trabalho na bancada e o estado de cada etapa, sem nada de tela: a página assina
    /// <see cref="Changed"/>. O quadro vale por atendimento (um PC de cliente): fica gravado no
    /// arquivo recebido e só zera no "Novo atendimento", então fechar e reabrir o app não o perde.
    /// </summary>
    public sealed class BenchFlow
    {
        public const string Winget = "winget";
        public const string Agent = "agente";
        public const string Server = "servidor";
        public const string Spec = "ficha";
        public const string BitLocker = "bitlocker";
        public const string Backup = "backup";
        public const string Ports = "portas";
        public const string Notebook = "notebook";
        public const string Run = "corrida";
        public const string Report = "relatorio";
        public const string Logs = "logs";

        private readonly string? _file;
        // Etapas que ESTE PC não tem (ex.: "notebook" num desktop): guardadas e devolvidas ao arquivo,
        // para abrir o kit em outra máquina não apagar o que foi feito na original.
        private readonly Dictionary<string, int> _foreignStates = new();
        private readonly Dictionary<string, string> _foreignErrors = new();

        public IReadOnlyList<BenchStep> Steps { get; }

        /// <summary>Quando o atendimento atual começou.</summary>
        public DateTime StartedAt { get; private set; }

        public event Action<BenchStep>? Changed;

        /// <summary>Sem arquivo, o quadro vive só na memória (os testes usam assim).</summary>
        /// <param name="notebook">Verdadeiro em notebook: a etapa do checklist físico só existe nele.</param>
        public BenchFlow(string? file, bool notebook = false)
        {
            _file = file;
            var steps = new List<BenchStep>
            {
                new BenchStep(Winget, "Winget"),
                new BenchStep(Agent, "Agente GLPI"),
                new BenchStep(Server, "Servidor"),
                new BenchStep(Spec, "Ficha"),
                new BenchStep(BitLocker, "BitLocker"),
                // Opcionais: nem todo atendimento tira imagem ou valida conector por conector.
                new BenchStep(Backup, "Backup", optional: true),
                new BenchStep(Ports, "Portas", optional: true),
                new BenchStep(Run, "Corrida"),
                new BenchStep(Report, "Relatório"),
                // Consulta: rodar é opcional, então ficar cinza não atrapalha o quadro.
                new BenchStep(Logs, "Logs", optional: true)
            };
            if (notebook) steps.Insert(7, new BenchStep(Notebook, "Notebook", optional: true));
            Steps = steps;
            StartedAt = DateTime.Now;
            if (file != null && Json.Load<BenchFlowRecord>(file) is { } saved) Restore(saved);
        }

        public BenchStep this[string id] => Steps.First(s => s.Id == id);

        public int IndexOf(string id)
        {
            for (int i = 0; i < Steps.Count; i++) if (Steps[i].Id == id) return i;
            return -1;
        }

        /// <summary>A etapa começou (ou recomeçou, depois de um erro): laranja.</summary>
        public void Start(string id) => Set(id, BenchState.Running, "");

        /// <summary>A etapa terminou bem: verde.</summary>
        public void Finish(string id) => Set(id, BenchState.Done, "");

        /// <summary>A etapa falhou: vermelho, com o motivo que a aba mostra.</summary>
        public void Fail(string id, string reason) => Set(id, BenchState.Error, reason);

        /// <summary>PC novo na bancada: todas as etapas voltam ao cinza.</summary>
        public void Reset()
        {
            StartedAt = DateTime.Now;
            foreach (var s in Steps) { s.State = BenchState.Pending; s.Error = ""; }
            _foreignStates.Clear();
            _foreignErrors.Clear();
            Save();
            foreach (var s in Steps) Changed?.Invoke(s);
        }

        private void Set(string id, BenchState state, string reason)
        {
            var step = this[id];
            step.State = state;
            step.Error = reason;
            Save();
            Changed?.Invoke(step);
        }

        private void Restore(BenchFlowRecord saved)
        {
            // Tolerante com o arquivo: etapa desconhecida é preservada à parte e valor estranho vira pendente.
            if (DateTime.TryParse(saved.Started, null, System.Globalization.DateTimeStyles.RoundtripKind, out var when)) StartedAt = when;
            foreach (var s in Steps)
            {
                if (saved.States != null && saved.States.TryGetValue(s.Id, out var state) && Enum.IsDefined(typeof(BenchState), state)) s.State = (BenchState)state;
                if (s.State == BenchState.Error && saved.Errors != null && saved.Errors.TryGetValue(s.Id, out var reason)) s.Error = reason ?? "";
                // Processo novo não roda nada: etapa gravada como "executando" foi interrompida no desligamento.
                if (s.State == BenchState.Running)
                {
                    s.State = BenchState.Error;
                    s.Error = "Interrompida: o app fechou no meio desta etapa. Rode de novo.";
                }
            }
            if (saved.States != null)
                foreach (var kv in saved.States) if (IndexOf(kv.Key) < 0) _foreignStates[kv.Key] = kv.Value;
            if (saved.Errors != null)
                foreach (var kv in saved.Errors) if (IndexOf(kv.Key) < 0) _foreignErrors[kv.Key] = kv.Value ?? "";
        }

        private void Save()
        {
            if (_file == null) return;
            var record = new BenchFlowRecord
            {
                Started = StartedAt.ToString("o"),
                States = Steps.ToDictionary(s => s.Id, s => (int)s.State),
                Errors = Steps.Where(s => s.Error.Length > 0).ToDictionary(s => s.Id, s => s.Error)
            };
            foreach (var kv in _foreignStates) record.States[kv.Key] = kv.Value;
            foreach (var kv in _foreignErrors) record.Errors[kv.Key] = kv.Value;
            try { Json.Save(_file, record); }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { Log.Warn("Quadro da bancada não gravado: " + ex.Message); }
        }
    }

    /// <summary>O quadro gravado em bancada\atendimento.json.</summary>
    public sealed class BenchFlowRecord
    {
        public string Started { get; set; } = "";
        public Dictionary<string, int> States { get; set; } = new();
        public Dictionary<string, string> Errors { get; set; } = new();
    }
}
