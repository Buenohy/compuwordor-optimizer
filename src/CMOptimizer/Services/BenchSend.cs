using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>O que o envio fez no GLPI, para a tela contar ao técnico.</summary>
    internal sealed class BenchSendOutcome
    {
        public int ComputerId { get; set; }
        public string ComputerName { get; set; } = "";
        /// <summary>O que foi enviado, para a tela contar: "entrada", "saída" ou "entrada+saída".</summary>
        public string Phase { get; set; } = "";
        public int HtmlDocumentId { get; set; }
        public int JsonDocumentId { get; set; }
        public bool TicketLinked { get; set; }
        /// <summary>Preenchido quando o nº de chamado não colou (o resto do envio foi).</summary>
        public string TicketWarning { get; set; } = "";
    }

    /// <summary>
    /// Grava o atendimento no GLPI: acha o computador por série + UUID (a mesma regra do inventário),
    /// atualiza o bloco Bancada do plugin Fields e anexa o relatório em HTML e JSON — ao computador e,
    /// se o técnico informou o número, ao chamado. Nada é criado às cegas: computador que não existe
    /// vira erro pedindo o inventário primeiro.
    /// </summary>
    internal static class BenchSend
    {
        public static async Task<BenchSendOutcome> Send(GlpiSession glpi, BenchReport? entry, BenchReport? exit,
            string ticket, BenchExtras? extras = null, CancellationToken ct = default)
        {
            var last = exit ?? entry ?? throw new InvalidOperationException("Nenhuma corrida foi feita ainda. Rode a etapa Corrida antes de enviar.");
            var pc = await glpi.FindComputer(last.Computer.Serial, last.Computer.Uuid, ct).ConfigureAwait(false)
                ?? throw new GlpiException(GlpiProblem.NotFound,
                    "O GLPI ainda não tem este computador. Rode a aba Agente GLPI (inventário) e tente de novo.");

            // Primeiro os campos, que importam mais; reenvio atualiza a mesma linha, sem duplicar.
            await glpi.SaveFields(BenchFields.Container, pc.Id, BenchFields.For(entry, exit, extras), ct).ConfigureAwait(false);

            // A fase e a hora entram no nome: reenviar cria OUTRO documento e o histórico fica no GLPI.
            var (phase, phaseLabel) = entry != null && exit != null ? ("completa", "entrada+saída")
                : exit != null ? ("saida", "saída") : ("entrada", "entrada");
            string title = "Bancada" + (ticket.Trim().Length > 0 ? " OS " + ticket.Trim() : "") +
                " (" + phaseLabel + ") — " + last.Computer.Name.Or("computador");
            string baseName = "bancada_" + Safe(ticket.Trim().Length > 0 ? "os" + ticket : last.Computer.Serial).Or("pc") +
                "_" + phase + "_" + DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture);

            var outcome = new BenchSendOutcome { ComputerId = pc.Id, ComputerName = pc.Name, Phase = phaseLabel };
            outcome.HtmlDocumentId = await glpi.UploadDocument(title, baseName + ".html",
                Encoding.UTF8.GetBytes(BenchHtml.Render(entry, exit, extras)), ct).ConfigureAwait(false);
            await glpi.LinkDocument(outcome.HtmlDocumentId, "Computer", pc.Id, ct).ConfigureAwait(false);
            outcome.JsonDocumentId = await glpi.UploadDocument(title + " (dados)", baseName + ".json",
                Encoding.UTF8.GetBytes(Combined(entry, exit)), ct).ConfigureAwait(false);
            await glpi.LinkDocument(outcome.JsonDocumentId, "Computer", pc.Id, ct).ConfigureAwait(false);

            if (int.TryParse(ticket.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ticketId) && ticketId > 0)
            {
                // Chamado errado ou sem direito não derruba o envio: o computador já recebeu tudo.
                try
                {
                    await glpi.LinkDocument(outcome.HtmlDocumentId, "Ticket", ticketId, ct).ConfigureAwait(false);
                    await glpi.LinkDocument(outcome.JsonDocumentId, "Ticket", ticketId, ct).ConfigureAwait(false);
                    outcome.TicketLinked = true;
                }
                catch (GlpiException ex)
                {
                    outcome.TicketWarning = $"O relatório foi ao computador, mas não colou no chamado {ticketId}: {ex.Message}";
                    Log.Warn("Bancada: " + outcome.TicketWarning);
                }
            }
            else if (ticket.Trim().Length > 0)
            {
                // OS digitada que não é número (ex.: "OS 1234") falharia MUDA e o técnico juraria que anexou.
                outcome.TicketWarning = $"\"{ticket.Trim()}\" não é um número de chamado: o anexo ficou só no computador. Digite só os números da OS e reenvie.";
                Log.Warn("Bancada: " + outcome.TicketWarning);
            }
            return outcome;
        }

        /// <summary>As duas fases num JSON só, cada uma no formato do contrato (seção 5.1).</summary>
        internal static string Combined(BenchReport? entry, BenchReport? exit) =>
            "{\"entrada\":" + (entry == null ? "null" : Json.Write(entry)) +
            ",\"saida\":" + (exit == null ? "null" : Json.Write(exit)) + "}";

        private static string Safe(string s) => new(s.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_').ToArray());
    }
}
