using System;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>
    /// Abre o CMOptimizer na bandeja quando a pessoa entra no Windows. Instalado para todos, quem abre é uma entrada do
    /// instalador que vale para o PC inteiro, e a escolha de cada pessoa fica nas configurações dela.
    /// </summary>
    public static class AutoStart
    {
        private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        private const string Name = "CMOptimizer";

        private static string Command => "\"" + AppPaths.Exe + "\" --bandeja";

        private static bool ForEveryone(IRegistryStore reg) =>
            reg.GetText(Hive.LocalMachine, Run, Name) != null && StartupService.IsApproved(reg.Get(Hive.LocalMachine, Approved, Name));

        public static bool IsOn(IRegistryStore reg, AppSettings s) =>
            (ForEveryone(reg) && s.StartWithWindows) || (reg.GetText(Hive.CurrentUser, Run, Name) != null && StartupService.IsApproved(reg.Get(Hive.CurrentUser, Approved, Name)));

        public static void Set(IRegistryStore reg, AppSettings s, bool on)
        {
            s.StartWithWindows = on;
            if (on && !ForEveryone(reg))
            {
                reg.Set(Hive.CurrentUser, Run, Name, RegValue.S(Command));
                reg.DeleteValue(Hive.CurrentUser, Approved, Name); // tira um "desligado" antigo do Gerenciador de Tarefas
            }
            else reg.DeleteValue(Hive.CurrentUser, Run, Name);
        }

        /// <summary>
        /// O app é portátil: se a pessoa mudou o .exe de pasta, corrige o caminho; se o de antes ainda existe (o instalado, por
        /// exemplo), quem abre com o Windows continua sendo ele, a não ser que seja de uma versão mais velha que esta. E se
        /// passou a existir a entrada que vale para todos, a dela sai, para o app não abrir duas vezes.
        /// </summary>
        public static void FixPath(IRegistryStore reg) => FixPath(reg, f => AutoCare.IsSettled(AppPaths.Exe) && AppPaths.IsOlder(f));

        internal static void FixPath(IRegistryStore reg, Func<string, bool> replaces)
        {
            var now = reg.GetText(Hive.CurrentUser, Run, Name);
            if (now == null) return;
            if (ForEveryone(reg)) reg.DeleteValue(Hive.CurrentUser, Run, Name);
            else if (now != Command && CommandLine.Split(now).Exe is var file && (!System.IO.File.Exists(file) || replaces(file))) reg.Set(Hive.CurrentUser, Run, Name, RegValue.S(Command));
        }
    }
}
