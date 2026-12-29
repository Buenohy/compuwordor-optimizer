using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>
    /// Traduz os relatórios de entrada e saída para os 30 campos do bloco "Bancada" do plugin Fields
    /// (seções 5.2 e 15 da ARQUITETURA-BANCADA.md). Com mais de um disco, os campos levam o pior; o
    /// detalhe por disco fica no relatório anexo. Fase sem relatório (e extra sem dado) manda nulo,
    /// para limpar o que sobrou de um atendimento anterior do mesmo computador.
    /// </summary>
    internal static class BenchFields
    {
        /// <summary>O nome interno do bloco "Bancada" no plugin Fields (gerado do rótulo na criação).</summary>
        public const string Container = "bancada";

        /// <summary>Monta os valores do bloco. A ordem é a da seção 5.2 + os únicos da parte 2, estável para os testes.</summary>
        public static List<KeyValuePair<string, object?>> For(BenchReport? entry, BenchReport? exit, BenchExtras? extras = null, BenchLimits? limits = null)
        {
            limits ??= new BenchLimits();
            var values = new List<KeyValuePair<string, object?>>();
            foreach (var (report, phase) in new[] { (entry, BenchReport.PhaseIn), (exit, BenchReport.PhaseOut) })
            {
                var disk = Worst(report, limits);
                // O plugin Fields gera o nome interno a partir do rótulo: minúsculas, sem acento, sufixo "field".
                void Add(string name, object? value) => values.Add(new(name + phase + "field", value));
                Add("cputemperaturaociosa", report?.Cpu.IdleTemp);
                Add("cputemperaturamaxima", report?.Cpu.MaxTemp);
                Add("cpuclocksustentadopct", report?.Cpu.SustainedClockPct);
                Add("gputemperaturamaxima", report?.Gpu?.MaxTemp);
                Add("discotemperaturamaxima", disk?.MaxTemp);
                Add("discoleiturambs", disk?.ReadMBs);
                Add("discoestado", disk == null ? null : Health(disk, limits));
                Add("dismresultado", report == null ? null : DismLabel(report.Windows.Dism));
                Add("sfcresultado", report == null ? null : SfcLabel(report.Windows.Sfc));
                Add("veredito", VerdictLabel(report?.Verdict.Result));
                Add("bancadadata", GlpiDate(report?.CreatedAt));
            }
            var last = exit ?? entry;
            values.Add(new("bancadatecnicofield", last?.Technician ?? ""));
            values.Add(new("bancadaobservacoefield", Notes(entry, exit)));
            // Os únicos da parte 2 (criados no GLPI em 28/12): bateria, checklist, portas, BitLocker e backup.
            values.Add(new("bancadabateriadesgastefield", extras?.BatteryWearPct));
            values.Add(new("bancadabateriaciclofield", extras?.BatteryCycles));
            values.Add(new("bancadanotebookchecklistfield", extras?.NotebookText));
            values.Add(new("bancadaportafield", extras?.Ports));
            values.Add(new("bancadabitlockerfield", extras?.BitLocker));
            values.Add(new("bancadabackupfield", extras?.Backup));
            return values;
        }

        /// <summary>O disco que decide os campos: o de pior estado; empatou, o com mais defeitos e depois o mais quente.</summary>
        internal static BenchDisk? Worst(BenchReport? report, BenchLimits limits) => report?.Disks
            .OrderByDescending(d => Rank(Health(d, limits)))
            .ThenByDescending(d => d.Smart.Reallocated + d.Smart.Pending + d.Smart.Uncorrectable + (d.SurfaceUnreadable ?? 0))
            .ThenByDescending(d => d.MaxTemp ?? 0)
            .FirstOrDefault();

        /// <summary>"OK", "Atenção" ou "Falhando", pelos mesmos sinais que reprovam ou chamam atenção no veredito.</summary>
        internal static string Health(BenchDisk d, BenchLimits limits)
        {
            // O veredito do firmware é "reprovado" (SmartCtl.Parse): um disco FAILED nunca pode sair "OK",
            // mesmo com os contadores rastreados zerados (falha em atributo que não acompanhamos).
            if (d.Smart.Pending > 0 || d.Smart.Uncorrectable > 0 || d.Smart.Reallocated >= limits.ReallocatedFail ||
                (d.SurfaceUnreadable ?? 0) > 0 || d.SelfTest.Same("falhou") || d.Smart.Verdict.Same("reprovado")) return "Falhando";
            if (d.Smart.Reallocated > 0 || d.Smart.Crc > 0 || (d.SurfaceSlow ?? 0) > 0 ||
                (d.Smart.LifeUsedPct is { } life && life >= limits.LifeUsedAttention) ||
                (d.MaxTemp is { } t && t >= limits.DiskTempAttention)) return "Atenção";
            return "OK";
        }

        private static int Rank(string health) => health == "Falhando" ? 2 : health == "Atenção" ? 1 : 0;

        /// <summary>Rótulo do DISM como a lista do GLPI mostra (os tokens vêm de BenchReport.Token).</summary>
        internal static string DismLabel(string token) => token switch
        {
            "integro" => "Íntegro",
            "reparavel" => "Reparável",
            "reparado" => "Reparado",
            "irreparavel" => "Irreparável",
            "reinicio_pendente" => "Reinício pendente",
            "nao_rodou" => "Não rodou",
            _ => "Desconhecido"
        };

        /// <summary>Rótulo do SFC: o mesmo token significa outra frase ("integro" = nenhuma violação achada).</summary>
        internal static string SfcLabel(string token) => token switch
        {
            "integro" => "Sem violações",
            "reparado" => "Reparou",
            "irreparavel" => "Não conseguiu",
            "reparavel" => "Com violações",
            "reinicio_pendente" => "Reinício pendente",
            "nao_rodou" => "Não rodou",
            _ => "Desconhecido"
        };

        internal static string? VerdictLabel(string? token) => token switch
        {
            "aprovado" => "Aprovado",
            "atencao" => "Atenção",
            "reprovado" => "Reprovado",
            _ => null
        };

        /// <summary>Data no formato que o GLPI grava ("2026-12-28 10:30:00"), no fuso daqui.</summary>
        internal static string? GlpiDate(string? createdAt) =>
            DateTimeOffset.TryParse(createdAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var when)
                ? when.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                : null;

        /// <summary>As observações: o veredito e os motivos de cada fase, em frase corrida.</summary>
        private static string Notes(BenchReport? entry, BenchReport? exit)
        {
            var sb = new StringBuilder();
            foreach (var (report, title) in new[] { (entry, "Entrada"), (exit, "Saída") })
            {
                if (report == null) continue;
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(title).Append(": ").Append(VerdictLabel(report.Verdict.Result) ?? "não avaliado");
                if (report.Verdict.Reasons.Count > 0) sb.Append(" — ").Append(string.Join("; ", report.Verdict.Reasons));
                sb.Append('.');
            }
            return sb.ToString();
        }
    }
}
