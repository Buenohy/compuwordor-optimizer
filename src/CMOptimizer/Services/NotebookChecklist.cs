using System;
using System.Collections.Generic;
using System.Linq;

namespace CMOptimizer.Services
{
    /// <summary>
    /// Preenche o checklist físico do notebook (o texto de <see cref="SpecSheet.NotebookText"/>):
    /// a aba Notebook grava "item: estado — observação" linha a linha, sem perder o que o técnico
    /// tiver editado à mão nas outras linhas.
    /// </summary>
    internal static class NotebookChecklist
    {
        /// <summary>
        /// Troca o valor da linha que começa com "item:" (sem diferenciar maiúsculas); se a linha
        /// não existe, acrescenta ao final. Valor vazio deixa o texto como está.
        /// </summary>
        public static string Apply(string text, string item, string value)
        {
            if (value.Length == 0) return text;
            var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
            var prefix = item + ":";
            var i = lines.FindIndex(l => l.TrimStart().StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
            var line = prefix + " " + value;
            if (i >= 0) lines[i] = line;
            else
            {
                if (lines.Count > 0 && lines[lines.Count - 1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
                lines.Add(line);
            }
            return string.Join(Environment.NewLine, lines) + Environment.NewLine;
        }

        /// <summary>"OK — com riscos leves" / "com defeito" / "não tem": estado mais observação, quando houver.</summary>
        public static string Verdict(string state, string notes) =>
            notes.Trim().Length > 0 ? state + " — " + notes.Trim() : state;

        /// <summary>Aplica vários itens de uma vez, na ordem dada.</summary>
        public static string ApplyAll(string text, IEnumerable<(string Item, string Value)> items) =>
            items.Aggregate(text, (t, pair) => Apply(t, pair.Item, pair.Value));
    }
}
