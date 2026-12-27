// Tipos que o compilador C# atual espera e que o .NET Framework 4.8 não traz.
namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit { }
}

namespace CMOptimizer
{
    using System;
    using System.Collections.Generic;

    internal static class Extensions
    {
        public static bool Has(this string? text, string value) =>
            text != null && text.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>Só o fim de um texto longo, onde os programas costumam dizer o que deu errado.</summary>
        public static string Tail(this string text, int max) => text.Length <= max ? text : "…" + text.Substring(text.Length - max);

        public static bool Same(this string? a, string? b) =>
            string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        public static string Or(this string? text, string fallback) =>
            string.IsNullOrWhiteSpace(text) ? fallback : text!;

        public static TValue? Find<TKey, TValue>(this IDictionary<TKey, TValue> map, TKey key) where TValue : class =>
            map.TryGetValue(key, out var v) ? v : null;

        public static int Clamp(this int value, int min, int max) => value < min ? min : value > max ? max : value;
        public static double Clamp(this double value, double min, double max) => value < min ? min : value > max ? max : value;
    }
}
