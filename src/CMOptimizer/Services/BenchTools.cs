using System;
using System.IO;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>
    /// Acha uma ferramenta do kit da bancada (smartctl, memtest_vulkan) na pasta ferramentas-bancada,
    /// direto nela ou numa subpasta. Nada é baixado: ferramenta ausente devolve nulo e a corrida segue sem ela.
    /// </summary>
    internal static class BenchTools
    {
        public static string? Find(string toolsFolder, string exeName)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(toolsFolder) || !Directory.Exists(toolsFolder)) return null;
                var direct = Path.Combine(toolsFolder, exeName);
                if (File.Exists(direct)) return direct;
                foreach (var sub in Directory.EnumerateDirectories(toolsFolder))
                {
                    var inside = Path.Combine(sub, exeName);
                    if (File.Exists(inside)) return inside;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn("Ferramentas da bancada: " + ex.Message);
            }
            return null;
        }
    }
}
