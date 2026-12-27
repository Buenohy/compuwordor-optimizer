using System;
using System.Linq;
using System.Runtime.InteropServices;

namespace CMOptimizer.Core
{
    /// <summary>Como cumprimentar quem está no PC.</summary>
    internal static class Person
    {
        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)] private static extern int NetUserGetInfo(string? server, string user, int level, out IntPtr buffer);
        [DllImport("netapi32.dll")] private static extern int NetApiBufferFree(IntPtr buffer);

        private static string? _name;

        /// <summary>O primeiro nome da pessoa ou vazio, quando a conta só tem um nome genérico.</summary>
        public static string FirstName => _name ??= First(FullName(), Environment.UserName);

        private static string FullName()
        {
            try
            {
                // Nível 10: usuário, comentário, comentário do usuário e nome completo, quatro textos.
                if (NetUserGetInfo(null, Environment.UserName, 10, out var p) != 0) return "";
                try { return Marshal.PtrToStringUni(Marshal.ReadIntPtr(p, 3 * IntPtr.Size)) ?? ""; } finally { NetApiBufferFree(p); }
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return ""; }
        }

        private static readonly string[] Generic = { "user", "usuario", "usuário", "admin", "administrador", "administrator", "home", "pc", "casa", "owner", "dono", "root", "note", "notebook", "desktop", "cliente", "teste", "test", "guest", "convidado", "suporte", "conta", "windows", "office", "escritorio", "escritório" };

        internal static string First(string full, string account)
        {
            foreach (var text in new[] { full, account })
            {
                var word = text.Trim().Split(' ', '.', '_', '-')[0];
                if (word.Length < 2 || !word.All(char.IsLetter) || Generic.Contains(word.ToLowerInvariant())) continue;
                return char.ToUpper(word[0], Fmt.Culture) + (word.Skip(1).All(char.IsUpper) ? word.Substring(1).ToLower(Fmt.Culture) : word.Substring(1));
            }
            return "";
        }

        public static string Greeting(DateTime now) => (now.Hour < 5 ? "Boa noite" : now.Hour < 12 ? "Bom dia" : now.Hour < 18 ? "Boa tarde" : "Boa noite") + (FirstName.Length > 0 ? ", " + FirstName : "");
    }
}
