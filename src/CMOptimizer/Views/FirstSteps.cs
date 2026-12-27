using System.Collections.Generic;
using System.Linq;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views
{
    /// <summary>"Comece por aqui": o que vale fazer na primeira semana com o app. Cada passo se marca quando a pessoa faz.</summary>
    public sealed class FirstStep
    {
        public string Id { get; }
        public string Title { get; }
        public string Page { get; }
        public string Icon { get; }
        public bool IsDone => AppSettings.Current.FirstSteps.Contains(Id);
        private FirstStep(string id, string title, string page, string icon) { Id = id; Title = title; Page = page; Icon = icon; }

        public static readonly FirstStep[] All =
        {
            new("ponto", "Criar um ponto de restauração", "backups", "floppy-disk"),
            new("turbo", "Aplicar o Turbo", "turbo", "engine"),
            new("limpeza", "Fazer a primeira limpeza", "limpeza", "broom"),
            new("windows", "Remover os apps que você não pediu", "aplicativos/windows", "package"),
            new("dns", "Achar o DNS mais rápido", "rede", "wifi-high"),
            new("jogo", "Ligar o Modo Jogo", "jogo/jogos", "game-controller")
        };
    }

    internal static class FirstSteps
    {
        /// <summary>Quem só trabalha no PC não precisa do passo dos jogos, e antes do Windows 10 não havia apps instalados por ele.</summary>
        public static List<FirstStep> List => FirstStep.All.Where(s => (s.Id != "jogo" || AppSettings.Current.Goal != "trabalho") && (s.Id != "windows" || AppServices.Current.Windows.Is10)).ToList();

        public static void Done(string id)
        {
            var s = AppSettings.Current;
            if (s.FirstSteps.Contains(id)) return;
            s.FirstSteps.Add(id);
            s.Save();
        }
    }
}
