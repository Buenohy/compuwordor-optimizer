using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>
    /// Monta o nome que o computador recebe no GLPI, na nomenclatura da bancada:
    /// os_14181_adriana_DESKTOP-OS15EOH — nº da OS, pessoa (e empresa, quando entra)
    /// e, por último, o nome original da máquina, intacto para não se perder a referência.
    /// </summary>
    internal static class BenchNaming
    {
        public static string Compose(string ticket, string person, string company, string hostname)
        {
            var parts = new List<string>();
            var digits = Digits(ticket);
            if (digits.Length > 0) parts.Add("os_" + digits);
            if (Slug(person) is { Length: > 0 } p) parts.Add(p);
            if (Slug(company) is { Length: > 0 } c) parts.Add(c);
            if (hostname.Trim() is { Length: > 0 } host) parts.Add(host);
            return string.Join("_", parts);
        }

        /// <summary>Só os dígitos do nº da OS: "OS nº 14.181" vira "14181".</summary>
        internal static string Digits(string s) => string.Concat(s.Where(char.IsDigit));

        /// <summary>
        /// "João D'Ávila" vira "joao d'avila": minúsculas e sem acento, do jeito que os nomes vivem no
        /// GLPI. Diferente do Slug, preserva espaços e pontuação — é para texto digitado, não para arquivo.
        /// </summary>
        internal static string PlainLower(string text)
        {
            string formD;
            // Colagem com UTF-16 quebrado (surrogate sem par) faz o Normalize lançar: não pode derrubar
            // o TextChanged de quem digita. Minúsculas ainda saem; o resultado segue estável (idempotente).
            try { formD = text.Normalize(NormalizationForm.FormD); }
            catch (ArgumentException) { return text.ToLowerInvariant(); }
            var sb = new StringBuilder(text.Length);
            foreach (var c in formD)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString().Normalize(NormalizationForm.FormC);
        }

        /// <summary>Minúsculas sem acento; o que não é letra nem número vira um hífen só.</summary>
        internal static string Slug(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (var c in s.Normalize(NormalizationForm.FormD).ToLowerInvariant())
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                if (c is (>= 'a' and <= 'z') or (>= '0' and <= '9')) sb.Append(c);
                else if (sb.Length > 0 && sb[sb.Length - 1] != '-') sb.Append('-');
            }
            return sb.ToString().Trim('-');
        }
    }

    /// <summary>Identidade desta máquina: a dupla série + UUID que o GLPI usa para casar o inventário.</summary>
    internal static class BenchMachine
    {
        public static string Hostname => Environment.MachineName;

        public static string Serial() =>
            PcInfo.Useful(Wmi.Query(@"root\cimv2", "SELECT SerialNumber FROM Win32_BIOS").FirstOrDefault()?.Text("SerialNumber"));

        public static string Uuid()
        {
            var u = Wmi.Query(@"root\cimv2", "SELECT UUID FROM Win32_ComputerSystemProduct").FirstOrDefault()?.Text("UUID") ?? "";
            // Placa sem UUID gravado vem como FFFF..., 0000... ou o enchimento conhecido: não serve para casar.
            return u.Trim('-', 'F', 'f', '0').Length == 0 || u.Same("03000200-0400-0500-0006-000700080009") ? "" : u;
        }
    }
}
