using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;

namespace CMOptimizer.Core
{
    /// <summary>Pastas e arquivos do próprio CMOptimizer.</summary>
    public static class AppPaths
    {
        public static string Data { get; } = Resolve();
        public static string Logs => Path.Combine(Data, "registros");
        public static string SettingsFile => Path.Combine(Data, "configuracoes.json");
        public static string HistoryFile => Path.Combine(Data, "historico.json");
        public static string LastHealthFile => Path.Combine(Data, "ultimo-exame.json");
        public static string LastSystemCheckFile => Path.Combine(Data, "ultima-verificacao.json");
        public static string VirusTotalFile => Path.Combine(Data, "virustotal.json");
        public static string DriversFile => Path.Combine(Data, "drivers.json");
        /// <summary>Cópias dos drivers removidos: valem para o PC todo, e só administradores escrevem nela.</summary>
        public static string RemovedDrivers { get; } = Environment.GetEnvironmentVariable("CMOPTIMIZER_DADOS") is { Length: > 0 } d ? Path.Combine(d, "drivers-removidos")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "CMOptimizer", "drivers-removidos");
        public static string StartupSnapshotFile => Path.Combine(Data, "inicializacao-conhecida.json");
        public static string CareFile => Path.Combine(Data, "atividade.json");
        public static string GamesFile => Path.Combine(Data, "partidas.json");
        /// <summary>O que o Modo Jogo trocou. Só existe durante uma partida; sobrou, o app caiu no meio dela.</summary>
        public static string GameStateFile => Path.Combine(Data, "partida-em-andamento.json");
        public static string Updates => Path.Combine(Data, "atualizacao");
        public static string RegistryBackups => Path.Combine(Data, "copias-do-registro");

        /// <summary>O programa aberto. Só muda quando o portátil passa a se chamar como a versão nova.</summary>
        public static string Exe { get; internal set; } = Assembly.GetExecutingAssembly().Location;

        /// <summary>A arquitetura deste programa, como aparece no nome dos arquivos publicados.</summary>
        public static string Arch => IntPtr.Size == 8 ? "x64" : "x32";

        public static string Version
        {
            get
            {
                var v = Assembly.GetExecutingAssembly().GetName().Version;
                return v == null ? "1.0" : $"{v.Major}.{v.Minor}.{v.Build}";
            }
        }

        /// <summary>O arquivo é um CMOptimizer de versão anterior a esta?</summary>
        internal static bool IsOlder(string file)
        {
            try
            {
                var i = FileVersionInfo.GetVersionInfo(file);
                return i.OriginalFilename.Same("CMOptimizer.exe") && System.Version.TryParse(i.FileVersion, out var v) && v < Assembly.GetExecutingAssembly().GetName().Version;
            }
            catch (Exception ex) when (ex is FileNotFoundException or ArgumentException or UnauthorizedAccessException) { return false; }
        }

        private static string Resolve()
        {
            // Os testes usam uma pasta própria.
            var custom = Environment.GetEnvironmentVariable("CMOPTIMIZER_DADOS");
            var dir = !string.IsNullOrWhiteSpace(custom)
                ? custom!
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CMOptimizer");
            try { Directory.CreateDirectory(dir); } catch { /* tratado por quem grava */ }
            return dir;
        }
    }
}
