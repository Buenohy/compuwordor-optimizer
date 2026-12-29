using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    public enum GlpiProblem { BadLogin, NoRights, NotFound, Offline, Other }

    public sealed class GlpiException : Exception
    {
        public GlpiProblem Problem { get; }
        public GlpiException(GlpiProblem problem, string message, Exception? inner = null) : base(message, inner) { Problem = problem; }
    }

    public sealed class GlpiComputer
    {
        public int Id { get; internal set; }
        public string Name { get; internal set; } = "";
        public string Serial { get; internal set; } = "";
        public string Uuid { get; internal set; } = "";
    }

    public sealed class GlpiUser
    {
        public int Id { get; internal set; }
        public string Login { get; internal set; } = "";
        /// <summary>Sobrenome e nome, como o GLPI mostra; sem eles, o login.</summary>
        public string Name { get; internal set; } = "";
    }

    /// <summary>Um teste de TAG de uma regra: "é" (exato) ou "contém", sempre sem diferenciar maiúsculas.</summary>
    public sealed class TagTest
    {
        public string Pattern { get; internal set; } = "";
        public bool Exact { get; internal set; }
        internal bool Matches(string tag) => Exact
            ? tag.Trim().Equals(Pattern, StringComparison.OrdinalIgnoreCase)
            : tag.IndexOf(Pattern, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>Uma regra de importação TAG → entidade, na ordem em que o GLPI as avalia.</summary>
    public sealed class TagRoute
    {
        public string Rule { get; internal set; } = "";
        public int Ranking { get; internal set; }
        public List<TagTest> Tests { get; internal set; } = new();
        public int EntityId { get; internal set; }
        /// <summary>Caminho completo, como "Entidade raiz > Assistência Técnica > OS".</summary>
        public string Entity { get; internal set; } = "";
        /// <summary>O que mostrar na lista de escolha: o padrão da TAG (ou os padrões, quando a regra pede mais de um).</summary>
        public string Tag => string.Join(" + ", Tests.Select(t => t.Pattern));
        public bool Matches(string tag) => Tests.Count > 0 && Tests.All(t => t.Matches(tag.Trim()));
    }

    /// <summary>
    /// Sessão na API REST do GLPI (apirest.php). Abre com usuário e senha — nada de token gravado no app —
    /// e avisa o servidor ao fechar. Só o token da sessão fica na memória, e some com ela.
    /// </summary>
    public sealed class GlpiSession : IDisposable
    {
        private readonly HttpClient _http;
        private readonly string _server;
        private bool _closed;

        private GlpiSession(HttpClient http, string server) { _http = http; _server = server; }

        // Opções de busca padrão do GLPI (conferir no 11.0.14): Computador 1 nome, 2 id, 5 série, 47 UUID;
        // Usuário 1 login, 2 id, 8 ativo, 9 nome, 34 sobrenome, 20 perfil.
        private const int ComputerName = 1, ComputerId = 2, ComputerSerial = 5, ComputerUuid = 47;
        private const int UserLogin = 1, UserId = 2, UserActive = 8, UserFirstName = 9, UserRealName = 34, UserProfile = 20;
        // Condições das regras do GLPI (classe Rule): 0 = é, 2 = contém.
        private const int PatternIs = 0, PatternContains = 2;

        /// <param name="server">Endereço do apirest.php, por exemplo https://servidor/apirest.php.</param>
        /// <param name="appToken">Só quando o cliente de API do GLPI exigir um App-Token.</param>
        public static async Task<GlpiSession> Open(string server, string user, string password, string? appToken = null, CancellationToken ct = default)
        {
            var http = Web.Client(TimeSpan.FromSeconds(30));
            try
            {
                if (appToken is { Length: > 0 }) http.DefaultRequestHeaders.Add("App-Token", appToken);
                using var ask = new HttpRequestMessage(HttpMethod.Get, Url(server, "initSession"));
                ask.Headers.Authorization = new AuthenticationHeaderValue("Basic",
                    Convert.ToBase64String(Encoding.UTF8.GetBytes(user + ":" + password)));
                HttpResponseMessage r;
                try { r = await http.SendAsync(ask, ct).ConfigureAwait(false); }
                catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or TaskCanceledException)
                {
                    throw new GlpiException(GlpiProblem.Offline, "O GLPI não respondeu. Confira a rede e o endereço.", ex);
                }
                using (r)
                {
                    var text = await r.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if ((int)r.StatusCode is 401 or 403)
                        throw new GlpiException(GlpiProblem.BadLogin, "O GLPI recusou o usuário ou a senha. Digite de novo.");
                    if (!r.IsSuccessStatusCode) throw Unexpected("initSession", (int)r.StatusCode, text);
                    var token = Json.Read<SessionReply>(text)?.Token;
                    if (token is not { Length: > 0 }) throw Unexpected("initSession", (int)r.StatusCode, text);
                    http.DefaultRequestHeaders.Add("Session-Token", token);
                }
                Log.Info("GLPI: sessão aberta"); // sem usuário nem senha no registro
                return new GlpiSession(http, server);
            }
            catch
            {
                http.Dispose();
                throw;
            }
        }

        /// <summary>Encerra a sessão no servidor. O Dispose chama este aviso também, por garantia.</summary>
        public async Task Close(CancellationToken ct = default)
        {
            if (_closed) return;
            _closed = true;
            try { (await _http.GetAsync(Url(_server, "killSession"), ct).ConfigureAwait(false)).Dispose(); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                Log.Warn("GLPI: ao encerrar a sessão: " + ex.GetBaseException().Message);
            }
            Log.Info("GLPI: sessão encerrada");
        }

        public void Dispose()
        {
            if (!_closed)
            {
                try { Close().Wait(1500); }
                catch (AggregateException ex) { Log.Warn("GLPI: ao encerrar a sessão: " + ex.GetBaseException().Message); }
            }
            _http.Dispose();
        }

        // ---------- computador ----------

        /// <summary>
        /// Acha o computador pelo número de série e pelo UUID, a mesma dupla que o GLPI usa para casar inventário.
        /// Nulo: o inventário ainda não chegou (a tela pede para rodar o agente primeiro).
        /// </summary>
        public async Task<GlpiComputer?> FindComputer(string serial, string uuid, CancellationToken ct = default)
        {
            // Sem série e sem UUID não há o que casar: a busca vazia devolveria a frota inteira e o
            // filtro podia "achar" um computador alheio. Melhor nenhum do que o errado.
            if (serial.Trim().Length == 0 && uuid.Trim().Length == 0) return null;
            var path = "search/Computer?is_deleted=0&range=0-49" +
                Criterion(0, ComputerSerial, serial) + Criterion(1, ComputerUuid, uuid) +
                Display(ComputerId, ComputerName, ComputerSerial, ComputerUuid);
            var rows = Json.Read<ComputerSearch>(await Get(path, ct).ConfigureAwait(false))?.Data ?? new List<ComputerRow>();
            var found = rows.Select(r => new GlpiComputer { Id = r.Id, Name = r.Name ?? "", Serial = (r.Serial ?? "").Trim(), Uuid = (r.Uuid ?? "").Trim() })
                .Where(c => c.Serial.Equals(serial.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            return found.FirstOrDefault(c => c.Uuid.Equals(uuid.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? (found.Count == 1 && (found[0].Uuid.Length == 0 || uuid.Trim().Length == 0) ? found[0] : null);
        }

        /// <summary>
        /// Atualiza o cadastro: o nome composto da bancada e/ou o Técnico encarregado.
        /// Editar por aqui cria a trava de campo, então o próximo inventário não desfaz.
        /// </summary>
        public async Task UpdateComputer(int id, string? name = null, int? technicianId = null, CancellationToken ct = default)
        {
            var values = new List<KeyValuePair<string, object?>>();
            if (name is { Length: > 0 }) values.Add(new("name", name));
            if (technicianId is { } tech) values.Add(new("users_id_tech", tech));
            if (values.Count == 0) return;
            await Send(HttpMethod.Put, "Computer/" + id, Input(values), ct).ConfigureAwait(false);
        }

        // ---------- listas que vêm do GLPI ----------

        /// <summary>
        /// Os técnicos cadastrados, para escolher numa lista em vez de digitar.
        /// </summary>
        /// <param name="profile">Nome do perfil que filtra a lista (por exemplo "Technician"); vazio traz todos os ativos.</param>
        public async Task<List<GlpiUser>> Technicians(string? profile = null, CancellationToken ct = default)
        {
            var path = "search/User?range=0-199" + Criterion(0, UserActive, "1") +
                (profile is { Length: > 0 } ? Criterion(1, UserProfile, profile) : "") +
                Display(UserId, UserLogin, UserRealName, UserFirstName);
            var rows = Json.Read<UserSearch>(await Get(path, ct).ConfigureAwait(false))?.Data ?? new List<UserRow>();
            return rows.Select(r => new GlpiUser
            {
                Id = r.Id,
                Login = r.Login ?? "",
                Name = (((r.RealName ?? "") + " " + (r.FirstName ?? "")).Trim() is { Length: > 0 } full ? full : r.Login ?? "")
            }).OrderBy(u => u.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>As marcas de memória que o GLPI já conhece (dos modelos de pente cadastrados), em ordem alfabética, sem repetir.</summary>
        public async Task<List<string>> MemoryMakers(CancellationToken ct = default)
        {
            const int page = 200, max = 1000; // páginas do tamanho das outras listas; teto para um catálogo fora do normal
            var raw = new List<string>();
            for (var start = 0; start < max; start += page)
            {
                var text = await GetPage($"DeviceMemory?expand_dropdowns=true&range={start}-{start + page - 1}", ct).ConfigureAwait(false);
                if (text is null) break; // o range começou depois do fim: acabou (ou não há pente nenhum)
                var rows = Json.Read<List<DeviceMemoryRow>>(text) ?? new List<DeviceMemoryRow>();
                raw.AddRange(rows.Select(r => (r.Maker ?? "").Trim()));
                if (rows.Count < page) break; // página que veio pela metade é a última
            }
            // Sem marca o GLPI expande para "&nbsp;" (ou deixa 0); sem expand_dropdowns viria o id: número não é nome.
            return raw.Where(m => m.Length > 0 && m != "&nbsp;"
                    && !long.TryParse(m, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(m => m, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>
        /// As regras de importação TAG → entidade, na ordem em que o GLPI as avalia (primeira que casa vence).
        /// Regras desligadas, sem TAG no critério ou com critério que o app não sabe avaliar ficam de fora.
        /// </summary>
        public async Task<List<TagRoute>> TagRoutes(CancellationToken ct = default)
        {
            var rules = await GetList<RuleRow>("RuleImportEntity?range=0-199", ct).ConfigureAwait(false);
            // O GLPI 11 nega o caminho RuleImportEntity/{id}/RuleCriteria até para o super-admin; a leitura
            // que funciona é a lista plana de critérios e ações de todas as regras (pede "config" leitura,
            // que o perfil Bancada tem), juntando por rules_id aqui.
            var allCriteria = await GetList<CriterionRow>("RuleCriteria?range=0-1999", ct).ConfigureAwait(false);
            var allActions = await GetList<ActionRow>("RuleAction?range=0-1999", ct).ConfigureAwait(false);
            var entities = new Dictionary<int, string>();
            var routes = new List<TagRoute>();
            foreach (var rule in rules.Where(r => r.Active == 1).OrderBy(r => r.Ranking))
            {
                var criteria = allCriteria.Where(c => c.RulesId == rule.Id).ToList();
                // Critério que não é TAG (ou condição que não é "é"/"contém") o app não consegue reproduzir: pula a regra.
                if (criteria.Count == 0 || criteria.Any(c => !"tag".Equals(c.Criteria, StringComparison.OrdinalIgnoreCase)
                    || c.Condition is not (PatternIs or PatternContains) || c.Pattern is not { Length: > 0 })) continue;
                var entity = allActions.FirstOrDefault(a => a.RulesId == rule.Id && "entities_id".Equals(a.Field, StringComparison.OrdinalIgnoreCase));
                if (entity?.Value is not { Length: > 0 } raw || !int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var entityId)) continue;
                if (!entities.TryGetValue(entityId, out var name))
                {
                    name = Json.Read<EntityRow>(await Get("Entity/" + entityId, ct).ConfigureAwait(false))?.CompleteName ?? ("Entidade " + entityId);
                    entities[entityId] = name;
                }
                routes.Add(new TagRoute
                {
                    Rule = rule.Name ?? "",
                    Ranking = rule.Ranking,
                    EntityId = entityId,
                    Entity = name,
                    Tests = criteria.Select(c => new TagTest { Pattern = c.Pattern!.Trim(), Exact = c.Condition == PatternIs }).ToList()
                });
            }
            return routes;
        }

        /// <summary>A regra que o GLPI aplicaria a essa TAG: a primeira que casa, na ordem. Nula, nenhuma casa.</summary>
        public static TagRoute? Match(IEnumerable<TagRoute> routes, string tag) => routes.FirstOrDefault(r => r.Matches(tag));

        // ---------- bloco do plugin Fields ----------

        /// <summary>
        /// Grava os campos da bancada no bloco do plugin Fields do computador. O plugin não aceita escrita
        /// direta no tipo do bloco (o canCreate dele devolve falso até para o admin); o caminho suportado é
        /// o update do próprio computador com "_plugin_fields_data", que o hook do plugin intercepta,
        /// criando ou atualizando a linha única do bloco.
        /// </summary>
        /// <param name="container">O nome do bloco no plugin Fields, por exemplo "bancada".</param>
        public async Task SaveFields(string container, int computerId, IEnumerable<KeyValuePair<string, object?>> values, CancellationToken ct = default)
        {
            // Plugin instalado sem bloco nenhum = lista vazia: a mensagem certa é a de criar o bloco,
            // não um "erro 400" genérico.
            var containers = await GetList<ContainerRow>("PluginFieldsContainer?range=0-199", ct).ConfigureAwait(false);
            var block = containers.FirstOrDefault(c => container.Equals(c.Name, StringComparison.OrdinalIgnoreCase))
                ?? throw new GlpiException(GlpiProblem.NotFound, $"O GLPI está sem o bloco \"{container}\" do plugin Fields. Crie o bloco antes de enviar.");
            var data = new List<KeyValuePair<string, object?>>
            {
                new("plugin_fields_containers_id", block.Id), new("items_id", computerId)
            };
            data.AddRange(values);
            var body = "{\"input\":{\"id\":" + computerId.ToString(CultureInfo.InvariantCulture) +
                ",\"_plugin_fields_data\":" + Pairs(data) + "}}";
            await Send(HttpMethod.Put, "Computer/" + computerId, body, ct).ConfigureAwait(false);
        }

        // ---------- documentos (o relatório anexo) ----------

        /// <summary>Sobe um arquivo como Documento do GLPI e devolve o id dele.</summary>
        public async Task<int> UploadDocument(string title, string fileName, byte[] content, CancellationToken ct = default)
        {
            using var form = new MultipartFormDataContent();
            // O formato que o GLPI espera: o manifesto diz o nome do Documento e lista o arquivo que vem junto.
            var manifest = "{\"input\":{\"name\":" + Value(title) + ",\"_filename\":[" + Value(fileName) + "]}}";
            form.Add(new StringContent(manifest, Encoding.UTF8), "uploadManifest");
            var file = new ByteArrayContent(content);
            form.Add(file, "filename[0]", fileName);
            HttpResponseMessage r;
            try { r = await _http.PostAsync(Url(_server, "Document"), form, ct).ConfigureAwait(false); }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or TaskCanceledException)
            {
                throw new GlpiException(GlpiProblem.Offline, "O GLPI não respondeu ao receber o relatório. Confira a rede.", ex);
            }
            using (r)
            {
                var text = await r.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (!r.IsSuccessStatusCode) throw Mapped("Document", (int)r.StatusCode, text);
                return Json.Read<IdReply>(text)?.Id ?? throw Unexpected("Document", (int)r.StatusCode, text);
            }
        }

        /// <summary>Liga um Documento a um item, por exemplo ao Computador ou ao Chamado.</summary>
        public Task LinkDocument(int documentId, string itemtype, int itemsId, CancellationToken ct = default) =>
            Send(HttpMethod.Post, "Document_Item", Input(new List<KeyValuePair<string, object?>>
            {
                new("documents_id", documentId), new("itemtype", itemtype), new("items_id", itemsId)
            }), ct);

        // ---------- miolo HTTP ----------

        private static string Url(string server, string path) => server.TrimEnd('/') + "/" + path;

        private static string Criterion(int i, int field, string value) =>
            $"&criteria[{i}][link]=AND&criteria[{i}][field]={field}&criteria[{i}][searchtype]=contains&criteria[{i}][value]=" + Uri.EscapeDataString(value);

        private static string Display(params int[] fields) =>
            string.Concat(fields.Select((f, i) => $"&forcedisplay[{i}]={f}"));

        private Task<string> Get(string path, CancellationToken ct) =>
            Exchange(new HttpRequestMessage(HttpMethod.Get, Url(_server, path)), path, ct);

        /// <summary>
        /// GET de uma página de lista. Nula é fim da lista, não erro: o GLPI responde 400 ERROR_RANGE_EXCEED_TOTAL
        /// quando o range começa depois do último item — ao paginar após uma página cheia exata ou com a tabela vazia.
        /// </summary>
        private async Task<string?> GetPage(string path, CancellationToken ct)
        {
            var (code, text) = await Reply(new HttpRequestMessage(HttpMethod.Get, Url(_server, path)), ct).ConfigureAwait(false);
            if (code == 400 && text.Contains("ERROR_RANGE_EXCEED_TOTAL")) return null;
            if (code is < 200 or > 299) throw Mapped(path, code, text);
            return text;
        }

        /// <summary>Uma lista inteira numa página só, onde tabela vazia é lista vazia (nunca "erro 400").</summary>
        private async Task<List<T>> GetList<T>(string path, CancellationToken ct) =>
            (await GetPage(path, ct).ConfigureAwait(false) is { } text ? Json.Read<List<T>>(text) : null) ?? new List<T>();

        private Task<string> Send(HttpMethod method, string path, string json, CancellationToken ct) =>
            Exchange(new HttpRequestMessage(method, Url(_server, path))
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            }, path, ct);

        /// <summary>Um lugar só para enviar, tratar a rede fora do ar e mapear os erros do GLPI.</summary>
        private async Task<string> Exchange(HttpRequestMessage ask, string path, CancellationToken ct)
        {
            var (code, text) = await Reply(ask, ct).ConfigureAwait(false);
            if (code is < 200 or > 299) throw Mapped(path, code, text);
            return text;
        }

        /// <summary>Envia e devolve o código e o corpo; só a rede fora do ar vira exceção aqui.</summary>
        private async Task<(int Code, string Text)> Reply(HttpRequestMessage ask, CancellationToken ct)
        {
            using (ask)
            {
                HttpResponseMessage r;
                try { r = await _http.SendAsync(ask, ct).ConfigureAwait(false); }
                catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or TaskCanceledException)
                {
                    throw new GlpiException(GlpiProblem.Offline, "O GLPI não respondeu. Confira a rede e o endereço.", ex);
                }
                using (r) return ((int)r.StatusCode, await r.Content.ReadAsStringAsync().ConfigureAwait(false));
            }
        }

        private static GlpiException Mapped(string path, int code, string body) => code switch
        {
            401 => new GlpiException(GlpiProblem.BadLogin, "A sessão no GLPI acabou. Entre de novo."),
            403 => new GlpiException(GlpiProblem.NoRights, "A conta não tem direito para isso no GLPI. Confira o perfil da conta da bancada."),
            404 => new GlpiException(GlpiProblem.NotFound, "O GLPI não achou o que o app pediu. Confira se o plugin Fields e o bloco da bancada existem."),
            _ => Unexpected(path, code, body)
        };

        private static GlpiException Unexpected(string path, int code, string body)
        {
            Log.Error($"GLPI {path}: {code} {(body.Length > 300 ? body.Substring(0, 300) : body)}");
            return new GlpiException(GlpiProblem.Other, $"O GLPI respondeu com o erro {code}. O registro do app tem o detalhe.");
        }

        // ---------- montagem do {"input":{...}} ----------

        /// <summary>Monta o corpo {"input":{...}} dos envios, com números, textos, lógicos e nulos.</summary>
        internal static string Input(IEnumerable<KeyValuePair<string, object?>> values) =>
            "{\"input\":" + Pairs(values) + "}";

        /// <summary>Um objeto JSON {...} com os pares; cada valor passa por Value.</summary>
        private static string Pairs(IEnumerable<KeyValuePair<string, object?>> values)
        {
            var sb = new StringBuilder("{");
            bool first = true;
            foreach (var p in values)
            {
                if (!first) sb.Append(',');
                first = false;
                sb.Append('"').Append(Escape(p.Key)).Append("\":").Append(Value(p.Value));
            }
            return sb.Append('}').ToString();
        }

        private static string Value(object? v) => v switch
        {
            null => "null",
            bool b => b ? "true" : "false",
            sbyte or byte or short or ushort or int or uint or long or ulong => Convert.ToString(v, CultureInfo.InvariantCulture)!,
            float f => f.ToString("R", CultureInfo.InvariantCulture),
            double d => d.ToString("R", CultureInfo.InvariantCulture),
            decimal m => m.ToString(CultureInfo.InvariantCulture),
            _ => "\"" + Escape(v.ToString() ?? "") + "\""
        };

        private static string Escape(string s)
        {
            var sb = new StringBuilder(s.Length + 8);
            foreach (var c in s)
                sb.Append(c switch
                {
                    '"' => "\\\"",
                    '\\' => "\\\\",
                    '\n' => "\\n",
                    '\r' => "\\r",
                    '\t' => "\\t",
                    < ' ' => "\\u" + ((int)c).ToString("x4", CultureInfo.InvariantCulture),
                    _ => c.ToString()
                });
            return sb.ToString();
        }

        // ---------- formatos das respostas ----------

        [DataContract] private sealed class SessionReply { [DataMember(Name = "session_token")] public string? Token { get; set; } }
        [DataContract] private sealed class IdReply { [DataMember(Name = "id")] public int Id { get; set; } }

        [DataContract]
        private sealed class ComputerSearch
        {
            [DataMember(Name = "totalcount")] public int Total { get; set; }
            [DataMember(Name = "data")] public List<ComputerRow>? Data { get; set; }
        }

        /// <summary>Na busca, cada campo vem com o número da opção de busca no lugar do nome.</summary>
        [DataContract]
        private sealed class ComputerRow
        {
            [DataMember(Name = "2")] public int Id { get; set; }
            [DataMember(Name = "1")] public string? Name { get; set; }
            [DataMember(Name = "5")] public string? Serial { get; set; }
            [DataMember(Name = "47")] public string? Uuid { get; set; }
        }

        [DataContract]
        private sealed class UserSearch
        {
            [DataMember(Name = "data")] public List<UserRow>? Data { get; set; }
        }

        [DataContract]
        private sealed class UserRow
        {
            [DataMember(Name = "2")] public int Id { get; set; }
            [DataMember(Name = "1")] public string? Login { get; set; }
            [DataMember(Name = "34")] public string? RealName { get; set; }
            [DataMember(Name = "9")] public string? FirstName { get; set; }
        }

        /// <summary>Modelo de pente de memória; com expand_dropdowns a marca vem como nome neste campo.</summary>
        [DataContract]
        private sealed class DeviceMemoryRow
        {
            [DataMember(Name = "manufacturers_id")] public string? Maker { get; set; }
        }

        [DataContract]
        private sealed class RuleRow
        {
            [DataMember(Name = "id")] public int Id { get; set; }
            [DataMember(Name = "name")] public string? Name { get; set; }
            [DataMember(Name = "ranking")] public int Ranking { get; set; }
            [DataMember(Name = "is_active")] public int Active { get; set; }
        }

        [DataContract]
        private sealed class CriterionRow
        {
            [DataMember(Name = "rules_id")] public int RulesId { get; set; }
            [DataMember(Name = "criteria")] public string? Criteria { get; set; }
            [DataMember(Name = "condition")] public int Condition { get; set; }
            [DataMember(Name = "pattern")] public string? Pattern { get; set; }
        }

        [DataContract]
        private sealed class ActionRow
        {
            [DataMember(Name = "rules_id")] public int RulesId { get; set; }
            [DataMember(Name = "field")] public string? Field { get; set; }
            [DataMember(Name = "value")] public string? Value { get; set; }
        }

        [DataContract]
        private sealed class EntityRow
        {
            [DataMember(Name = "completename")] public string? CompleteName { get; set; }
        }

        [DataContract]
        private sealed class ContainerRow
        {
            [DataMember(Name = "id")] public int Id { get; set; }
            [DataMember(Name = "name")] public string? Name { get; set; }
        }
    }
}
