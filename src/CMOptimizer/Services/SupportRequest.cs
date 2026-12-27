using System;
using System.Linq;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Text;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>Quem está pedindo suporte e de qual computador.</summary>
    public sealed class SupportRequest
    {
        public string Name { get; set; } = "";
        public string Phone { get; set; } = "";
        public bool IsCompany { get; set; }
        public string Company { get; set; } = "";
        public string Machine { get; set; } = Environment.MachineName;
        public string Windows { get; set; } = "";

        /// <summary>O que falta para poder enviar, ou nulo se está tudo certo.</summary>
        public string? Problem() =>
            Name.Trim().Length < 2 ? "Escreva seu nome." :
            PhoneNumber.Digits(Phone) == null ? "Confira o telefone: precisa do DDD e do número." : null;

        /// <summary>Mensagem que já aparece escrita na conversa do WhatsApp.</summary>
        public string Message()
        {
            var sb = new StringBuilder("Olá! Preciso de suporte.\n\n");
            sb.Append("Nome: ").Append(Name.Trim()).Append('\n');
            sb.Append("Telefone: ").Append(PhoneNumber.Format(Phone)).Append('\n');
            if (!IsCompany) sb.Append("Atendimento: individual\n");
            else sb.Append("Atendimento: empresa").Append(Company.Trim().Length > 0 ? " (" + Company.Trim() + ")" : "").Append('\n');
            sb.Append("Computador: ").Append(Machine);
            if (Windows.Length > 0) sb.Append(", ").Append(Windows);
            return sb.ToString();
        }

        /// <summary>
        /// Abre a conversa com a mensagem pronta: no WhatsApp instalado, se houver, ou no navegador.
        /// O WhatsApp não deixa um programa enviar sozinho; quem toca em Enviar é a pessoa.
        /// </summary>
        public bool OpenWhatsApp()
        {
            var text = Uri.EscapeDataString(Message());
            if (HasWhatsApp() && Runner.TryOpen($"whatsapp://send?phone={Compuword.WhatsApp}&text={text}")) return true;
            return Runner.TryOpen($"https://wa.me/{Compuword.WhatsApp}?text={text}");
        }

        /// <summary>Tanto o WhatsApp da Store quanto o antigo registram o endereço "whatsapp:" no Windows.</summary>
        private static bool HasWhatsApp()
        {
            try { using var k = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey("whatsapp"); return k?.GetValue("URL Protocol") != null; }
            catch (Exception ex) { Log.Warn("Procurar o WhatsApp: " + ex.Message); return false; }
        }
    }

    /// <summary>Telefones do jeito que as pessoas digitam: "11 94003-6763", "(11)940036763", "+55 11 94003 6763".</summary>
    public static class PhoneNumber
    {
        /// <summary>Número com o código do país, só dígitos; nulo se faltar ou sobrar algo.</summary>
        public static string? Digits(string text)
        {
            var d = new string(text.Where(c => c is >= '0' and <= '9').ToArray());
            if (text.TrimStart().StartsWith("+") && !d.StartsWith("55")) return d.Length is >= 8 and <= 15 ? d : null; // fora do Brasil
            d = d.TrimStart('0');
            if (d.Length is 12 or 13 && d.StartsWith("55")) d = d.Substring(2);
            bool ok = d.Length is 10 or 11 && d[0] != '0' && d[1] != '0' && (d.Length == 10 || d[2] == '9');
            return ok ? "55" + d : null;
        }

        public static string Format(string text)
        {
            var d = Digits(text);
            if (d == null) return text.Trim();
            if (!d.StartsWith("55") || d.Length is not (12 or 13)) return "+" + d;
            var number = d.Substring(4);
            return $"({d.Substring(2, 2)}) {number.Substring(0, number.Length - 4)}-{number.Substring(number.Length - 4)}";
        }
    }

    /// <summary>
    /// Abre o chamado na fila de atividades do CRM. Envia um POST em JSON para Compuword.CrmUrl e espera 201 com {"numero": "1234"}.
    /// </summary>
    internal static class Crm
    {
        [DataContract]
        internal sealed class Ticket
        {
            [DataMember(Name = "origem", Order = 0)] public string Source { get; set; } = "CMOptimizer";
            [DataMember(Name = "nome", Order = 1)] public string Name { get; set; } = "";
            [DataMember(Name = "telefone", Order = 2)] public string Phone { get; set; } = "";
            [DataMember(Name = "tipo", Order = 3)] public string Kind { get; set; } = "";
            [DataMember(Name = "empresa", Order = 4)] public string Company { get; set; } = "";
            [DataMember(Name = "computador", Order = 5)] public string Machine { get; set; } = "";
            [DataMember(Name = "windows", Order = 6)] public string Windows { get; set; } = "";
            [DataMember(Name = "versao_app", Order = 7)] public string Version { get; set; } = "";
            [DataMember(Name = "criado_em", Order = 8)] public string Created { get; set; } = "";
        }

        [DataContract]
        internal sealed class Answer { [DataMember(Name = "numero")] public string? Number { get; set; } }

        public static bool Connected => Compuword.CrmUrl.Length > 0;

        internal static Ticket From(SupportRequest r) => new()
        {
            Name = r.Name.Trim(), Phone = PhoneNumber.Digits(r.Phone) ?? r.Phone.Trim(), Kind = r.IsCompany ? "empresa" : "individual", Company = r.IsCompany ? r.Company.Trim() : "",
            Machine = r.Machine, Windows = r.Windows, Version = AppPaths.Version, Created = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture)
        };

        /// <summary>Devolve o número do chamado (vazio se o CRM não informar). Lança erro se o CRM não aceitar.</summary>
        public static Task<string> Open(SupportRequest request) => Open(request, Compuword.CrmUrl);

        internal static async Task<string> Open(SupportRequest request, string url)
        {
            using var http = Web.Client(TimeSpan.FromSeconds(20));
            using var body = new StringContent(Json.Write(From(request)), new UTF8Encoding(false), "application/json");
            using var answer = await http.PostAsync(url, body).ConfigureAwait(false);
            var text = await answer.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (!answer.IsSuccessStatusCode) throw new HttpRequestException($"O CRM respondeu {(int)answer.StatusCode}.");
            try { return Json.Read<Answer>(text)?.Number ?? ""; }
            catch (SerializationException) { return ""; }
        }
    }
}
