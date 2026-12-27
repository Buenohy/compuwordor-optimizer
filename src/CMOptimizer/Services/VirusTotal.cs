using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    // ---------- impressão digital e assinatura ----------

    public static class FileHash
    {
        /// <summary>SHA-256 do arquivo, em letras minúsculas. É a "impressão digital" que o VirusTotal usa.</summary>
        public static string Sha256(string path, CancellationToken ct = default)
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
            using var sha = Create();
            var buf = new byte[1 << 20];
            int n;
            while ((n = f.Read(buf, 0, buf.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                sha.TransformBlock(buf, 0, n, null, 0);
            }
            sha.TransformFinalBlock(buf, 0, 0);
            return string.Concat(sha.Hash.Select(b => b.ToString("x2")));
        }

        /// <summary>A versão do Windows usa as instruções do processador e é bem mais rápida em arquivo grande.</summary>
        private static SHA256 Create()
        {
            try { return new SHA256Cng(); }
            catch (Exception ex) when (ex is CryptographicException or PlatformNotSupportedException) { return SHA256.Create(); }
        }
    }

    public enum SignState { Unknown, Microsoft, Signed, Unsigned, Broken }

    public sealed class SignInfo
    {
        public SignState State { get; internal set; }
        public string Signer { get; internal set; } = "";
    }

    /// <summary>Quem assinou cada programa. Quem confere é o próprio Windows, inclusive pelos catálogos dele.</summary>
    public static class Signatures
    {
        // O PowerShell 2, do Windows 7, não tem -LiteralPath aqui; nele, os colchetes do caminho precisam de escape.
        private const string Script = @"
$velho = $PSVersionTable.PSVersion.Major -lt 3
Get-Content -LiteralPath '{0}' -Encoding UTF8 | ForEach-Object {
  $p = $_
  try {
    if ($velho) { $s = Get-AuthenticodeSignature -FilePath ([Management.Automation.WildcardPattern]::Escape($p)) } else { $s = Get-AuthenticodeSignature -LiteralPath $p }
    $n = ''
    if ($s.SignerCertificate) { $n = $s.SignerCertificate.Subject }
    '{0}|{1}|{2}|{3}' -f $s.Status, [int]$s.IsOSBinary, $p, $n
  } catch { 'Erro|0|{0}|' -f $p }
}";

        public static async Task<Dictionary<string, SignInfo>> Read(IEnumerable<string> paths, CancellationToken ct)
        {
            var map = new Dictionary<string, SignInfo>(StringComparer.OrdinalIgnoreCase);
            var list = Path.Combine(Path.GetTempPath(), "cmo-assinaturas-" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                File.WriteAllLines(list, paths, new UTF8Encoding(true));
                var r = await Runner.PowerShell(Script.Replace("'{0}' -Encoding", "'" + list.Replace("'", "''") + "' -Encoding"), ct, 180_000);
                foreach (var line in r.Output.Split('\n')) if (Parse(line) is { } p) map[p.Path] = p.Info;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { Log.Warn("Assinaturas: " + ex.Message); }
            finally { try { File.Delete(list); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            return map;
        }

        internal static (string Path, SignInfo Info)? Parse(string line)
        {
            var p = line.Trim().Split(new[] { '|' }, 4);
            if (p.Length < 4 || p[2].Length == 0) return null;
            var name = InstalledAppsService.PublisherName(p[3]);
            var state = p[0] switch
            {
                "Valid" => IsMicrosoft(p[1] == "1", p[3], name) ? SignState.Microsoft : SignState.Signed,
                "NotSigned" => SignState.Unsigned,
                "HashMismatch" => SignState.Broken, // alguém mudou o arquivo depois da assinatura
                "NotTrusted" or "UnknownError" => SignState.Unsigned,
                _ => SignState.Unknown
            };
            // O certificado de driver leva o nome da Microsoft, mas o programa é de outro fabricante.
            if (p[3].Has("Hardware Compatibility")) name = "Fabricante de driver";
            return (p[2], new SignInfo { State = state, Signer = state is SignState.Microsoft or SignState.Signed ? name : "" });
        }

        // A Microsoft também assina, com outro nome, programas de fabricantes que vêm junto com drivers.
        // Esses não são dela e entram na conferência.
        private static bool IsMicrosoft(bool windows, string subject, string name) =>
            windows || (name.Same("Microsoft Corporation") && !subject.Has("Hardware Compatibility"));
    }

    // ---------- VirusTotal ----------

    public sealed class VtReport
    {
        public string Hash { get; set; } = "";
        /// <summary>Falso: ninguém enviou esse arquivo ao VirusTotal ainda.</summary>
        public bool Known { get; set; }
        public int Malicious { get; set; }
        public int Suspicious { get; set; }
        public int Engines { get; set; }
        public string Label { get; set; } = "";
        public string Checked { get; set; } = "";

        public int Hits => Malicious + Suspicious;
        internal DateTime When => DateTime.TryParse(Checked, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d.ToUniversalTime() : DateTime.MinValue;
        internal string Page => "https://www.virustotal.com/gui/file/" + Hash;
    }

    public enum VtProblem { BadKey, Quota, Offline, Other }

    public sealed class VtException : Exception
    {
        public VtProblem Problem { get; }
        public VtException(VtProblem problem, string message, Exception? inner = null) : base(message, inner) { Problem = problem; }
    }

    /// <summary>
    /// Consulta o VirusTotal pela impressão digital. O arquivo nunca é enviado.
    /// Respeita o limite da conta gratuita: 4 consultas por minuto.
    /// </summary>
    public sealed class VtClient : IDisposable
    {
        public const string Server = "https://www.virustotal.com/api/v3";
        private const int PerWindow = 4;
        private readonly HttpClient _http;
        private readonly string _server;
        private readonly TimeSpan _window;
        private readonly List<DateTime> _sent = new();

        public VtClient(string key, string server = Server, TimeSpan? window = null)
        {
            _server = server;
            _window = window ?? TimeSpan.FromSeconds(61); // 1 segundo de folga para o relógio do servidor
            _http = Web.Client(TimeSpan.FromSeconds(30));
            _http.DefaultRequestHeaders.Add("x-apikey", key);
            _http.DefaultRequestHeaders.Add("Accept", "application/json");
        }

        public static bool LooksLikeKey(string key) => Regex.IsMatch(key, "^[0-9a-fA-F]{64}$");

        /// <summary>Quanto tempo esperar entre uma consulta e outra quando a fila é longa.</summary>
        internal TimeSpan Step => TimeSpan.FromTicks(_window.Ticks / PerWindow);

        /// <param name="remaining">Quantas consultas faltam contando com esta: se couberem todas no minuto, vão sem espera.</param>
        public async Task<VtReport> File(string hash, int remaining, CancellationToken ct)
        {
            for (int attempt = 0; ; attempt++)
            {
                await Turn(remaining, ct);
                HttpResponseMessage r;
                try { r = await _http.GetAsync(_server + "/files/" + hash, ct); }
                catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or TaskCanceledException)
                {
                    ct.ThrowIfCancellationRequested();
                    if (attempt < 2) { await Task.Delay(Step, ct); continue; }
                    throw new VtException(VtProblem.Offline, "O VirusTotal não respondeu. Confira a internet e tente de novo.", ex);
                }
                using (r)
                {
                    var text = await r.Content.ReadAsStringAsync();
                    int code = (int)r.StatusCode;
                    if (code == 200) return Parse(hash, text);
                    if (code == 404 && text.Has("NotFoundError")) return new VtReport { Hash = hash, Checked = Now() };
                    if (code is 401 or 403) throw new VtException(VtProblem.BadKey, "O VirusTotal recusou a chave. Confira se ela foi copiada inteira e se a conta está ativa.");
                    if (code == 429)
                    {
                        // Primeiro pode ser só o limite do minuto; se insistir, é o do dia ou do mês.
                        if (attempt < 2) { await Task.Delay(_window, ct); continue; }
                        throw new VtException(VtProblem.Quota, "A cota da sua conta no VirusTotal acabou por hoje. O que já foi conferido fica guardado; continue amanhã.");
                    }
                    if (code >= 500 && attempt < 2) { await Task.Delay(Step, ct); continue; }
                    throw new VtException(VtProblem.Other, $"O VirusTotal respondeu com o erro {code}. Tente de novo mais tarde.");
                }
            }
        }

        private async Task Turn(int remaining, CancellationToken ct)
        {
            while (true)
            {
                var now = DateTime.UtcNow;
                _sent.RemoveAll(t => now - t >= _window || t > now);
                DateTime next = now;
                if (_sent.Count >= PerWindow) next = _sent[_sent.Count - PerWindow] + _window;
                else if (_sent.Count > 0 && remaining > PerWindow - _sent.Count) next = _sent[_sent.Count - 1] + Step;
                if (next <= now) break;
                await Task.Delay(next - now + TimeSpan.FromMilliseconds(20), ct);
            }
            _sent.Add(DateTime.UtcNow);
        }

        private static string Now() => DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);

        internal static VtReport Parse(string hash, string json)
        {
            Reply? reply = null;
            try { reply = Json.Read<Reply>(json); }
            catch (Exception ex) when (ex is SerializationException or FormatException) { Log.Warn("VirusTotal: " + ex.Message); }
            var a = reply?.Data?.Attributes;
            if (a?.Stats == null) throw new VtException(VtProblem.Other, "O VirusTotal mandou uma resposta que o app não entendeu. Tente de novo mais tarde.");
            return new VtReport
            {
                Hash = hash, Known = true, Malicious = a.Stats.Malicious, Suspicious = a.Stats.Suspicious,
                Engines = a.Stats.Malicious + a.Stats.Suspicious + a.Stats.Undetected + a.Stats.Harmless,
                Label = a.Threat?.Label ?? "", Checked = Now()
            };
        }

        public void Dispose() => _http.Dispose();

        [DataContract] private sealed class Reply { [DataMember(Name = "data")] public Item? Data { get; set; } }
        [DataContract] private sealed class Item { [DataMember(Name = "attributes")] public Attributes? Attributes { get; set; } }
        [DataContract] private sealed class Attributes
        {
            [DataMember(Name = "last_analysis_stats")] public Stats? Stats { get; set; }
            [DataMember(Name = "popular_threat_classification")] public Threat? Threat { get; set; }
        }
        [DataContract] private sealed class Stats
        {
            [DataMember(Name = "malicious")] public int Malicious { get; set; }
            [DataMember(Name = "suspicious")] public int Suspicious { get; set; }
            [DataMember(Name = "undetected")] public int Undetected { get; set; }
            [DataMember(Name = "harmless")] public int Harmless { get; set; }
        }
        [DataContract] private sealed class Threat { [DataMember(Name = "suggested_threat_label")] public string? Label { get; set; } }
    }

    // ---------- conferência dos programas abertos ----------

    /// <summary>Local: conferido só neste PC, porque ainda não há chave do VirusTotal.</summary>
    public enum VtState { Waiting, Checking, Done, Trusted, NoAccess, Local }

    public sealed class VtProgram
    {
        public string Path { get; internal set; } = "";
        public string Title { get; internal set; } = "";
        public int Count { get; internal set; } = 1;
        public string Hash { get; internal set; } = "";
        public SignInfo Sign { get; internal set; } = new();
        public VtState State { get; internal set; }
        public VtReport? Report { get; internal set; }
        /// <summary>O que há de estranho no nome, no lugar ou na assinatura.</summary>
        public Oddity? Odd { get; internal set; }

        /// <summary>Nulo enquanto não há resultado.</summary>
        public Level? Level
        {
            get
            {
                Level? l = State switch
                {
                    VtState.Trusted => Services.Level.Ok,
                    VtState.NoAccess => Services.Level.Unknown,
                    VtState.Local => Sign.State is SignState.Signed or SignState.Microsoft ? Services.Level.Ok : Services.Level.Info,
                    VtState.Done when Report != null => !Report.Known ? Services.Level.Info : Report.Hits == 0 ? Services.Level.Ok
                        // Um a três antivírus sozinhos costumam ser engano; mais que isso, não.
                        : Report.Hits <= 3 ? Services.Level.Attention : Services.Level.Critical,
                    _ => null
                };
                // Assinatura quebrada chama atenção sozinha, mesmo que nada mais seja estranho.
                var odd = Odd?.Level ?? (Sign.State == SignState.Broken && l != null ? Services.Level.Attention : null);
                if (odd == null || (Odd is { Strong: false } && Report is { Known: true, Hits: 0 })) return l;
                return l is Services.Level.Critical or Services.Level.Attention && l > odd ? l : odd;
            }
        }
    }

    public enum VtPhase { Idle, Reading, Looking }

    /// <summary>
    /// Confere os programas abertos, um a um, sem passar do limite da conta. Fica fora da página para
    /// continuar enquanto a pessoa usa o resto do app.
    /// </summary>
    public sealed class VirusTotalScan
    {
        private readonly string _file;
        private readonly Dictionary<string, VtReport> _cache;
        private CancellationTokenSource? _cts;
        private VtClient? _client;
        private string _clientKey = "";
        internal Func<string, VtClient> NewClient = key => new VtClient(key);
        internal Func<IEnumerable<string>, CancellationToken, Task<Dictionary<string, SignInfo>>> ReadSignatures = Signatures.Read;

        public List<VtProgram> Programs { get; internal set; } = new();
        public VtPhase Phase { get; private set; }
        public string? Problem { get; private set; }
        /// <summary>A chave foi recusada: a tela pede outra.</summary>
        public bool KeyRefused { get; private set; }
        /// <summary>Processos que o Windows não deixou ler.</summary>
        public int Hidden { get; private set; }
        public DateTime? Finished { get; internal set; }
        public int Left { get; private set; }
        /// <summary>O resultado de um programa aberto, para a lista de processos.</summary>
        public VtProgram? Find(string? path) => path == null ? null : Programs.FirstOrDefault(p => p.Path.Same(path));

        public event Action? ListChanged;
        public event Action<VtProgram>? ProgramChanged;
        public event Action? StateChanged;

        public VirusTotalScan(string file)
        {
            _file = file;
#if PREVIA
            // Ensaio da tela contra um servidor de mentira.
            if (Environment.GetEnvironmentVariable("CMO_VT") is { Length: > 0 } url) NewClient = key => new VtClient(key, url, TimeSpan.FromSeconds(6));
#endif
            _cache = (Json.Load<List<VtReport>>(file) ?? new List<VtReport>()).Where(r => r.Hash.Length == 64).GroupBy(r => r.Hash).ToDictionary(g => g.Key, g => g.Last());
        }

        public TimeSpan TimeLeft => TimeSpan.FromTicks((_client?.Step.Ticks ?? 0) * Math.Max(0, Left - 1));
        public void Stop() => _cts?.Cancel();

        /// <summary>Resultado limpo vale uma semana; acusado ou desconhecido, um dia, porque muda rápido.</summary>
        internal VtReport? Cached(string hash) =>
            _cache.Find(hash) is { } r && (DateTime.UtcNow - r.When).TotalDays < (r.Known && r.Hits == 0 ? 7 : 1) ? r : null;

        /// <param name="key">Sem chave, confere só o que dá para saber neste PC.</param>
        public Task Run(string? key, bool includeMicrosoft) => Run(key, includeMicrosoft, () =>
        {
            var groups = ProcessService.Groups(ProcessService.Snapshot());
            var me = System.Diagnostics.Process.GetCurrentProcess().Id;
            var seen = groups.Where(g => g.Path != null && g.Items.All(i => i.Pid != me)).Select(g => new VtProgram { Path = g.Path!, Title = g.Title, Count = g.Items.Count }).ToList();
            // System, Registro e afins não têm arquivo para conferir; os outros sem caminho estão protegidos.
            var hidden = groups.Where(g => g.Path == null && !Virtual.Contains(g.Items[0].Name, StringComparer.OrdinalIgnoreCase)).Sum(g => g.Items.Count);
            return (seen, hidden);
        });

        private static readonly string[] Virtual = { "System", "Idle", "Registry", "Memory Compression", "Secure System" };

        internal async Task Run(string? key, bool includeMicrosoft, Func<(List<VtProgram>, int)> read)
        {
            if (Phase != VtPhase.Idle) return;
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            Phase = VtPhase.Reading; Problem = null; KeyRefused = false; Finished = null; Left = 0;
            StateChanged?.Invoke();
            try
            {
                var (list, hidden) = await Task.Run(read, ct);
                Hidden = hidden;
                var hashes = Task.Run(() => Parallel.ForEach(list, new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = ct }, p =>
                {
                    try { p.Hash = FileHash.Sha256(p.Path, ct); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"Hash de {p.Path}: {ex.Message}"); p.State = VtState.NoAccess; }
                }), ct);
                var signs = await ReadSignatures(list.Select(p => p.Path), ct);
                await hashes;

                foreach (var p in list)
                {
                    if (signs.TryGetValue(p.Path, out var s)) p.Sign = s;
                    p.Odd = Suspicion.Of(p.Path, p.Sign);
                    if (p.State == VtState.NoAccess) continue;
                    if (Cached(p.Hash) is { } r) { p.Report = r; p.State = VtState.Done; }
                    else if (p.Sign.State == SignState.Microsoft && !includeMicrosoft && p.Odd == null) p.State = VtState.Trusted;
                    else if (key == null) p.State = VtState.Local;
                }
                Programs = Sort(list);
                ListChanged?.Invoke();
                if (key == null)
                {
                    Finished = DateTime.Now;
                    Log.Info($"Processos: {list.Count} programas conferidos neste PC, {list.Count(p => p.Odd != null)} estranhos");
                    return;
                }

                if (_client == null || _clientKey != key) { _client?.Dispose(); _client = NewClient(key); _clientKey = key; }
                Phase = VtPhase.Looking;
                // Os mais suspeitos primeiro: sem assinatura, depois os assinados, por último os da Microsoft.
                var queue = list.Where(p => p.State == VtState.Waiting).OrderBy(QueueRank)
                    .ThenBy(p => p.Title, StringComparer.CurrentCultureIgnoreCase).GroupBy(p => p.Hash).ToList();
                Left = queue.Count;
                StateChanged?.Invoke();
                foreach (var same in queue)
                {
                    foreach (var p in same) { p.State = VtState.Checking; ProgramChanged?.Invoke(p); }
                    VtReport report;
                    try { report = await _client.File(same.Key, Left, ct); }
                    catch { foreach (var p in same) { p.State = VtState.Waiting; ProgramChanged?.Invoke(p); } throw; }
                    _cache[report.Hash] = report;
                    Left--;
                    foreach (var p in same) { p.Report = report; p.State = VtState.Done; ProgramChanged?.Invoke(p); }
                    Save();
                    StateChanged?.Invoke();
                }
                Finished = DateTime.Now;
                Log.Info($"VirusTotal: {list.Count(p => p.State == VtState.Done)} programas conferidos, {list.Count(p => p.Level is Level.Attention or Level.Critical)} para olhar");
            }
            catch (OperationCanceledException) { Problem = "Interrompido. O que já foi conferido fica guardado."; }
            catch (VtException ex) { Log.Warn("VirusTotal: " + ex.Message); Problem = ex.Message; KeyRefused = ex.Problem == VtProblem.BadKey; }
            catch (Exception ex) { Log.Error("VirusTotal", ex); Problem = ex.GetBaseException().Message; }
            finally
            {
                Phase = VtPhase.Idle;
                _cts?.Dispose();
                _cts = null;
                StateChanged?.Invoke();
            }
        }

        /// <summary>O que merece atenção em cima; o que está em ordem, embaixo.</summary>
        internal static List<VtProgram> Sort(IEnumerable<VtProgram> list) => list.OrderBy(Rank).ThenBy(p => p.Title, StringComparer.CurrentCultureIgnoreCase).ToList();

        internal static int QueueRank(VtProgram p) => p.Odd != null ? 0 : p.Sign.State switch { SignState.Broken => 0, SignState.Unsigned => 1, SignState.Unknown => 2, SignState.Signed => 3, _ => 4 };

        internal static int Rank(VtProgram p) => p.Level switch
        {
            Level.Critical => 0, Level.Attention => 1, Level.Info => 3, Level.Unknown => 4, Level.Ok => p.State == VtState.Trusted ? 6 : 5, _ => 2
        };

        /// <summary>Uma frase com o resultado geral.</summary>
        public string Summary()
        {
            int bad = Programs.Count(p => p.Report?.Hits > 3), odd = Programs.Count(p => p.Level == Level.Critical) - bad, few = Programs.Count(p => p.Level == Level.Attention), done = Programs.Count(p => p.State is VtState.Done or VtState.Local);
            if (bad > 0) return Fmt.Count(bad, "programa acusado", "programas acusados") + " por vários antivírus";
            if (odd > 0) return Fmt.Count(odd, "programa muito estranho", "programas muito estranhos");
            if (few > 0) return Fmt.Count(few, "programa para olhar", "programas para olhar") + " com calma";
            if (done == 0) return "Nenhum programa conferido ainda";
            return Programs.Any(p => p.State == VtState.Local) ? $"Nada estranho em {Fmt.Count(Programs.Count, "programa", "programas")}" : $"Nada malicioso em {Fmt.Count(done, "programa", "programas")}";
        }

        private void Save()
        {
            try { Json.Save(_file, _cache.Values.Where(r => (DateTime.UtcNow - r.When).TotalDays < 30).ToList()); }
            catch (Exception ex) { Log.Error("Gravar resultados do VirusTotal", ex); }
        }
    }
}
