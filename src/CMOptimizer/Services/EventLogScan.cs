using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Linq;
using System.Security;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>Uma linha crua do log, já reduzida ao que o agrupamento usa.</summary>
    internal readonly struct EventRow
    {
        public EventRow(string provider, int id, int level, DateTime when, string message)
        {
            Provider = provider;
            Id = id;
            Level = level;
            When = when;
            Message = message;
        }

        public string Provider { get; }
        public int Id { get; }
        /// <summary>Escala do próprio Windows: 1 crítico, 2 erro, 3 aviso.</summary>
        public int Level { get; }
        public DateTime When { get; }
        public string Message { get; }
    }

    /// <summary>Eventos repetidos somados numa linha: o técnico lê "disk 153: 12×", não 12 entradas.</summary>
    internal sealed class EventGroup
    {
        public string Provider = "";
        public int Id;
        /// <summary>"Crítico"/"Erro"/"Aviso" — o pior visto no grupo.</summary>
        public string Level = "";
        public int Count;
        public DateTime First, Last;
        /// <summary>1ª linha da mensagem mais recente, até ~200 caracteres.</summary>
        public string Sample = "";
        /// <summary>Explicação para o técnico quando o evento costuma indicar hardware; null = "outros".</summary>
        public string? Hint;
    }

    internal sealed class DumpFile
    {
        public string Path = "";
        public DateTime When;
        public long SizeBytes;
    }

    /// <summary>A aba "Logs do Windows" da bancada: erros e avisos de System+Application agrupados,
    /// com curadoria dos que indicam problema de hardware.</summary>
    internal static class EventLogScan
    {
        /// <summary>Teto por log: a bancada quer um retrato rápido, não perícia.</summary>
        private const int EventCap = 5000;
        private const int GroupCap = 200;
        private const int SampleCap = 200;

        private const string BlueScreenHint = "Tela azul — o código do erro está na mensagem";
        private const string PortResetHint = "Reset de porta de armazenamento — geralmente cabo ou disco ruim";
        private const string TdrHint = "O driver de vídeo travou e se recuperou (TDR)";

        private static readonly char[] LineBreaks = { '\r', '\n' };

        // Casa por provider (contém, sem maiúsculas) + id. O 1001 de tela azul entra com dois nomes porque o
        // Visualizador mostra "BugCheck", mas o ProviderName gravado é "Microsoft-Windows-WER-SystemErrorReporting".
        private static readonly (string Provider, int[] Ids, string Text)[] Curated =
        {
            ("WHEA-Logger", new[] { 1, 16, 17, 18, 19, 46, 47 }, "Erro de hardware de verdade (CPU, memória ou PCIe) — investigar antes de entregar"),
            ("Kernel-Power", new[] { 41 }, "O PC desligou sem avisar (travamento, energia ou botão)"),
            ("eventlog", new[] { 6008 }, "Desligamento inesperado registrado pelo Windows"),
            ("BugCheck", new[] { 1001 }, BlueScreenHint),
            ("WER-SystemErrorReporting", new[] { 1001 }, BlueScreenHint),
            ("disk", new[] { 7, 11, 51, 153 }, "O disco deu erro de leitura/escrita — conferir SMART e cabo"),
            ("Ntfs", new[] { 55, 98, 130, 140 }, "Corrupção no sistema de arquivos — rodar chkdsk e conferir o disco"),
            ("volmgr", new[] { 161 }, "Falha ao gravar o despejo de memória (disco ou controladora)"),
            ("storahci", new[] { 129 }, PortResetHint),
            ("stornvme", new[] { 129 }, PortResetHint),
            ("iaStor", new[] { 129 }, PortResetHint),
            ("Display", new[] { 4101 }, TdrHint),
            ("nvlddmkm", new[] { 4101 }, TdrHint),
            ("amdwddmg", new[] { 4101 }, TdrHint),
            ("igfx", new[] { 4101 }, TdrHint),
            ("Kernel-General", new[] { 1 }, "O relógio do sistema foi corrigido — se repetir a cada boot, conferir a bateria da placa-mãe"),
            ("Application Error", new[] { 1000 }, "Programa quebrou (não é hardware; olhar qual)"),
            ("Application Hang", new[] { 1002 }, "Programa travou (não é hardware; olhar qual)")
        };

        /// <summary>Erros e avisos de System+Application dos últimos N dias, já agrupados.</summary>
        public static List<EventGroup> Read(int days)
        {
            var rows = new List<EventRow>();
            var ms = days * 86400000L;
            // Formatar a mensagem é o caro (metadados do provider; exceção quando ele foi desinstalado) e o
            // grupo usa só a do evento mais novo: lendo de trás para a frente, formata uma por chave e pronto.
            // O teto também fica certo: estourou a janela, caem os eventos velhos, não os recentes.
            var seen = new HashSet<(string, int)>();
            foreach (var log in new[] { "System", "Application" })
            {
                try
                {
                    var query = new EventLogQuery(log, PathType.LogName,
                        $"*[System[(Level=1 or Level=2 or Level=3) and TimeCreated[timediff(@SystemTime) <= {ms}]]]")
                    { ReverseDirection = true };
                    using var reader = new EventLogReader(query);
                    var taken = 0;
                    for (var e = reader.ReadEvent(); e != null && taken < EventCap; e = reader.ReadEvent())
                        using (e)
                        {
                            taken++;
                            var provider = e.ProviderName ?? "";
                            var message = "";
                            if (seen.Add((provider.ToLowerInvariant(), e.Id)))
                                try { message = e.FormatDescription() ?? ""; }
                                catch (EventLogException) { } // provider desinstalado deixa o evento sem texto
                            rows.Add(new EventRow(provider, e.Id, (int)(e.Level ?? 3), e.TimeCreated ?? DateTime.MinValue, message));
                        }
                }
                // Log corrompido ou sem permissão não derruba a aba: segue com o que leu.
                catch (EventLogException ex) { Log.Warn($"Logs do Windows ({log}): {ex.Message}"); }
                catch (UnauthorizedAccessException ex) { Log.Warn($"Logs do Windows ({log}): {ex.Message}"); }
            }
            return Group(rows);
        }

        /// <summary>Junta eventos iguais (provider sem maiúsculas + id). Pura, para os testes.</summary>
        internal static List<EventGroup> Group(IEnumerable<EventRow> rows)
        {
            var groups = new List<EventGroup>();
            foreach (var same in rows.GroupBy(r => (r.Provider.ToLowerInvariant(), r.Id)))
            {
                var ordered = same.OrderBy(r => r.When).ToList();
                var newest = ordered[ordered.Count - 1];
                // O Read só formata a mensagem de um evento por chave: vale a mais nova que veio com texto.
                var sample = newest.Message;
                if (sample.Length == 0) sample = ordered.FindLast(r => r.Message.Length > 0).Message ?? "";
                groups.Add(new EventGroup
                {
                    Provider = newest.Provider,
                    Id = newest.Id,
                    Level = ordered.Min(r => r.Level) switch { 1 => "Crítico", 2 => "Erro", _ => "Aviso" },
                    Count = ordered.Count,
                    First = ordered[0].When,
                    Last = newest.When,
                    Sample = FirstLine(sample),
                    Hint = Hint(newest.Provider, newest.Id)
                });
            }
            // Primeiro o que a curadoria conhece; dentro de cada bloco, o mais repetido.
            return groups.OrderByDescending(g => g.Hint != null).ThenByDescending(g => g.Count).Take(GroupCap).ToList();
        }

        /// <summary>A curadoria: explica os eventos que costumam indicar hardware; null = "outros".</summary>
        internal static string? Hint(string provider, int id)
        {
            foreach (var (name, ids, text) in Curated)
                if (provider.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0 && Array.IndexOf(ids, id) >= 0)
                    return text;
            return null;
        }

        /// <summary>Despejos de tela azul deixados no disco, do mais novo ao mais velho.</summary>
        public static List<DumpFile> Minidumps()
        {
            var dumps = new List<DumpFile>();
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            try
            {
                var folder = new DirectoryInfo(Path.Combine(windows, "Minidump"));
                if (folder.Exists)
                    foreach (var file in folder.GetFiles("*.dmp"))
                        dumps.Add(new DumpFile { Path = file.FullName, When = file.LastWriteTime, SizeBytes = file.Length });
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or SecurityException)
            {
                Log.Warn("Minidump: " + ex.Message);
            }
            try
            {
                var memory = new FileInfo(Path.Combine(windows, "MEMORY.DMP"));
                if (memory.Exists)
                    dumps.Add(new DumpFile { Path = memory.FullName, When = memory.LastWriteTime, SizeBytes = memory.Length });
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or SecurityException)
            {
                Log.Warn("MEMORY.DMP: " + ex.Message);
            }
            return dumps.OrderByDescending(d => d.When).ToList();
        }

        /// <summary>Só os grupos curados, para caber numa linha de relatório: "WHEA-Logger 18: 3×; disk 153: 12×".</summary>
        public static string Summary(IReadOnlyList<EventGroup> groups) =>
            string.Join("; ", groups.Where(g => g.Hint != null).Select(g => $"{g.Provider} {g.Id}: {g.Count}×"));

        /// <summary>O cabeçalho de um grupo, o mesmo na tela e no texto copiado.</summary>
        internal static string Head(EventGroup g) => $"{g.Provider} {g.Id} — {g.Count}× ({g.Level}) · {Span(g)}";

        internal static string Span(EventGroup g) =>
            g.First.Date == g.Last.Date
                ? g.Last.ToString("dd/MM", Fmt.Culture)
                : g.First.ToString("dd/MM", Fmt.Culture) + " a " + g.Last.ToString("dd/MM", Fmt.Culture);

        /// <summary>O mesmo conteúdo da aba em texto, para colar no chamado ou mandar ao cliente.</summary>
        public static string AsText(List<EventGroup> groups, List<DumpFile> dumps, int days)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"Logs do Windows — últimos {days} dias — {DateTime.Now.ToString("dd/MM/yyyy HH:mm", Fmt.Culture)}");
            foreach (var (title, part) in new[] { ("Sinais de hardware", groups.Where(g => g.Hint != null)), ("Outros erros e avisos", groups.Where(g => g.Hint == null)) })
            {
                var list = part.ToList();
                if (list.Count == 0) continue;
                sb.AppendLine().AppendLine(title);
                foreach (var g in list)
                {
                    sb.AppendLine("  " + Head(g));
                    if (g.Hint is { } hint) sb.AppendLine("    " + hint);
                    if (g.Sample.Length > 0) sb.AppendLine("    " + g.Sample);
                }
            }
            if (dumps.Count > 0)
            {
                sb.AppendLine().AppendLine("Despejos de tela azul");
                foreach (var d in dumps) sb.AppendLine($"  {d.Path} — {Fmt.Bytes(d.SizeBytes)} — {d.When.ToString("dd/MM/yyyy HH:mm", Fmt.Culture)}");
            }
            return sb.ToString();
        }

        private static string FirstLine(string message)
        {
            var cut = message.IndexOfAny(LineBreaks);
            var line = (cut >= 0 ? message.Substring(0, cut) : message).Trim();
            return line.Length > SampleCap ? line.Substring(0, SampleCap) : line;
        }
    }
}
