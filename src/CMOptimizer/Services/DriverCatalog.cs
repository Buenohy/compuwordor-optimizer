using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>Uma linha do resultado de busca do catálogo.</summary>
    internal sealed class CatalogRow
    {
        public string Id = "", Title = "", Products = "", Kind = "", VersionText = "";
        public DateTime? Date;
        public long Size;
        public Version? Version => DriverVersion.Parse(VersionText);
    }

    internal sealed class CatalogDetails
    {
        public string Architecture = "";
        public DateTime? Date;
        public HashSet<string> Ids = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Catálogo do Microsoft Update: o site público onde a Microsoft guarda todos os drivers que publica.
    /// A busca é pelo identificador do dispositivo, sem conta nem chave. Não há API, então o app lê a página.
    /// </summary>
    internal class CatalogClient : IDisposable
    {
        public const string Site = "https://www.catalog.update.microsoft.com/";
        private readonly HttpClient _http = Web.Client(TimeSpan.FromSeconds(40));

        // A página muda de idioma e de formato de data conforme o navegador; em inglês ela é sempre igual.
        public CatalogClient() => _http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en-US");

        public static string PageOf(string deviceId) => Site + "Search.aspx?q=" + Uri.EscapeDataString(deviceId);

        /// <summary>Os 25 resultados mais novos.</summary>
        public virtual async Task<List<CatalogRow>> Search(string deviceId, CancellationToken ct) => Rows(await Get(PageOf(deviceId), null, ct).ConfigureAwait(false));

        public virtual async Task<CatalogDetails> Details(string id, CancellationToken ct) => ReadDetails(await Get(Site + "ScopedViewInline.aspx?updateid=" + id, null, ct).ConfigureAwait(false));

        /// <summary>Endereço do pacote e a impressão digital SHA-256 dele.</summary>
        public virtual async Task<(string Url, string Sha256)> Package(string id, CancellationToken ct)
        {
            var body = "[{\"size\":0,\"languages\":\"\",\"uidInfo\":\"" + id + "\",\"updateID\":\"" + id + "\"}]";
            return ReadPackage(await Get(Site + "DownloadDialog.aspx", new Dictionary<string, string> { ["updateIDs"] = body }, ct).ConfigureAwait(false));
        }

        private async Task<string> Get(string url, Dictionary<string, string>? form, CancellationToken ct)
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    using var r = form == null ? await _http.GetAsync(url, ct).ConfigureAwait(false) : await _http.PostAsync(url, new FormUrlEncodedContent(form), ct).ConfigureAwait(false);
                    r.EnsureSuccessStatusCode();
                    var html = await r.Content.ReadAsStringAsync().ConfigureAwait(false);
                    // O site às vezes responde "tente de novo" com código de sucesso.
                    if (!html.Has("errorPageDisplayedError")) return html;
                    throw new HttpRequestException("o catálogo da Microsoft pediu para tentar de novo");
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
                {
                    if (attempt == 2) throw new HttpRequestException("O catálogo da Microsoft não respondeu.", ex);
                    await Task.Delay(TimeSpan.FromSeconds(2 + attempt * 4), ct).ConfigureAwait(false);
                }
            }
        }

        public void Dispose() => _http.Dispose();

        // ---------- leitura das páginas ----------

        private static string Plain(string html) => Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", " ")), @"\s+", " ").Trim();
        private static DateTime? Day(string text) => DateTime.TryParseExact(text, "M/d/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

        internal static List<CatalogRow> Rows(string html)
        {
            var list = new List<CatalogRow>();
            foreach (Match m in Regex.Matches(html, @"<tr id=""([0-9a-fA-F-]{36})_R\d+"">(.*?)</tr>", RegexOptions.Singleline))
            {
                var c = Regex.Matches(m.Groups[2].Value, @"<td[^>]*>(.*?)</td>", RegexOptions.Singleline).Cast<Match>().Select(x => Plain(x.Groups[1].Value)).ToArray();
                if (c.Length < 7) continue;
                var r = new CatalogRow { Id = m.Groups[1].Value.ToLowerInvariant(), Title = c[1], Products = c[2], Kind = c[3], Date = Day(c[4]) };
                // Itens antigos trazem "n/a" na coluna e a versão no fim do título.
                r.VersionText = DriverVersion.Parse(c[5]) != null ? c[5] : DriverVersion.FromTitle(c[1]);
                long.TryParse(c[6].Split(' ').Last(), NumberStyles.None, CultureInfo.InvariantCulture, out r.Size);
                list.Add(r);
            }
            return list;
        }

        internal static CatalogDetails ReadDetails(string html)
        {
            var d = new CatalogDetails { Architecture = Plain(Regex.Match(html, @"id=""archDiv"">(.*?)</div>", RegexOptions.Singleline).Groups[1].Value).Replace("Architecture:", "").Trim() };
            d.Date = Day(Plain(Regex.Match(html, @"id=""ScopedViewHandler_versionDate"">([^<]*)<").Groups[1].Value));
            var box = Regex.Match(html, @"id=""driverhwIDs""[^>]*>(.*?)</div>\s*</div>", RegexOptions.Singleline).Groups[1].Value + "</div>";
            foreach (Match m in Regex.Matches(box, @"<div[^>]*>(.*?)</div>", RegexOptions.Singleline)) if (Plain(m.Groups[1].Value) is { Length: > 0 } id) d.Ids.Add(id);
            return d;
        }

        internal static (string, string) ReadPackage(string html)
        {
            string One(string name) => Regex.Match(html, @"files\[0\]\." + name + @"\s*=\s*'([^']*)'").Groups[1].Value;
            string url = One("url"), sha = One("sha256");
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || !(u.Host.EndsWith(".windowsupdate.com", StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith(".microsoft.com", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("O catálogo da Microsoft não informou onde está este driver.");
            byte[] hash;
            try { hash = Convert.FromBase64String(sha); } catch (FormatException) { hash = new byte[0]; }
            if (hash.Length != 32) throw new InvalidOperationException("O catálogo da Microsoft não informou a impressão digital deste driver, então o app não instala.");
            return (url, string.Concat(hash.Select(b => b.ToString("x2"))));
        }

        // ---------- para qual Windows ----------

        private static readonly (string Name, int Build, bool Later)[] Names =
        {
            ("Windows 11 Client, version 26H1 and later", 28000, true), ("Windows 11 Client, version 25H2 and later", 26200, true), ("Windows 11 Client, version 24H2 and later", 26100, true),
            ("Windows 11 Client, version 23H2 and later", 22631, true), ("Windows 11 Client, version 22H2 and later", 22621, true), ("Windows - Client, version 21H2 and later", 22000, true),
            ("Windows 10, Vibranium and later", 19041, true), ("Windows 10, version 1903 and later", 18362, true), ("Windows 10, version 1809 and later", 17763, true),
            ("Windows 10 version 1803 and later", 17134, true), ("Windows 10 Fall Creators Update and later", 16299, true), ("Windows 10 Creators Update and later", 15063, true),
            ("Windows 10 Anniversary Update and later", 14393, true), ("Windows 10 and later", 10240, true), ("Windows 8.1 and later drivers", 9600, true), ("Windows 8.1 Drivers", 9600, false), ("Windows 7", 7601, false)
        };

        /// <summary>O driver foi publicado para esta compilação do Windows?</summary>
        internal static bool Fits(string products, int build)
        {
            foreach (var (name, min, later) in Names)
                if (products.Has(name) && (later ? build >= min : build == min)) return true;
            // Versões futuras seguem o mesmo padrão: "Windows 11 Client, version 27H2 and later". Sem o número da compilação, não dá para afirmar.
            return false;
        }

        /// <summary>
        /// Procura nos resultados uma versão mais nova que sirva mesmo neste dispositivo: publicada para este Windows, para esta
        /// arquitetura e com um identificador tão exato quanto o do driver atual, senão o próprio Windows recusaria a troca.
        /// </summary>
        public async Task<(DriverState State, DriverOffer? Offer)> Compare(DriverDevice d, int build, string architecture, CancellationToken ct)
        {
            var rows = new List<CatalogRow>();
            var (exact, broad) = Queries(d);
            // A busca traz só os 25 mais novos, e muitos são de outros fabricantes de PC: o modelo exato vai numa busca à parte.
            foreach (var q in exact) rows.AddRange(await Search(q, ct).ConfigureAwait(false));
            if (rows.Count == 0 && broad != null) rows.AddRange(await Search(broad, ct).ConfigureAwait(false));
            rows = rows.Where(r => r.Kind.StartsWith("Drivers", StringComparison.OrdinalIgnoreCase)).GroupBy(r => r.Id).Select(g => g.First()).ToList();
            if (rows.Count == 0) return (DriverState.Unlisted, null);

            var now = d.Missing ? null : d.Version;
            var newer = rows.Where(r => r.Version is { } v && Fits(r.Products, build) && DriverVersion.IsNewer(v, r.Date, now, d.Date)).OrderByDescending(r => r.Version).ThenByDescending(r => r.Date).ToList();
            int installed = d.Missing ? d.Ids.Length : Array.FindIndex(d.Ids, i => i.Same(d.Match));
            if (installed < 0) installed = d.Ids.Length;
            int looked = 0;
            // A mesma versão aparece várias vezes, uma para cada fabricante de PC; olha até três de cada.
            foreach (var version in newer.GroupBy(r => r.Version).Take(4))
                foreach (var r in version.Take(3))
                {
                    if (++looked > 8) return (DriverState.Current, null);
                    var x = await Details(r.Id, ct).ConfigureAwait(false);
                    int at = Array.FindIndex(d.Ids, x.Ids.Contains);
                    if (at < 0 || at > installed || !x.Architecture.Has(architecture)) continue;
                    return (DriverState.Outdated, new DriverOffer { Title = r.Title, VersionText = r.VersionText, Date = x.Date ?? r.Date, Size = r.Size, CatalogId = r.Id });
                }
            return (DriverState.Current, null);
        }

        /// <summary>
        /// O que procurar: o modelo exato da peça e o identificador que o driver atual usa. Se o catálogo não conhecer nenhum
        /// dos dois, o par fabricante e peça.
        /// </summary>
        internal static (string[] Exact, string? Broad) Queries(DriverDevice d)
        {
            var used = d.Missing || d.Match.Length == 0 ? null : d.Match;
            var model = d.Ids.FirstOrDefault(i => i.Has("&SUBSYS_") && !i.Has("&REV_"));
            var pair = d.Ids.Select(i => Regex.Match(i, @"^[^\\]+\\(?:FUNC_\w+&)?(?:VEN|VID)_\w+&(?:DEV|PID)_\w+", RegexOptions.IgnoreCase).Value).FirstOrDefault(v => v.Length > 0);
            var exact = new[] { model, used }.Where(q => !string.IsNullOrEmpty(q)).Cast<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (exact.Length == 0 && pair == null && d.Ids.Length > 0) exact = new[] { d.Ids[0] };
            return (exact, exact.Contains(pair, StringComparer.OrdinalIgnoreCase) ? null : pair);
        }
    }
}
