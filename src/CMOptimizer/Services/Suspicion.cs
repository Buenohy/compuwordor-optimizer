using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>Um sinal de que o programa aberto pode não ser o que parece.</summary>
    public sealed class Oddity
    {
        public Level Level { get; }
        public string Text { get; }
        /// <summary>Continua valendo mesmo que nenhum antivírus acuse o arquivo.</summary>
        public bool Strong { get; }
        public Oddity(Level level, string text, bool strong) { Level = level; Text = text; Strong = strong; }
    }

    /// <summary>
    /// Procura processos estranhos sem internet: nome de programa do Windows fora do lugar, nome quase igual, arquivo que finge
    /// ser documento, assinatura quebrada e programa sem assinatura em pasta incomum.
    /// </summary>
    internal static class Suspicion
    {
        // Programas do Windows cujos nomes os vírus mais copiam. Todos moram na pasta do Windows.
        private static readonly HashSet<string> Windows = new(StringComparer.OrdinalIgnoreCase)
        {
            "svchost", "lsass", "csrss", "smss", "wininit", "winlogon", "services", "dwm", "explorer", "taskhostw", "taskhost", "spoolsv", "RuntimeBroker", "conhost", "dllhost", "rundll32",
            "fontdrvhost", "sihost", "ctfmon", "SearchIndexer", "WmiPrvSE", "audiodg", "Taskmgr", "userinit", "LogonUI", "lsm", "regsvr32", "mshta", "wscript", "cscript"
        };
        // Nomes curtos ou comuns demais ficam de fora daqui: "service.exe" existe em muito programa honesto.
        private static readonly string[] Copied = { "svchost", "lsass", "csrss", "winlogon", "wininit", "explorer", "taskhostw", "spoolsv", "runtimebroker", "conhost", "dllhost", "rundll32" };
        private const string Documents = "pdf|docx?|xlsx?|pptx?|jpe?g|png|gif|txt|csv|zip|rar|mp[34]|avi|mkv|html?";

        internal sealed class Places
        {
            public string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows), Profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                Roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Shared = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Public = Environment.GetEnvironmentVariable("PUBLIC") ?? @"C:\Users\Public", Temp = Path.GetTempPath().TrimEnd('\\');
        }

        private static Places? _here;

        public static Oddity? Of(string path, SignInfo sign, Places? places = null)
        {
            var p = places ?? (_here ??= new Places());
            string file = Path.GetFileName(path), name = Path.GetFileNameWithoutExtension(path), folder = Path.GetDirectoryName(path) ?? "";
            bool Inside(string dir) => dir.Length > 0 && (path.StartsWith(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));
            bool vouched = sign.State is SignState.Microsoft or SignState.Signed;

            if (Regex.IsMatch(file, $@"\.({Documents})\s*\.(exe|scr|com|pif)$", RegexOptions.IgnoreCase)) return new Oddity(Level.Critical, "Finge ser um documento: " + file, true);
            if (path.Has(@"\$Recycle.Bin\")) return new Oddity(Level.Critical, "Aberto de dentro da Lixeira", true);
            if (sign.State != SignState.Microsoft && Windows.Contains(name) && !Inside(p.Windows)) return new Oddity(Level.Critical, $"Usa o nome de {name}.exe, do Windows, mas está em outra pasta", true);
            if (!vouched && Copied.FirstOrDefault(c => Close(name.ToLowerInvariant(), c)) is { } real) return new Oddity(Level.Critical, $"Nome quase igual a {real}.exe, do Windows", true);
            if (sign.State == SignState.Broken) return new Oddity(Level.Attention, "O arquivo mudou depois de assinado", true);
            // Sem resposta sobre a assinatura não dá para suspeitar do lugar.
            if (sign.State != SignState.Unsigned) return null;

            if (Inside(p.Temp) || Inside(Path.Combine(p.Windows, "Temp"))) return new Oddity(Level.Attention, "Sem assinatura e aberto da pasta temporária", false);
            if (Path.GetExtension(file).ToLowerInvariant() is ".scr" or ".pif" or ".com" && Inside(p.Profile)) return new Oddity(Level.Attention, "Sem assinatura e com uma extensão incomum", false);
            // Um programa solto nestas pastas, fora de uma pasta própria, é raro.
            if (new[] { p.Roaming, p.Local, p.Shared, p.Public, p.Profile, p.Windows, Path.Combine(p.Windows, "System32"), Path.GetPathRoot(p.Windows) ?? "" }.Any(d => folder.TrimEnd('\\').Same(d.TrimEnd('\\'))) || Inside(p.Public))
                return new Oddity(Level.Attention, "Sem assinatura, numa pasta em que programas não costumam ficar", false);
            return null;
        }

        /// <summary>Uma letra trocada, a mais, a menos ou fora de ordem; 0 no lugar de o e 1 no lugar de l também contam.</summary>
        internal static bool Close(string name, string real)
        {
            if (name == real || Math.Abs(name.Length - real.Length) > 1) return false;
            if (name.Replace('0', 'o').Replace('1', 'l') == real || name.Replace('1', 'i') == real) return true;
            int i = 0;
            while (i < name.Length && i < real.Length && name[i] == real[i]) i++;
            string a = name.Substring(i), b = real.Substring(i);
            if (a.Length == b.Length) return a.Substring(1) == b.Substring(1) || (a.Length > 1 && a[0] == b[1] && a[1] == b[0] && a.Substring(2) == b.Substring(2));
            return a.Length > b.Length ? a.Substring(1) == b : a == b.Substring(1);
        }
    }
}
