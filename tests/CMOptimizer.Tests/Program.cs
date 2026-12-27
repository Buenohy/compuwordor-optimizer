using System;
using System.IO;

namespace CMOptimizer.Tests
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            // Pasta própria: os testes nunca encostam no histórico nem nas configurações de verdade.
            var data = Path.Combine(Path.GetTempPath(), "cmoptimizer-testes-" + Guid.NewGuid().ToString("N"));
            Environment.SetEnvironmentVariable("CMOPTIMIZER_DADOS", data);
            try { return new NUnitLite.AutoRun().Execute(args); }
            finally { try { Directory.Delete(data, true); } catch { } }
        }
    }
}
