using System;
using System.Collections.Generic;
using System.Linq;

namespace CMOptimizer.Core
{
    /// <summary>
    /// Valor do Registro que guarda várias opções num texto só: "SwapEffectUpgradeEnable=1;VRROptimizeEnable=0;". Cada
    /// ajuste é dono apenas da opção dele; desfazer um não pode levar o outro junto.
    /// </summary>
    internal static class SharedText
    {
        private static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase) { "DirectXUserGlobalSettings" };

        public static bool Is(ChangeStep s) => !s.IsKey && Names.Contains(s.Name);

        private static List<(string Name, string Value)> Split(string? text) =>
            (text ?? "").Split(';').Select(p => p.Split(new[] { '=' }, 2)).Where(p => p.Length == 2 && p[0].Trim().Length > 0).Select(p => (p[0].Trim(), p[1].Trim())).ToList();

        private static string? Of(List<(string Name, string Value)> list, string name) =>
            list.Where(x => x.Name.Same(name)).Select(x => (string?)x.Value).FirstOrDefault();

        /// <summary>As opções que são diferentes nos dois textos.</summary>
        private static List<string> Changed(string? from, string? to)
        {
            var (a, b) = (Split(from), Split(to));
            return a.Concat(b).Select(x => x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Where(n => Of(a, n) != Of(b, n)).ToList();
        }

        /// <summary>Repete em <paramref name="text"/> a troca que leva de um texto ao outro, sem mexer nas outras opções.</summary>
        public static string Patch(string? text, string? from, string? to)
        {
            if (string.Equals(text ?? "", from ?? "", StringComparison.Ordinal)) return to ?? "";
            var (now, want) = (Split(text), Split(to));
            foreach (var name in Changed(from, to))
            {
                var at = now.FindIndex(x => x.Name.Same(name));
                if (Of(want, name) is not { } value) { if (at >= 0) now.RemoveAt(at); }
                else if (at >= 0) now[at] = (now[at].Name, value);
                else now.Add((name, value));
            }
            return string.Concat(now.Select(x => x.Name + "=" + x.Value + ";"));
        }

        /// <summary>As opções trocadas entre os dois textos continuam com o valor novo?</summary>
        public static bool Holds(string? text, string? from, string? to)
        {
            var (now, want) = (Split(text), Split(to));
            return Changed(from, to).All(n => Of(now, n) == Of(want, n));
        }
    }
}
