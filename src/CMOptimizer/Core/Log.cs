using System;
using System.IO;
using System.Linq;
using System.Text;

namespace CMOptimizer.Core
{
    /// <summary>Registro simples em arquivo: um por dia, guarda os últimos 14.</summary>
    public static class Log
    {
        private static readonly object Gate = new();
        private static bool _cleaned;

        public static void Info(string message) => Write("INFO ", message);
        public static void Warn(string message) => Write("AVISO", message);

        public static void Error(string message, Exception? ex = null) =>
            Write("ERRO ", ex == null ? message : message + Environment.NewLine + ex);

        private static void Write(string level, string message)
        {
            try
            {
                lock (Gate)
                {
                    Directory.CreateDirectory(AppPaths.Logs);
                    if (!_cleaned) { _cleaned = true; Cleanup(); }
                    var file = Path.Combine(AppPaths.Logs, $"cmoptimizer-{DateTime.Now:yyyy-MM-dd}.log");
                    File.AppendAllText(file, $"{DateTime.Now:HH:mm:ss.fff} {level} {message}{Environment.NewLine}", Encoding.UTF8);
                }
            }
            catch
            {
                // Registro nunca pode derrubar o app.
            }
        }

        private static void Cleanup()
        {
            foreach (var old in new DirectoryInfo(AppPaths.Logs).GetFiles("cmoptimizer-*.log")
                         .OrderByDescending(f => f.Name).Skip(14))
            {
                try { old.Delete(); } catch { }
            }
        }
    }
}
