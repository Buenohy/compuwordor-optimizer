using System;
using System.Security.Cryptography;
using System.Text;

namespace CMOptimizer.Core
{
    /// <summary>
    /// Guarda um texto secreto protegido pelo Windows (DPAPI): só a mesma conta, neste PC, consegue abrir.
    /// </summary>
    internal static class Secret
    {
        private static readonly byte[] Salt = Encoding.UTF8.GetBytes("CMOptimizer");

        public static string Protect(string text) =>
            Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(text), Salt, DataProtectionScope.CurrentUser));

        /// <summary>Nulo se não houver nada guardado ou se veio de outra conta ou de outro PC.</summary>
        public static string? Open(string? stored)
        {
            if (string.IsNullOrEmpty(stored)) return null;
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored!), Salt, DataProtectionScope.CurrentUser)); }
            catch (Exception ex) when (ex is CryptographicException or FormatException) { Log.Warn("Segredo guardado não abriu: " + ex.Message); return null; }
        }
    }
}
