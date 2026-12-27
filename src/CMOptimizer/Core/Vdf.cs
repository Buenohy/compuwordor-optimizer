using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace CMOptimizer.Core
{
    /// <summary>
    /// Arquivos de texto da Steam: nomes e valores entre aspas, com blocos entre chaves. Guarda onde cada valor está no
    /// texto, para trocar só ele e deixar o resto do arquivo intacto.
    /// </summary>
    internal sealed class Vdf
    {
        public string Name = "";
        /// <summary>Nulo quando é um bloco.</summary>
        public string? Value;
        public int Start, Length;
        /// <summary>Num bloco, a posição logo depois da chave que abre.</summary>
        public int Inside;
        public readonly List<Vdf> Items = new();

        public Vdf? this[string name] => Items.FirstOrDefault(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase));
        public string Text(string name) => this[name]?.Value ?? "";

        /// <summary>Desce por vários blocos; nulo se um deles não existir.</summary>
        public Vdf? At(params string[] path) { var v = this; foreach (var p in path) { v = v?[p]; if (v == null) return null; } return v; }

        public static Vdf Parse(string text)
        {
            var root = new Vdf();
            var open = new Stack<Vdf>();
            open.Push(root);
            string? name = null;
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (c == '/' && i + 1 < text.Length && text[i + 1] == '/') { while (i < text.Length && text[i] != '\n') i++; continue; }
                if (c == '{')
                {
                    var block = new Vdf { Name = name ?? "", Inside = i + 1 };
                    name = null;
                    open.Peek().Items.Add(block);
                    open.Push(block);
                    i++;
                    continue;
                }
                if (c == '}') { if (open.Count == 1) throw new FormatException("Fecha um bloco que não abriu."); open.Pop(); name = null; i++; continue; }
                int start = c == '"' ? i + 1 : i;
                var word = new StringBuilder();
                if (c == '"')
                {
                    i++;
                    while (true)
                    {
                        if (i >= text.Length) throw new FormatException("Texto sem aspas no fim.");
                        if (text[i] == '\\' && i + 1 < text.Length) { word.Append(text[i + 1] switch { 'n' => '\n', 't' => '\t', var x => x }); i += 2; continue; }
                        if (text[i] == '"') break;
                        word.Append(text[i++]);
                    }
                }
                else while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] is not ('{' or '}' or '"')) word.Append(text[i++]);
                int end = i;
                if (c == '"') i++;
                if (name == null) { name = word.ToString(); continue; }
                open.Peek().Items.Add(new Vdf { Name = name, Value = word.ToString(), Start = start, Length = end - start });
                name = null;
            }
            if (open.Count != 1) throw new FormatException("Bloco sem fim.");
            return root;
        }

        /// <summary>O mesmo texto com um valor trocado. Cria o valor, e os blocos do caminho, quando não existem.</summary>
        public static string Put(string text, string value, params string[] path)
        {
            var at = Parse(text);
            int depth = 0;
            for (; depth < path.Length - 1; depth++) { if (at[path[depth]] is not { Value: null } next) break; at = next; }
            if (depth == path.Length - 1 && at[path[depth]] is { Value: not null } old) return text.Substring(0, old.Start) + value + text.Substring(old.Start + old.Length);
            if (depth == 0) throw new FormatException("O arquivo não tem o bloco " + path[0] + ".");
            var sb = new StringBuilder("\n");
            for (int d = depth; d < path.Length - 1; d++) sb.Append('\t', d).Append('"').Append(path[d]).Append("\"\n").Append('\t', d).Append("{\n");
            sb.Append('\t', path.Length - 1).Append('"').Append(path[path.Length - 1]).Append("\"\t\t\"").Append(value).Append('"');
            for (int d = path.Length - 2; d >= depth; d--) sb.Append('\n').Append('\t', d).Append('}');
            return text.Insert(at.Inside, sb.ToString());
        }
    }
}
