using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>
    /// O relatório do atendimento em HTML legível, com entrada e saída lado a lado: é o anexo que sobe
    /// ao GLPI e o comprovante que o técnico abre ou imprime. Tudo embutido (sem internet) e escapado,
    /// porque modelos de peça e textos do Windows entram como vieram.
    /// </summary>
    internal static class BenchHtml
    {
        public static string Render(BenchReport? entry, BenchReport? exit, BenchExtras? extras = null)
        {
            var last = exit ?? entry;
            var sb = new StringBuilder(16 * 1024);
            string title = "Bancada Compuword" + (last != null && last.Ticket.Length > 0 ? " — OS " + last.Ticket : "");

            sb.Append("<!DOCTYPE html>\n<html lang=\"pt-BR\">\n<head>\n<meta charset=\"utf-8\">\n<title>").Append(Esc(title)).Append("</title>\n");
            sb.Append("<style>\n").Append(Css).Append("</style>\n</head>\n<body>\n");
            sb.Append("<h1>").Append(Esc(title)).Append("</h1>\n");

            if (last != null)
            {
                sb.Append("<p class=\"meta\">");
                sb.Append("<b>Computador:</b> ").Append(Esc(last.Computer.Name.Or("sem nome")));
                if (last.Computer.Serial.Length > 0) sb.Append(" · série ").Append(Esc(last.Computer.Serial));
                if (last.Computer.Windows.Length > 0) sb.Append(" · ").Append(Esc(last.Computer.Windows));
                if (last.Technician.Length > 0) sb.Append("<br><b>Técnico:</b> ").Append(Esc(last.Technician));
                sb.Append("<br><b>Gerado em:</b> ").Append(Esc(DateTime.Now.ToString("dd/MM/yyyy 'às' HH:mm", Fmt.Culture)));
                sb.Append("</p>\n");
            }

            Verdicts(sb, entry, exit);

            Table(sb, "Processador", entry, exit, new (string, Func<BenchReport, string?>)[]
            {
                ("Modelo", r => r.Cpu.Model.Or("—")),
                ("Temperatura ociosa", r => Num(r.Cpu.IdleTemp, " °C")),
                ("Temperatura máxima no estresse", r => Num(r.Cpu.MaxTemp, " °C")),
                ("Temperatura 2 min depois", r => Num(r.Cpu.ReturnTemp, " °C")),
                ("Clock sustentado", r => Num(r.Cpu.SustainedClockPct, "% do base")),
                ("Duração do estresse", r => Seconds(r.Cpu.DurationS)),
                ("Interrompido por segurança", r => r.Cpu.Aborted ? "sim — " + (r.Cpu.AbortReason).Or("temperatura") : "não"),
                ("Erros de hardware (WHEA)", r => r.Cpu.Whea.ToString(Fmt.Culture))
            });

            if (entry?.Gpu != null || exit?.Gpu != null)
                Table(sb, "Placa de vídeo", entry, exit, new (string, Func<BenchReport, string?>)[]
                {
                    ("Modelo", r => r.Gpu?.Model.Or("—")),
                    ("Temperatura ociosa", r => Num(r.Gpu?.IdleTemp, " °C")),
                    ("Temperatura máxima", r => Num(r.Gpu?.MaxTemp, " °C"))
                });

            Disks(sb, entry, exit);

            if (entry?.Battery != null || exit?.Battery != null)
                Table(sb, "Bateria", entry, exit, new (string, Func<BenchReport, string?>)[]
                {
                    ("Desgaste", r => Num(r.Battery?.WearPct, "%"))
                });

            Table(sb, "Windows", entry, exit, new (string, Func<BenchReport, string?>)[]
            {
                ("DISM", r => BenchFields.DismLabel(r.Windows.Dism) + Code(r.Windows.Dism, r.Windows.DismCode)),
                ("SFC", r => BenchFields.SfcLabel(r.Windows.Sfc) + Code(r.Windows.Sfc, r.Windows.SfcCode)),
                ("Telas azuis nos últimos 7 dias", r => r.Windows.BlueScreens7d.ToString(Fmt.Culture)),
                ("Duração da verificação", r => Seconds(r.Windows.DurationS)),
                ("Resumo", r => r.Windows.Summary.Or("—"))
            });

            ExtrasSections(sb, extras);

            sb.Append("<p class=\"foot\">Gerado pelo Compuword Optimizer").Append(last != null && last.AppVersion.Length > 0 ? " " + Esc(last.AppVersion) : "")
              .Append(" · www.compuword.com.br</p>\n</body>\n</html>\n");
            return sb.ToString();
        }

        // ---------- seções ----------

        private static void Verdicts(StringBuilder sb, BenchReport? entry, BenchReport? exit)
        {
            sb.Append("<div class=\"verdicts\">\n");
            foreach (var (report, name) in new[] { (entry, "Entrada"), (exit, "Saída") })
            {
                sb.Append("<div class=\"phase\">\n<h2>").Append(name);
                if (report != null && BenchFields.GlpiDate(report.CreatedAt) is { } when)
                    sb.Append(" <small>").Append(Esc(when)).Append("</small>");
                sb.Append("</h2>\n");
                if (report == null) { sb.Append("<p class=\"muted\">Esta fase não foi executada.</p>\n</div>\n"); continue; }
                var (cls, label) = report.Verdict.Result switch
                {
                    "aprovado" => ("ok", "Aprovado"),
                    "atencao" => ("warn", "Atenção"),
                    "reprovado" => ("bad", "Reprovado"),
                    _ => ("muted", "Não avaliado")
                };
                sb.Append("<p><span class=\"badge ").Append(cls).Append("\">").Append(label).Append("</span></p>\n");
                if (report.Verdict.Reasons.Count > 0)
                {
                    sb.Append("<ul>\n");
                    foreach (var reason in report.Verdict.Reasons) sb.Append("<li>").Append(Esc(reason)).Append("</li>\n");
                    sb.Append("</ul>\n");
                }
                sb.Append("</div>\n");
            }
            sb.Append("</div>\n");
        }

        private static void Table(StringBuilder sb, string title, BenchReport? entry, BenchReport? exit,
            IEnumerable<(string Label, Func<BenchReport, string?> Value)> rows)
        {
            sb.Append("<h2>").Append(Esc(title)).Append("</h2>\n<table>\n<tr><th></th><th>Entrada</th><th>Saída</th></tr>\n");
            foreach (var (label, value) in rows)
                Row(sb, label, entry == null ? null : value(entry), exit == null ? null : value(exit));
            sb.Append("</table>\n");
        }

        /// <summary>Cada disco vira uma tabela própria; o mesmo disco (pela série) compara entrada e saída.</summary>
        private static void Disks(StringBuilder sb, BenchReport? entry, BenchReport? exit)
        {
            var keys = new List<string>();
            foreach (var report in new[] { entry, exit })
                foreach (var d in report?.Disks ?? Enumerable.Empty<BenchDisk>())
                    if (!keys.Contains(Key(d))) keys.Add(Key(d));
            foreach (var key in keys)
            {
                var a = entry?.Disks.FirstOrDefault(d => Key(d) == key);
                var b = exit?.Disks.FirstOrDefault(d => Key(d) == key);
                var any = b ?? a!;
                sb.Append("<h2>Disco: ").Append(Esc(any.Model.Or("sem modelo")));
                if (any.Kind.Length > 0) sb.Append(" <small>(").Append(Esc(any.Kind)).Append(")</small>");
                sb.Append("</h2>\n<table>\n<tr><th></th><th>Entrada</th><th>Saída</th></tr>\n");
                foreach (var (label, value) in new (string, Func<BenchDisk, string?>)[]
                {
                    ("Série", d => d.Serial.Or("—")),
                    ("Horas ligadas", d => d.Hours is { } h ? Fmt.Number(h) + " h" : null),
                    ("SMART", d => d.Smart.Verdict),
                    ("Vida usada", d => d.Smart.LifeUsedPct is { } life ? life + "%" : null),
                    ("Setores realocados", d => d.Smart.Reallocated.ToString(Fmt.Culture)),
                    ("Setores pendentes", d => d.Smart.Pending.ToString(Fmt.Culture)),
                    ("Setores incorrigíveis", d => d.Smart.Uncorrectable.ToString(Fmt.Culture)),
                    ("Erros de CRC", d => d.Smart.Crc.ToString(Fmt.Culture)),
                    ("Self-test curto", d => d.SelfTest),
                    ("Temperatura máxima", d => Num(d.MaxTemp, " °C")),
                    ("Leitura", d => Num(d.ReadMBs, " MB/s")),
                    ("Escrita", d => Num(d.WriteMBs, " MB/s")),
                    ("Blocos lentos na varredura", d => d.SurfaceSlow?.ToString(Fmt.Culture)),
                    ("Blocos ilegíveis na varredura", d => d.SurfaceUnreadable?.ToString(Fmt.Culture))
                })
                    Row(sb, label, a == null ? null : value(a), b == null ? null : value(b));
                sb.Append("</table>\n");
            }
        }

        /// <summary>A parte 2 do atendimento (um valor por atendimento, não por fase): resumos e a ficha da OS.</summary>
        private static void ExtrasSections(StringBuilder sb, BenchExtras? extras)
        {
            if (extras == null) return;
            var filled = new List<(string Label, string? Value)>
            {
                ("Bateria (desgaste)", extras.BatteryWearPct is { } wear ? Num(wear, "%") : null),
                ("Bateria (ciclos de carga)", extras.BatteryCycles?.ToString(Fmt.Culture)),
                ("BitLocker", extras.BitLocker),
                ("Portas e conectores", extras.Ports),
                ("Backup", extras.Backup),
                ("Logs do Windows (hardware)", extras.EventsSummary)
            }.Where(l => l.Value != null).ToList();
            if (filled.Count > 0)
            {
                sb.Append("<h2>Atendimento</h2>\n<table>\n");
                foreach (var (label, value) in filled)
                    sb.Append("<tr><th>").Append(Esc(label)).Append("</th><td colspan=\"2\">").Append(Esc(value!)).Append("</td></tr>\n");
                sb.Append("</table>\n");
            }
            if (extras.SpecText is { Length: > 0 } spec)
                sb.Append("<h2>Ficha técnica</h2>\n<pre>").Append(Esc(spec)).Append("</pre>\n");
            if (extras.NotebookText is { Length: > 0 } notebook)
                sb.Append("<h2>Checklist do notebook</h2>\n<pre>").Append(Esc(notebook)).Append("</pre>\n");
            if (extras.SmartFull is { Length: > 0 } smart)
                sb.Append("<h2>SMART completo <small>todos os atributos; o valor normalizado deve ficar acima do limite</small></h2>\n<pre>")
                  .Append(Esc(smart)).Append("</pre>\n");
        }

        // ---------- tijolos ----------

        private static string Key(BenchDisk d) => d.Serial.Length > 0 ? d.Serial : d.Model;

        private static void Row(StringBuilder sb, string label, string? a, string? b)
        {
            if (a == null && b == null) return;
            sb.Append("<tr><th>").Append(Esc(label)).Append("</th><td>").Append(Esc(a ?? "—"))
              .Append("</td><td>").Append(Esc(b ?? "—")).Append("</td></tr>\n");
        }

        private static string? Num(double? value, string unit) =>
            value is { } v ? v.ToString(Math.Abs(v) < 100 ? "0.#" : "#,0", Fmt.Culture) + unit : null;

        private static string Seconds(double s) => s <= 0 ? "—" : Fmt.Duration(TimeSpan.FromSeconds(s));

        /// <summary>O código de saída só aparece quando a ferramenta rodou e algo deu errado.</summary>
        private static string Code(string token, int code) =>
            token == "nao_rodou" || code == 0 ? "" : " (código " + Fmt.Code(code) + ")";

        private static string Esc(string s)
        {
            var sb = new StringBuilder(s.Length + 8);
            foreach (var c in s)
                sb.Append(c switch { '&' => "&amp;", '<' => "&lt;", '>' => "&gt;", '"' => "&quot;", _ => c.ToString() });
            return sb.ToString();
        }

        // A paleta é a do próprio CMOptimizer (tema claro): Accent #0A7A90, Ok #14845A,
        // Attention #E09A2B, Critical #DB5A4A, AccentSoft #CFEAF0 — o relatório sai com a cara da casa.
        private const string Css = @"
body { font-family: 'Segoe UI', sans-serif; max-width: 860px; margin: 24px auto; padding: 0 16px; color: #1a1a1a; }
h1 { font-size: 22px; color: #0A7A90; border-bottom: 2px solid #0A7A90; padding-bottom: 8px; }
h2 { font-size: 16px; margin: 22px 0 6px; color: #0A7A90; }
h2 small { color: #666; font-weight: normal; font-size: 12px; }
.meta { line-height: 1.6; }
.muted { color: #666; }
a { color: #0A7A90; }
.verdicts { display: flex; gap: 16px; flex-wrap: wrap; }
.phase { flex: 1; min-width: 240px; border: 1px solid #9ED3DF; border-radius: 8px; padding: 4px 14px 10px; }
.phase h2 { margin-top: 8px; }
.badge { display: inline-block; padding: 3px 12px; border-radius: 12px; color: #fff; font-weight: 600; }
.badge.ok { background: #14845A; } .badge.warn { background: #E09A2B; } .badge.bad { background: #DB5A4A; }
.badge.muted { background: #888; }
table { border-collapse: collapse; width: 100%; font-size: 13px; }
th, td { border: 1px solid #BFDFE7; padding: 5px 10px; text-align: left; vertical-align: top; }
tr > th:first-child { width: 40%; background: #EAF5F8; font-weight: 600; }
tr:first-child th { background: #CFEAF0; color: #073A44; }
ul { margin: 6px 0; padding-left: 20px; }
pre { background: #F2F8FA; border: 1px solid #BFDFE7; border-radius: 6px; padding: 10px 12px; font-size: 12px; white-space: pre-wrap; }
.foot { color: #888; font-size: 12px; margin-top: 28px; border-top: 1px solid #BFDFE7; padding-top: 8px; }
@media print { body { margin: 0; } .phase { break-inside: avoid; } }
";
    }
}
