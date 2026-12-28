using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>
    /// O "Limpar vestígios" da bancada: o que o atendimento deixa no PC do cliente sai — o driver de
    /// sensores (quem chama cuida disso), a pasta de dados do app fora do kit e, quando o kit foi
    /// copiado para o PC, a própria cópia. As pastas somem depois que o app fecha, por um apagador
    /// que espera a saída; o pendrive nunca é apagado.
    /// </summary>
    internal static class BenchCleanup
    {
        /// <summary>As pastas que o apagador vai remover depois que o app fechar, já com as guardas.</summary>
        public static List<string> Targets()
        {
            var list = new List<string>();
            var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CMOptimizer");
            if (Directory.Exists(local)) list.Add(local);
            var kit = Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar);
            if (CopiedKit(kit)) list.Add(kit);
            return list;
        }

        /// <summary>
        /// Um kit copiado para o PC do cliente: a pasta tem o exe do app, não é a raiz de um drive e
        /// não está em drive removível (o pendrive da bancada fica como está).
        /// </summary>
        internal static bool CopiedKit(string folder)
        {
            try
            {
                var full = Path.GetFullPath(folder);
                var root = Path.GetPathRoot(full);
                if (root == null || string.Equals(full.TrimEnd(Path.DirectorySeparatorChar), root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)) return false;
                if (new DriveInfo(root).DriveType is not (DriveType.Fixed or DriveType.Ram)) return false;
                return File.Exists(Path.Combine(full, Path.GetFileName(AppPaths.Exe)));
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { return false; }
        }

        /// <summary>Dispara o apagador: ele espera o app sair e remove as pastas, sem janela.</summary>
        public static void WipeAfterExit(IEnumerable<string> folders)
        {
            var wipes = folders.Select(f => $"rd /s /q \"{f.TrimEnd(Path.DirectorySeparatorChar)}\"").ToList();
            if (wipes.Count == 0) return;
            var line = "/d /c ping -n 6 127.0.0.1 >nul & " + string.Join(" & ", wipes);
            Log.Info("Bancada: limpeza agendada de " + wipes.Count + " pasta(s) após a saída.");
            Process.Start(new ProcessStartInfo(Path.Combine(Runner.System32, "cmd.exe"), line)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                // Fora das pastas que vão sumir, para o próprio apagador não as segurar.
                WorkingDirectory = Path.GetTempPath()
            })?.Dispose();
        }
    }
}
