using System;
using System.IO;

namespace CMOptimizer.Core
{
    /// <summary>Separa o programa dos argumentos em comandos guardados no Registro.</summary>
    public static class CommandLine
    {
        public static (string Exe, string Args) Split(string? command, Func<string, bool>? exists = null)
        {
            exists ??= File.Exists;
            var c = Environment.ExpandEnvironmentVariables(command ?? "").Trim();
            if (c.Length == 0) return ("", "");
            if (c[0] == '"')
            {
                var end = c.IndexOf('"', 1);
                return end < 0 ? (c.Trim('"'), "") : (c.Substring(1, end - 1), c.Substring(end + 1).Trim());
            }
            // Sem aspas e com espaços no caminho: C:\Program Files\App\app.exe /quiet
            for (int i = c.IndexOf(' '); i > 0; i = c.IndexOf(' ', i + 1))
            {
                var candidate = c.Substring(0, i);
                if (EndsAsProgram(candidate) || exists(candidate)) return (candidate, c.Substring(i + 1).Trim());
                if (exists(candidate + ".exe")) return (candidate + ".exe", c.Substring(i + 1).Trim());
            }
            if (EndsAsProgram(c) || exists(c)) return (c, "");
            var s = c.IndexOf(' ');
            return s < 0 ? (c, "") : (c.Substring(0, s), c.Substring(s + 1).Trim());
        }

        private static bool EndsAsProgram(string p) =>
            p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ||
            p.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".com", StringComparison.OrdinalIgnoreCase);

        /// <summary>Completa nomes soltos como "rundll32.exe" com a pasta do sistema.</summary>
        public static string FullPath(string exe)
        {
            if (exe.Length == 0 || exe.IndexOf('\\') >= 0) return exe;
            foreach (var dir in new[] { Runner.System32, Environment.GetFolderPath(Environment.SpecialFolder.Windows) })
            {
                var p = Path.Combine(dir, exe);
                if (File.Exists(p)) return p;
                if (File.Exists(p + ".exe")) return p + ".exe";
            }
            return exe;
        }
    }
}
