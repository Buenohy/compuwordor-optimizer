using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    public sealed class DnsResult
    {
        public DnsPreset Provider { get; internal set; } = null!;
        /// <summary>O tempo do meio entre as respostas, em milissegundos. Nulo: não respondeu.</summary>
        public double? Ms { get; internal set; }
        public int Asked { get; internal set; }
        public int Answered { get; internal set; }
        /// <summary>É o que o PC usa agora.</summary>
        public bool Current { get; internal set; }
        public bool Finished { get; internal set; }
        /// <summary>Respondeu a quase tudo: dá para confiar no tempo.</summary>
        public bool Reliable => Ms != null && Answered >= Asked * .9;
    }

    /// <summary>
    /// Mede quanto cada DNS demora para responder a partir deste PC: pergunta direto a cada servidor o endereço de sites
    /// que todo mundo abre, sem passar pelo cache do Windows. Não muda nada.
    /// </summary>
    public static class DnsBench
    {
        /// <summary>Os mesmos da lista de troca, para o mais rápido estar a um clique.</summary>
        public static readonly DnsPreset[] Providers = NetworkService.Presets.Where(p => p.Servers.Length > 0).ToArray();

        internal static readonly string[] Sites = { "www.google.com", "www.youtube.com", "web.whatsapp.com", "www.instagram.com", "www.globo.com", "www.uol.com.br", "www.mercadolivre.com.br", "www.netflix.com", "store.steampowered.com", "www.microsoft.com", "discord.com", "www.gov.br" };

        /// <summary>Três servidores por vez, para um não atrapalhar o tempo do outro. Avisa a cada um que termina.</summary>
        public static async Task<List<DnsResult>> Run(AdapterInfo? adapter, Action<List<DnsResult>> progress, CancellationToken ct, int port = 53, IEnumerable<DnsPreset>? providers = null)
        {
            if (Samples.Dns != null) return Samples.Dns();
            var list = (providers ?? Providers).Select(p => new DnsResult { Provider = p, Current = adapter != null && adapter.Dns.Any(d => p.Servers.Contains(d)) }).ToList();
            // O DNS de agora entra na comparação mesmo quando não é um dos conhecidos: costuma ser o do roteador ou do provedor.
            if (adapter != null && !list.Any(r => r.Current) && adapter.Dns.FirstOrDefault(d => IPAddress.TryParse(d, out var a) && a.AddressFamily == AddressFamily.InterNetwork) is { } mine)
                list.Insert(0, new DnsResult { Provider = new DnsPreset("O de agora", mine, mine), Current = true });
            progress(list);
            using var turn = new SemaphoreSlim(3);
            await Task.WhenAll(list.Select(async r =>
            {
                await turn.WaitAsync(ct);
                try { await Task.Run(() => Measure(r, port, ct), ct); }
                finally { turn.Release(); }
                r.Finished = true;
                lock (list) progress(list);
            }));
            Log.Info("DNS mais rápido: " + string.Join(", ", Ranked(list).Take(3).Select(r => $"{r.Provider.Name} {Fmt.Ms(r.Ms ?? 0)}")));
            return Ranked(list);
        }

        /// <summary>Do mais rápido para o mais lento; quem não respondeu direito fica no fim.</summary>
        public static List<DnsResult> Ranked(IEnumerable<DnsResult> list) => list.OrderByDescending(r => r.Reliable).ThenBy(r => r.Ms ?? double.MaxValue).ToList();

        /// <summary>
        /// O que vale trocar. Diferença de poucos milissegundos ninguém nota: nesse caso, o de agora continua sendo a melhor escolha.
        /// </summary>
        public static DnsResult? Best(IReadOnlyList<DnsResult> list)
        {
            var first = Ranked(list).FirstOrDefault(r => r.Reliable);
            var now = list.FirstOrDefault(r => r.Current && r.Reliable);
            return now != null && first != null && now.Ms - first.Ms <= Math.Max(4, first.Ms!.Value * .2) ? now : first;
        }

        private static void Measure(DnsResult r, int port, CancellationToken ct)
        {
            var server = r.Provider.Servers.Select(s => IPAddress.TryParse(s, out var a) ? a : null).FirstOrDefault(a => a?.AddressFamily == AddressFamily.InterNetwork);
            if (server == null) return;
            var times = new List<double>();
            Ask(server, port, "www.example.com", 1000); // acorda a conexão; não conta
            foreach (var site in Sites)
            {
                ct.ThrowIfCancellationRequested();
                r.Asked++;
                if (Ask(server, port, site, 1000) is { } ms) { times.Add(ms); r.Answered++; }
                else if (r.Asked >= 3 && r.Answered == 0) break; // bloqueado nesta rede
            }
            times.Sort();
            if (times.Count > 0) r.Ms = times.Count % 2 == 1 ? times[times.Count / 2] : (times[times.Count / 2 - 1] + times[times.Count / 2]) / 2;
        }

        private static int _id = Environment.TickCount & 0xFFFF;

        /// <summary>Uma pergunta e a espera pela resposta dela. Nulo se não veio a tempo ou veio com erro.</summary>
        internal static double? Ask(IPAddress server, int port, string site, int timeout)
        {
            var id = (ushort)Interlocked.Increment(ref _id);
            using var udp = new UdpClient(server.AddressFamily);
            try
            {
                udp.Client.ReceiveTimeout = timeout;
                udp.Connect(server, port);
                var question = Question(id, site);
                var clock = Stopwatch.StartNew();
                udp.Send(question, question.Length);
                while (clock.ElapsedMilliseconds < timeout)
                {
                    IPEndPoint? from = null;
                    var reply = udp.Receive(ref from);
                    if (IsAnswer(reply, id)) return clock.Elapsed.TotalMilliseconds;
                }
            }
            catch (SocketException) { }
            return null;
        }

        /// <summary>Pergunta "qual é o endereço IPv4 deste nome?", no formato da RFC 1035.</summary>
        internal static byte[] Question(ushort id, string site)
        {
            var b = new List<byte> { (byte)(id >> 8), (byte)id, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0 };
            foreach (var part in site.Split('.')) { b.Add((byte)part.Length); b.AddRange(Encoding.ASCII.GetBytes(part)); }
            b.AddRange(new byte[] { 0, 0, 1, 0, 1 });
            return b.ToArray();
        }

        /// <summary>É a resposta desta pergunta e veio sem erro.</summary>
        internal static bool IsAnswer(byte[] b, ushort id) => b.Length >= 12 && ((b[0] << 8) | b[1]) == id && (b[2] & 0x80) != 0 && (b[3] & 0x0F) == 0;
    }

    /// <summary>Um trecho do caminho entre o PC e a internet.</summary>
    public sealed class RouteHop
    {
        public string Name { get; internal set; } = "";
        public string Icon { get; internal set; } = "";
        public string Detail { get; internal set; } = "";
        /// <summary>Tempo de ida e volta até aqui; nulo no próprio PC ou quando não responde.</summary>
        public double? Ms { get; internal set; }
        public Level Level { get; internal set; } = Level.Unknown;
    }

    /// <summary>O caminho da conexão, com o tempo até cada ponto, para dizer de quem é a demora.</summary>
    public static class NetRoute
    {
        public static async Task<List<RouteHop>> Read(IRegistryStore reg, Action<List<RouteHop>>? progress, CancellationToken ct)
        {
            if (Samples.Route != null) return Samples.Route();
            var a = await Task.Run(() => NetworkService.Primary(reg), ct);
            var pc = new RouteHop { Name = "Este PC", Icon = "desktop-tower", Detail = a?.Ip ?? "Sem endereço", Level = a == null ? Level.Critical : Level.Ok };
            var nic = new RouteHop { Name = a?.IsWifi == true ? "Wi-Fi" : "Cabo", Icon = a?.IsWifi == true ? "wifi-high" : "network", Detail = a == null ? "Desconectado" : a.Speed > 0 ? Fmt.Speed(a.Speed) : a.Name, Level = a == null ? Level.Critical : Level.Ok };
            var router = new RouteHop { Name = "Roteador", Icon = "broadcast", Detail = a?.Gateway?.ToString() ?? "Não informado" };
            var dns = new RouteHop { Name = "DNS", Icon = "tree-structure", Detail = a?.Dns.FirstOrDefault() ?? "Não informado" };
            var net = new RouteHop { Name = "Internet", Icon = "globe", Detail = "1.1.1.1" };
            var list = new List<RouteHop> { pc, nic, router, dns, net };
            progress?.Invoke(list);
            if (a == null) return list;

            if (a.Gateway != null)
            {
                var p = await NetworkService.Ping(a.Gateway, 6, ct);
                (router.Ms, router.Level) = Rate(p, 15, 60);
                if (p.Received == 0) { router.Level = Level.Info; router.Detail += ", não responde ao teste"; }
                progress?.Invoke(list);
            }
            if (a.Dns.Select(d => IPAddress.TryParse(d, out var x) ? x : null).FirstOrDefault(x => x != null) is { } server)
            {
                var times = await Task.Run(() => DnsBench.Sites.Take(5).Select(s => DnsBench.Ask(server, 53, s, 1000)).ToList(), ct);
                var good = times.Where(t => t != null).Select(t => t!.Value).OrderBy(t => t).ToList();
                dns.Ms = good.Count > 0 ? good[good.Count / 2] : null;
                dns.Level = good.Count == 0 ? Level.Info : good.Count < 4 || dns.Ms > 120 ? Level.Attention : Level.Ok;
                if (good.Count == 0) dns.Detail += ", não responde ao teste";
                progress?.Invoke(list);
            }
            var far = await NetworkService.Ping(IPAddress.Parse("1.1.1.1"), 8, ct);
            if (far.Received == 0) { far = await NetworkService.Ping(IPAddress.Parse("8.8.8.8"), 8, ct); net.Detail = "8.8.8.8"; }
            (net.Ms, net.Level) = Rate(far, 90, 200);
            if (far.Received == 0) net.Detail = "Sem resposta";
            else if (far.Received < far.Sent) { net.Detail = $"{Fmt.Percent(1 - (double)far.Received / far.Sent)} de perda"; net.Level = Level.Attention; }
            progress?.Invoke(list);
            return list;
        }

        private static (double?, Level) Rate(NetworkService.PingStats p, double slow, double bad) =>
            p.Received == 0 ? (null, Level.Critical) : (p.Average, p.Average > bad ? Level.Critical : p.Average > slow ? Level.Attention : Level.Ok);

        /// <summary>Onde está a demora, em uma frase.</summary>
        public static string Verdict(IReadOnlyList<RouteHop> hops)
        {
            if (hops.Count < 5) return "";
            var (nic, router, dns, net) = (hops[1], hops[2], hops[3], hops[4]);
            if (nic.Level == Level.Critical) return "O PC está sem rede. Confira o cabo ou ligue o Wi-Fi.";
            if (net.Ms == null) return router.Ms != null ? "O roteador responde, mas a internet não. Reinicie o roteador ou fale com o provedor." : "Nada responde depois do PC. Reinicie o roteador.";
            if (router.Ms > 15) return nic.Icon == "wifi-high" ? "A demora começa no Wi-Fi: chegue mais perto do roteador, use a rede de 5 GHz ou um cabo." : "A demora começa entre o PC e o roteador. Troque o cabo ou a porta do roteador.";
            if (net.Level != Level.Ok) return router.Ms != null ? "Dentro de casa está bom. A demora ou a perda está no provedor de internet." : "A internet está lenta ou perdendo pacotes. Pode ser o roteador ou o provedor.";
            if (dns.Level == Level.Attention) return "A conexão está boa, mas o DNS demora: os sites levam mais tempo para começar a abrir. Veja abaixo qual é o mais rápido.";
            return "Nenhum trecho está atrasando a conexão.";
        }
    }
}
