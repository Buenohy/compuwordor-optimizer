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

        /// <summary>A marca de um kit de verdade: o lançador que todo kit carrega ao lado do exe.</summary>
        private const string KitMark = "bancada.bat";

        /// <summary>Os itens que um kit copiado deixa no PC. A limpeza apaga SÓ estes, nunca a pasta por inteiro: arquivo novo no kit\ entra nesta lista.</summary>
        private static readonly string[] KitFiles = { KitMark, "LEIA-ME-KIT.txt" };
        private static readonly string[] KitFolders = { "ferramentas-bancada", "dados" };

        /// <summary>
        /// Um kit copiado para o PC do cliente: a pasta tem o exe do app E a marca do kit (bancada.bat),
        /// não é a raiz de um drive e não está em drive removível (o pendrive da bancada fica como está).
        /// Só o exe solto numa pasta qualquer (Área de Trabalho, Downloads) NÃO conta: ali moram
        /// documentos do cliente, e apagar a pasta seria perda definitiva.
        /// </summary>
        internal static bool CopiedKit(string folder)
        {
            try
            {
                var full = Path.GetFullPath(folder);
                var root = Path.GetPathRoot(full);
                if (root == null || string.Equals(full.TrimEnd(Path.DirectorySeparatorChar), root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)) return false;
                if (new DriveInfo(root).DriveType is not (DriveType.Fixed or DriveType.Ram)) return false;
                return File.Exists(Path.Combine(full, Path.GetFileName(AppPaths.Exe))) &&
                    File.Exists(Path.Combine(full, KitMark));
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { return false; }
        }

        /// <summary>
        /// Os comandos que removem uma pasta da lista. A pasta de dados do app é nossa e sai inteira.
        /// A pasta do kit copiado pode ser uma pasta do cliente (alguém solta os arquivos na Área de
        /// Trabalho): saem só os itens conhecidos do kit, e o "rd" final, sem /s, só remove a pasta
        /// se ela ficou vazia — documentos que estiverem do lado ficam onde estão.
        /// </summary>
        private static IEnumerable<string> WipeCommands(string folder)
        {
            var f = folder.TrimEnd(Path.DirectorySeparatorChar);
            if (!CopiedKit(f))
            {
                yield return $"rd /s /q \"{f}\"";
                yield break;
            }
            var files = KitFiles.Append(Path.GetFileName(AppPaths.Exe))
                .Select(name => $"\"{Path.Combine(f, name)}\"");
            yield return "del /f /q " + string.Join(" ", files);
            foreach (var sub in KitFolders) yield return $"rd /s /q \"{Path.Combine(f, sub)}\"";
            yield return $"rd \"{f}\"";
        }

        /// <summary>Dispara o apagador: ele espera o app sair e remove as pastas, sem janela.</summary>
        public static void WipeAfterExit(IEnumerable<string> folders)
        {
            var list = folders.ToList();
            var wipes = list.SelectMany(WipeCommands).ToList();
            if (wipes.Count == 0) return;
            var line = "/d /c ping -n 6 127.0.0.1 >nul & " + string.Join(" & ", wipes);
            Log.Info("Bancada: limpeza agendada de " + list.Count + " pasta(s) após a saída.");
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
