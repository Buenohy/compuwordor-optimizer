using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>Um volume como o BitLocker o vê. Os códigos são os crus do Win32_EncryptableVolume.</summary>
    internal sealed class BitLockerVolume
    {
        public string Letter = "";
        /// <summary>0 desligada, 1 ligada, 2 desconhecido (volume trancado, por exemplo).</summary>
        public int Protection;
        /// <summary>0 descriptografado, 1 criptografado, 2 criptografando, 3 descriptografando, 4/5 pausado.</summary>
        public int Conversion;
        /// <summary>Quanto já andou, só enquanto a conversão está em andamento.</summary>
        public int? EncryptionPct;
        /// <summary>0 nenhum, 3/4 AES, 6/7 XTS-AES, 5 no próprio disco, 1/2 AES+difusor antigos.</summary>
        public int Method;
        /// <summary>Tipos dos protetores: 1 TPM, 3 senha numérica de recuperação, 8 frase-senha...</summary>
        public List<int> Protectors = new();
    }

    /// <summary>O que a leitura conseguiu: Windows sem o recurso, sem direito de perguntar, ou os volumes.</summary>
    internal sealed class BitLockerStatus
    {
        public bool Supported;
        public bool AdminNeeded;
        public List<BitLockerVolume> Volumes = new();
    }

    /// <summary>
    /// Estado do BitLocker por volume, SÓ LEITURA: nada aqui liga, desliga nem mexe em chave.
    /// Fala direto com o WMI porque os dados vêm de métodos, que o Wmi.Query não cobre.
    /// </summary>
    internal static class BitLockerInfo
    {
        private const string Scope = @"root\cimv2\Security\MicrosoftVolumeEncryption";

        public static BitLockerStatus Read()
        {
            var r = new BitLockerStatus { Supported = true };
            try
            {
                foreach (var volume in Search("SELECT * FROM Win32_EncryptableVolume"))
                    using (volume)
                    {
                        // Partições de recuperação aparecem sem letra e não dizem nada à pessoa.
                        var letter = (Convert.ToString(volume["DriveLetter"]) ?? "").Trim();
                        if (letter.Length == 0) continue;
                        var v = new BitLockerVolume { Letter = letter, Protection = ToInt(volume["ProtectionStatus"]) };
                        Fill(volume, v);
                        r.Volumes.Add(v);
                    }
                r.Volumes.Sort((a, b) => string.CompareOrdinal(a.Letter, b.Letter));
            }
            catch (ManagementException ex) when (ex.ErrorCode is ManagementStatus.InvalidNamespace or ManagementStatus.InvalidClass)
            {
                r.Supported = false; // edição do Windows sem BitLocker (Home, por exemplo): o espaço WMI nem existe
                Log.Warn("BitLocker: esta edição do Windows não tem o recurso (" + ex.Message.Trim() + ")");
            }
            catch (Exception ex) when (IsDenied(ex))
            {
                r.AdminNeeded = true; // o recurso existe, mas só administrador pode perguntar
                Log.Warn("BitLocker: a consulta precisa de administrador.");
            }
            catch (Exception ex) when (ex is ManagementException or COMException) { Log.Warn("BitLocker: " + ex.Message.Trim()); }
            return r;
        }

        /// <summary>
        /// A senha numérica de recuperação do volume, ou nulo quando não há ou não dá para ler.
        /// Chamada à parte porque é segredo: a tela só pede sob clique e ela NUNCA vai para o Log.
        /// </summary>
        public static string? RecoveryPassword(string letter)
        {
            if (Normalize(letter) is not { } drive) return null;
            try
            {
                foreach (var volume in Search($"SELECT * FROM Win32_EncryptableVolume WHERE DriveLetter = '{drive}'"))
                    using (volume)
                    {
                        using var found = Invoke(volume, "GetKeyProtectors", p => p["KeyProtectorType"] = 3u); // 3 = senha numérica
                        if (found?["VolumeKeyProtectorID"] is not string[] ids) continue;
                        foreach (var id in ids)
                        {
                            using var r = Invoke(volume, "GetKeyProtectorNumericalPassword", p => p["VolumeKeyProtectorID"] = id);
                            if (Convert.ToString(r?["NumericalPassword"]) is { Length: > 0 } password) return password;
                        }
                    }
            }
            catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or COMException)
            {
                Log.Warn($"BitLocker, senha de recuperação de {drive}: {Reason(ex)}");
            }
            return null;
        }

        /// <summary>"C: ativo (XTS-AES-128, TPM) · D: desligado". Lista vazia vira "nenhum volume".</summary>
        public static string Summary(IReadOnlyList<BitLockerVolume> volumes) =>
            volumes.Count == 0 ? "nenhum volume" : string.Join(" · ", volumes.Select(VolumeLine));

        // ---------- mapeadores puros, para a tela e os testes ----------

        internal static string ProtectionWord(int p) => p switch { 0 => "desligado", 1 => "ativo", _ => "desconhecido" };

        internal static string MethodWord(int m) => m switch
        {
            0 => "",
            1 => "AES-128 com difusor",
            2 => "AES-256 com difusor",
            3 => "AES-128",
            4 => "AES-256",
            5 => "criptografia do próprio disco",
            6 => "XTS-AES-128",
            7 => "XTS-AES-256",
            _ => "desconhecido",
        };

        internal static string ProtectorWord(int t) => t switch
        {
            1 => "TPM",
            2 => "chave USB",
            3 => "senha de recuperação",
            4 => "TPM+PIN",
            5 => "TPM+chave",
            6 => "TPM+PIN+chave",
            7 => "certificado",
            8 => "frase-senha",
            10 => "conta do domínio",
            _ => "desconhecido",
        };

        /// <summary>
        /// O disco ainda carrega dado criptografado: proteção ligada, criptografado por inteiro (mesmo
        /// suspensa, com a chave em claro), convertendo em qualquer direção ou pausado. É o aviso de
        /// "confira a chave de recuperação antes de mexer".
        /// </summary>
        internal static bool HoldsEncryptedData(BitLockerVolume v) => v.Protection == 1 || v.Conversion is >= 1 and <= 5;

        /// <summary>O pedaço de um volume no resumo. Conversão andando fala mais alto que o estado parado.</summary>
        internal static string VolumeLine(BitLockerVolume v)
        {
            if (v.Conversion is >= 2 and <= 5)
            {
                var doing = v.Conversion switch { 2 => "criptografando", 3 => "descriptografando", _ => "pausado" };
                return v.Letter + " " + doing + (v.EncryptionPct is { } pct ? $" ({pct}%)" : "");
            }
            var details = new List<string>();
            if (v.Protection == 1)
            {
                if (MethodWord(v.Method) is { Length: > 0 } method) details.Add(method);
                details.AddRange(v.Protectors.Select(ProtectorWord));
            }
            return v.Letter + " " + ProtectionWord(v.Protection) + (details.Count > 0 ? " (" + string.Join(", ", details) + ")" : "");
        }

        // ---------- conversa com o WMI ----------

        /// <summary>Enumeração direta, sem o Wmi.Query: aqui é preciso o objeto vivo para chamar métodos e separar os erros.</summary>
        private static IEnumerable<ManagementObject> Search(string query)
        {
            using var searcher = new ManagementObjectSearcher(new ManagementScope(Scope), new ObjectQuery(query),
                new EnumerationOptions { Timeout = TimeSpan.FromSeconds(15), ReturnImmediately = true, Rewindable = false });
            using var results = searcher.Get();
            foreach (ManagementBaseObject o in results) yield return (ManagementObject)o;
        }

        /// <summary>Completa o volume com o que os métodos WMI contam. O que falhar fica no padrão: a ficha nunca quebra.</summary>
        private static void Fill(ManagementObject volume, BitLockerVolume v)
        {
            using (var r = Invoke(volume, "GetConversionStatus"))
                if (r != null)
                {
                    v.Conversion = ToInt(r["ConversionStatus"]);
                    // O percentual só interessa durante a conversão; parado, seria o óbvio 0 ou 100.
                    if (v.Conversion is >= 2 and <= 5) v.EncryptionPct = ToInt(r["EncryptionPercentage"]);
                }
            using (var r = Invoke(volume, "GetEncryptionMethod"))
                if (r != null) v.Method = ToInt(r["EncryptionMethod"]);
            using (var r = Invoke(volume, "GetKeyProtectors", p => p["KeyProtectorType"] = 0u)) // 0 = todos os tipos
                if (r?["VolumeKeyProtectorID"] is string[] ids)
                    foreach (var id in ids)
                    {
                        using var t = Invoke(volume, "GetKeyProtectorType", p => p["VolumeKeyProtectorID"] = id);
                        if (t != null) v.Protectors.Add(ToInt(t["KeyProtectorType"]));
                    }
        }

        /// <summary>Chama um método do volume. Recusa ou erro viram nulo com aviso, nunca exceção para cima.</summary>
        private static ManagementBaseObject? Invoke(ManagementObject volume, string method, Action<ManagementBaseObject>? arguments = null)
        {
            try
            {
                ManagementBaseObject? args = null;
                if (arguments != null)
                {
                    args = volume.GetMethodParameters(method);
                    arguments(args);
                }
                using (args)
                {
                    var result = volume.InvokeMethod(method, args, null);
                    var ok = result?["ReturnValue"] switch { uint u => u == 0, int i => i == 0, _ => false };
                    if (ok) return result;
                    result?.Dispose(); // volume trancado ou método que a versão não tem: quem chamou preenche o que deu
                    return null;
                }
            }
            catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or COMException)
            {
                Log.Warn($"BitLocker, {method}: {Reason(ex)}");
            }
            return null;
        }

        private static string Reason(Exception ex) =>
            ex is UnauthorizedAccessException ? "precisa de administrador." : ex.Message.Trim();

        private static bool IsDenied(Exception ex) =>
            ex is UnauthorizedAccessException
                or ManagementException { ErrorCode: ManagementStatus.AccessDenied }
                or COMException { HResult: unchecked((int)0x80070005) or unchecked((int)0x80041003) };

        /// <summary>"c" ou "C:" viram "C:"; qualquer outra coisa é recusada antes de entrar na consulta WQL.</summary>
        private static string? Normalize(string letter)
        {
            var t = (letter ?? "").Trim();
            return t.Length > 0 && t[0] is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') ? char.ToUpperInvariant(t[0]) + ":" : null;
        }

        private static int ToInt(object? value)
        {
            try { return Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture); }
            catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException) { return 0; }
        }
    }
}
