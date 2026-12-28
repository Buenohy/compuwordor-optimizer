using System;

namespace CMOptimizer
{
    /// <summary>
    /// Endereços da Compuword que o app usa. Para mudar um telefone, um servidor ou ligar o CRM, mexa só aqui.
    /// </summary>
    public static class Compuword
    {
        public const string Site = "https://www.compuword.com.br";
        public const string SiteName = "www.compuword.com.br";

        // ---------- suporte ----------

        /// <summary>Número com país e DDD, só dígitos, como o WhatsApp pede.</summary>
        public const string WhatsApp = "5511940036763";
        public const string WhatsAppName = "(11) 94003-6763";

        /// <summary>Servidor do GLPI que recebe o inventário, e a TAG que separa quem pediu suporte.</summary>
        public static string GlpiServer => Test("CMO_GLPI") ?? "https://app.compuword.com.br/front/inventory.php";
        public const string GlpiTag = "SuporteOS";

        /// <summary>API REST do GLPI (apirest.php), que a página Bancada usa para gravar o atendimento.</summary>
        public static string GlpiApiUrl => Test("CMO_GLPI_API") ?? "https://app.compuword.com.br/apirest.php";

        /// <summary>
        /// API do CRM que abre o chamado na fila de atividades. Vazio: o app não tenta, e o pedido segue só pelo WhatsApp.
        /// O formato do envio está em Services/SupportRequest.cs.
        /// </summary>
        public static string CrmUrl => Test("CMO_CRM") ?? "";

        // ---------- GLPI Agent ----------

        public const string AgentWingetId = "GLPI-Project.GLPI-Agent";
        /// <summary>Usado nos PCs sem winget. Ao trocar a versão, troque também o SHA-256, que o projeto publica junto do instalador.</summary>
        private const string AgentMsi64 = "https://github.com/glpi-project/glpi-agent/releases/download/1.17/GLPI-Agent-1.17-x64.msi";
        private const string AgentSha64 = "db2661a14359931a2d14ed7268f9b90763da4f2bec97b5ed8d51b9bb655d730c";
        /// <summary>O 1.7 foi o último GLPI Agent com versão para Windows de 32 bits: este não muda mais.</summary>
        private const string AgentMsi32 = "https://github.com/glpi-project/glpi-agent/releases/download/1.7.3/GLPI-Agent-1.7.3-x86.msi";
        private const string AgentSha32 = "357a51f5c0ea8f7d844b774d2960862b0b4652fb50e1b957323a3482c3564409";

        public static string AgentMsi => Test("CMO_MSI") ?? (IntPtr.Size == 8 ? AgentMsi64 : AgentMsi32);
        public static string AgentMsiSha256 => IntPtr.Size == 8 ? AgentSha64 : AgentSha32;

        // ---------- atualização do app ----------

        /// <summary>Repositório público do GitHub onde cada versão é publicada.</summary>
        public const string Repository = "compuword/cmoptimizer";
        public static string Releases => Test("CMO_ATUALIZA") ?? "https://github.com/" + Repository + "/releases";

        /// <summary>
        /// Parte pública da chave que assina as versões. O app só instala o que foi assinado com a parte privada, que fica
        /// na pasta "chave" do computador da Compuword: nem quem invadisse o GitHub conseguiria publicar um programa falso.
        /// </summary>
        public static string UpdateKey => Test("CMO_CHAVE") ??
            "<RSAKeyValue><Modulus>wDb2C6s1UOpN95P/IId8q6mKxM6s1yocZjXy6DTalDUhznvM6YA+1BfA/qwrdaeaigkr3j1a48emj3XAiSlFYS06zejg4h3H4irNFLiCvHnrk5nnmumaAKDYkMfdiEZqYe6qrMPe8IsdGnF5JZdahVweeZnHkCjnYZkpcRadEk5pRJSUeM9rqGS5jXuOLunKGIsO4HB+foJBNOoy4oVGG5ubbxKiIuCxw2f37df/qbTHCwNbMqibjB+I5OIwc7l7VWn+SMGd2pZ7EMwZZaJGwFOJAQi8oy6jCRTWE95y3sI00v9AsQIRABD+xEnzxYivCiMaB2HoEnLvB1bhSG+dRoDLM458CxrIanwnpV4/hnA9+Y15ca5Ma+s+avzC1Au3W60MLAyzeByRjsWnl7pMJnAp28tO/lcPNgq6MNir5xSfq8L3cf/QFe+xVW8izeBI+lNh6RnIP/c4gjaC7H78ZNaWxn/Eg8F1Y1CD8C0zM0rh55cCQ+0dyXSlq2TpFkVR</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";

        /// <summary>Só a versão de ensaio aceita trocar os endereços, para testar sem falar com a Compuword.</summary>
        private static string? Test(string variable)
        {
#if PREVIA
            return Environment.GetEnvironmentVariable(variable);
#else
            return null;
#endif
        }
    }
}
