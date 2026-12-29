using System;
using System.IO;
using System.Linq;
using System.Text;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>O que o CMOptimizer fez neste PC, em um texto para guardar ou mandar para o suporte.</summary>
    public static class RecordExport
    {
        public static string Build(AppServices s)
        {
            var b = new StringBuilder();
            b.AppendLine($"Registro do Compuword Optimizer {AppPaths.Version} {AppPaths.Arch}, Compuword");
            b.AppendLine($"PC {Environment.MachineName}, {s.Windows.Name} (compilação {s.Windows.FullBuild})");
            b.AppendLine("Salvo em " + DateTime.Now.ToString("g", Fmt.Culture)).AppendLine();

            var changes = s.History.Records;
            b.AppendLine($"Mudanças no Windows em vigor: {changes.Count}");
            foreach (var r in changes)
            {
                b.AppendLine($"  {r.Date.ToString("g", Fmt.Culture)}  {r.Title}");
                foreach (var x in r.Steps.Where(x => !x.IsKey)) b.AppendLine($"      {x.Hive}\\{x.Path}, {(x.Name.Length == 0 ? "(padrão)" : x.Name)}: {Show(x.OldKind, x.OldData)} para {Show(x.NewKind, x.NewData)}");
                foreach (var x in r.Steps.Where(x => x.IsKey)) b.AppendLine($"      {x.Hive}\\{x.Path}: chave {(x.NewKeyExists ? "criada" : "apagada")}");
                if (r.CustomKind != null) b.AppendLine($"      {r.CustomKind} {r.CustomTarget}: {r.CustomOld} para {r.CustomNew}".Replace("  ", " "));
            }
            b.AppendLine();

            var care = s.Care.History;
            b.AppendLine($"Otimização automática: {Fmt.Count(care.Count, "ação", "ações")}");
            foreach (var e in care) b.AppendLine($"  {e.Date.ToString("g", Fmt.Culture)}  {e.Reason}. {e.Result.TrimEnd('.')}.");
            b.AppendLine();

            var games = s.Game.History;
            b.AppendLine($"Modo Jogo: {Fmt.Count(games.Count, "partida", "partidas")}");
            foreach (var g in games) b.AppendLine($"  {g.Date.ToString("g", Fmt.Culture)}  {g.Name}, {Fmt.Duration(TimeSpan.FromMinutes(g.Minutes))}");
            return b.ToString();
        }

        // Os valores binários ficam fora: são longos e não dizem nada a quem lê.
        private static string Show(string? kind, string? data) => kind == null ? "(não existia)" : kind == "Binary" ? "(dados)" : data is not { Length: > 0 } ? "(vazio)" : data.Length > 120 ? data.Substring(0, 120) + "..." : data;

        /// <summary>Grava na Área de Trabalho sem passar por cima de outro registro. Devolve o caminho.</summary>
        public static string Save(string text, string name)
        {
            var dir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (dir.Length == 0 || !Directory.Exists(dir)) dir = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var file = Path.Combine(dir, $"{name} {DateTime.Now:yyyy-MM-dd}.txt");
            for (int i = 2; File.Exists(file); i++) file = Path.Combine(dir, $"{name} {DateTime.Now:yyyy-MM-dd} ({i}).txt");
            File.WriteAllText(file, text, new UTF8Encoding(true));
            return file;
        }
    }
}
