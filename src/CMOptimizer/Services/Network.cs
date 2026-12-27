using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    public sealed class AdapterInfo
    {
        public string Id { get; internal set; } = "";
        public int Index { get; internal set; }
        public string Name { get; internal set; } = "";
        public string Device { get; internal set; } = "";
        public string Type { get; internal set; } = "";
        public long Speed { get; internal set; }
        public string Ip { get; internal set; } = "";
        public IPAddress? Gateway { get; internal set; }
        public List<string> Dns { get; internal set; } = new();
        public bool DnsIsManual { get; internal set; }
        public bool IsWifi { get; internal set; }
    }

    public sealed class NetStep
    {
        public string Title { get; internal set; } = "";
        public string Detail { get; internal set; } = "";
        public Level Level { get; internal set; } = Level.Unknown;
        public bool Running { get; internal set; }
    }

    public sealed class DnsPreset
    {
        public string Name { get; }
        public string Note { get; }
        public string[] Servers { get; }
        public DnsPreset(string name, string note, params string[] servers) { Name = name; Note = note; Servers = servers; }
    }

    public sealed class NetUser { public string Name { get; internal set; } = ""; public string? Path { get; internal set; } public int Connections { get; internal set; } public List<string> Remotes { get; } = new(); }

    public static class NetworkService
    {
        public static readonly DnsPreset[] Presets =
        {
            new("Automático", "do roteador"),
            new("Cloudflare", "1.1.1.1", "1.1.1.1", "1.0.0.1", "2606:4700:4700::1111", "2606:4700:4700::1001"),
            new("Google", "8.8.8.8", "8.8.8.8", "8.8.4.4", "2001:4860:4860::8888", "2001:4860:4860::8844"),
            new("Quad9", "bloqueia sites maliciosos", "9.9.9.9", "149.112.112.112", "2620:fe::fe", "2620:fe::9"),
            new("AdGuard", "bloqueia anúncios", "94.140.14.14", "94.140.15.15", "2a10:50c0::ad1:ff", "2a10:50c0::ad2:ff"),
            new("OpenDNS", "da Cisco, bloqueia golpes", "208.67.222.222", "208.67.220.220", "2620:119:35::35", "2620:119:53::53"),
            new("Control D", "sem filtro", "76.76.2.0", "76.76.10.0", "2606:1a40::", "2606:1a40:1::"),
            new("UltraDNS", "sem filtro, da DigiCert", "64.6.64.6", "64.6.65.6", "2620:74:1b::1:1", "2620:74:1c::2:2"),
            new("NextDNS", "sem filtro", "45.90.28.0", "45.90.30.0", "2a07:a8c0::", "2a07:a8c1::"),
            new("Comodo", "bloqueia golpes", "8.26.56.26", "8.20.247.20")
        };

        public static AdapterInfo? Primary(IRegistryStore reg)
        {
            try
            {
                var best = NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                    .Select(n => (Nic: n, Props: n.GetIPProperties()))
                    .Select(x => (x.Nic, x.Props, Gateway: x.Props.GatewayAddresses.Select(g => g.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any))))
                    .OrderByDescending(x => x.Gateway != null)
                    .ThenBy(x => IsVirtual(x.Nic.Description))
                    .ThenByDescending(x => x.Nic.Speed).FirstOrDefault();
                if (best.Nic == null) return null;
                var wifi = best.Nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
                int index = 0;
                try { index = best.Props.GetIPv4Properties()?.Index ?? 0; } catch (NetworkInformationException) { }
                return new AdapterInfo
                {
                    Id = best.Nic.Id, Index = index, Name = best.Nic.Name, Device = best.Nic.Description, IsWifi = wifi,
                    Type = wifi ? "Wi-Fi" : best.Nic.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? "Cabo" : "Rede",
                    Speed = best.Nic.Speed,
                    Ip = best.Props.UnicastAddresses.Select(a => a.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)?.ToString() ?? "",
                    Gateway = best.Gateway,
                    Dns = best.Props.DnsAddresses.Where(a => !a.IsIPv6SiteLocal).Select(a => a.ToString()).Distinct().ToList(),
                    DnsIsManual = ManualDns(reg, best.Nic.Id).Length > 0
                };
            }
            catch (Exception ex) { Log.Warn("Adaptador de rede: " + ex.Message); return null; }
        }

        private static bool IsVirtual(string d) => d.Has("virtual") || d.Has("hyper-v") || d.Has("vmware") || d.Has("tap-") || d.Has("wireguard") || d.Has("vpn");

        // ---------- diagnóstico ----------

        public static async Task Check(IRegistryStore reg, Action<NetStep> report, CancellationToken ct)
        {
            async Task Step(string title, Func<NetStep, Task> run)
            {
                ct.ThrowIfCancellationRequested();
                var s = new NetStep { Title = title, Running = true, Detail = "Testando..." };
                report(s);
                try { await run(s); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) { s.Level = Level.Critical; s.Detail = ex.GetBaseException().Message; }
                s.Running = false;
                report(s);
            }

            AdapterInfo? a = null;
            await Step("Adaptador", s => Task.Run(() =>
            {
                a = Primary(reg);
                if (a == null) { s.Level = Level.Critical; s.Detail = "Nenhuma rede conectada. Confira o cabo ou ligue o Wi-Fi."; return; }
                s.Level = Level.Ok;
                s.Detail = $"{a.Name}: {a.Type}" + (a.Speed > 0 ? $", {Fmt.Speed(a.Speed)}" : "");
                if (!a.IsWifi && a.Speed is > 0 and <= 100_000_000)
                {
                    s.Level = Level.Attention;
                    s.Detail += ". O cabo ou a porta limita a 100 Mbps; um cabo Cat5e ou melhor chega a 1 Gbps.";
                }
            }, ct));
            if (a == null) return;

            await Step("Endereço IP", s =>
            {
                bool bad = a.Ip.Length == 0 || a.Ip.StartsWith("169.254.", StringComparison.Ordinal);
                s.Level = bad ? Level.Critical : Level.Ok;
                s.Detail = bad ? "O roteador não entregou um endereço. Tente renovar o IP." : a.Ip;
                return Task.CompletedTask;
            });

            await Step("Roteador", async s =>
            {
                if (a.Gateway == null) { s.Level = Level.Attention; s.Detail = "A rede não informou um roteador."; return; }
                var p = await Ping(a.Gateway, 4, ct);
                s.Level = p.Received == 0 ? Level.Info : p.Average > 30 ? Level.Attention : Level.Ok;
                s.Detail = p.Received == 0 ? $"{a.Gateway} não respondeu ao ping. Alguns roteadores bloqueiam; siga para o próximo teste."
                    : $"{a.Gateway} respondeu em {Fmt.Ms(p.Average)}" + (p.Average > 30 ? ". Sinal de Wi-Fi fraco ou rede cheia." : "");
            });

            await Step("Internet", async s =>
            {
                var ok = await Tcp("1.1.1.1", 443, ct) || await Tcp("8.8.8.8", 443, ct);
                s.Level = ok ? Level.Ok : Level.Critical;
                s.Detail = ok ? "Conectada" : "Sem saída para a internet. Reinicie o roteador ou fale com o provedor.";
            });

            await Step("DNS", async s =>
            {
                var find = Task.Run(() => Resolve("www.microsoft.com"));
                var ms = await Task.WhenAny(find, Task.Delay(6000, ct)) == find ? await find : null;
                if (ms == null) { s.Level = Level.Critical; s.Detail = "O DNS não respondeu. Limpe o cache ou troque o DNS abaixo."; return; }
                s.Level = ms > 400 ? Level.Attention : Level.Ok;
                s.Detail = $"{(a.Dns.Count > 0 ? string.Join(", ", a.Dns.Take(2)) : "Servidor padrão")} respondeu em {Fmt.Ms(ms.Value)}" +
                           (ms > 400 ? ". Está lento; experimente outro DNS." : "");
            });

            await Step("Navegação", async s =>
            {
                using var http = Client(8);
                var text = await http.GetStringAsync("http://www.msftconnecttest.com/connecttest.txt");
                bool ok = text.Trim() == "Microsoft Connect Test";
                s.Level = ok ? Level.Ok : Level.Attention;
                s.Detail = ok ? "Sites abrem normalmente" : "Esta rede pede login ou aceite. Abra o navegador para entrar.";
            });

            await Step("Estabilidade", async s =>
            {
                var p = await Ping(IPAddress.Parse("1.1.1.1"), 12, ct);
                if (p.Received == 0) p = await Ping(IPAddress.Parse("8.8.8.8"), 12, ct);
                if (p.Received == 0) { s.Level = Level.Info; s.Detail = "A rede bloqueia ping; não deu para medir."; return; }
                var loss = 1 - (double)p.Received / p.Sent;
                s.Level = loss > 0.1 || p.Average > 150 || p.Jitter > 40 ? Level.Attention : Level.Ok;
                s.Detail = $"Latência {Fmt.Ms(p.Average)}, variação {Fmt.Ms(p.Jitter)}, perda {Fmt.Percent(loss)}";
            });

            await Step("Desvios", s =>
            {
                var notes = new List<string>();
                const string key = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
                if (reg.GetInt(Hive.CurrentUser, key, "ProxyEnable") == 1) notes.Add("proxy ligado: " + (reg.GetText(Hive.CurrentUser, key, "ProxyServer") ?? "?"));
                var hosts = HostsEntries();
                if (hosts > 0) notes.Add(Fmt.Count(hosts, "endereço fixado", "endereços fixados") + " no arquivo hosts");
                s.Level = notes.Count == 0 ? Level.Ok : Level.Info;
                s.Detail = notes.Count == 0 ? "Sem proxy e sem endereços fixados" : string.Join("; ", notes) + ". Confira se foi você.";
                return Task.CompletedTask;
            });
        }

        /// <summary>Pergunta direto ao servidor, sem usar o cache do Windows. Devolve o tempo ou nulo se ninguém respondeu.</summary>
        private static double? Resolve(string name)
        {
            var clock = Stopwatch.StartNew();
            try
            {
                // 1 = endereço IPv4; 0x8 = ignora o cache; 0x40 = ignora o arquivo hosts
                var status = Native.DnsQuery(name, 1, 0x8 | 0x40, IntPtr.Zero, out var records, IntPtr.Zero);
                var time = clock.Elapsed.TotalMilliseconds;
                if (records != IntPtr.Zero) Native.DnsFree(records, 1);
                if (status == 0) return time;
                Log.Warn($"DNS: código {status}");
            }
            catch (EntryPointNotFoundException) { }
            clock.Restart();
            try { return Dns.GetHostAddresses(name).Length > 0 ? clock.Elapsed.TotalMilliseconds : null; }
            catch (SocketException ex) { Log.Warn("DNS: " + ex.Message); return null; }
        }

        private static int HostsEntries()
        {
            try
            {
                return File.ReadLines(Path.Combine(Runner.System32, @"drivers\etc\hosts")).Select(l => l.Trim())
                    .Count(l => l.Length > 0 && l[0] != '#' && !l.Has("localhost") && !l.Has("host.docker.internal") && !l.Has("kubernetes.docker.internal") && !l.Has("gateway.docker.internal"));
            }
            catch { return 0; }
        }

        public struct PingStats { public int Sent, Received; public double Average, Jitter; }

        public static async Task<PingStats> Ping(IPAddress address, int count, CancellationToken ct)
        {
            var times = new List<long>();
            using var ping = new Ping();
            for (int i = 0; i < count; i++)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var r = await ping.SendPingAsync(address, 1500);
                    if (r.Status == IPStatus.Success) times.Add(r.RoundtripTime);
                }
                catch (PingException) { }
                if (i < count - 1) await Task.Delay(120, ct);
            }
            var s = new PingStats { Sent = count, Received = times.Count };
            if (times.Count > 0) s.Average = times.Average();
            if (times.Count > 1) s.Jitter = times.Zip(times.Skip(1), (x, y) => Math.Abs((double)x - y)).Average();
            return s;
        }

        private static async Task<bool> Tcp(string ip, int port, CancellationToken ct)
        {
            using var c = new TcpClient();
            try
            {
                var connect = c.ConnectAsync(ip, port);
                if (await Task.WhenAny(connect, Task.Delay(3500, ct)) != connect) return false;
                await connect;
                return true;
            }
            catch (SocketException) { return false; }
        }

        private static HttpClient Client(int seconds)
        {
            ServicePointManager.DefaultConnectionLimit = Math.Max(ServicePointManager.DefaultConnectionLimit, 16);
            return Web.Client(TimeSpan.FromSeconds(seconds));
        }

        // ---------- velocidade ----------

        /// <summary>Baixa e envia dados de teste do servidor público da Cloudflare por alguns segundos.</summary>
        public static Task<(double Down, double Up)> SpeedTest(Action<string, double> live, CancellationToken ct) =>
            SpeedTest("https://speed.cloudflare.com", 8, 6, live, ct);

        internal static async Task<(double Down, double Up)> SpeedTest(string server, int downSeconds, int upSeconds, Action<string, double> live, CancellationToken ct)
        {
            using var http = Client(60);
            http.DefaultRequestHeaders.ExpectContinue = false; // evita uma ida e volta extra em cada envio
            var down = await Measure(downSeconds, 6, () => async (add, stop) =>
            {
                using var r = await http.GetAsync(server + "/__down?bytes=25000000", HttpCompletionOption.ResponseHeadersRead, stop);
                r.EnsureSuccessStatusCode();
                using var s = await r.Content.ReadAsStreamAsync();
                var buf = new byte[65536];
                int n;
                while ((n = await s.ReadAsync(buf, 0, buf.Length, stop)) > 0) add(n);
            }, v => live("Recebendo", v), ct);

            // Só conta o que o servidor confirmou: o Windows aceita dados na fila antes de eles saírem de verdade.
            // O tamanho de cada envio se ajusta à conexão para as confirmações virem várias vezes por segundo.
            var payload = new byte[8 << 20];
            new Random(7).NextBytes(payload);
            var up = await Measure(upSeconds, 4, () =>
            {
                int size = 64 << 10;
                var clock = new Stopwatch();
                return async (add, stop) =>
                {
                    clock.Restart();
                    using var content = new ByteArrayContent(payload, 0, size);
                    using var r = await http.PostAsync(server + "/__up", content, stop);
                    r.EnsureSuccessStatusCode();
                    add(size);
                    if (clock.ElapsedMilliseconds < 200) size = Math.Min(size * 2, payload.Length);
                    else if (clock.ElapsedMilliseconds > 900) size = Math.Max(size / 2, 64 << 10);
                };
            }, v => live("Enviando", v), ct);
            Log.Info($"Velocidade: {Fmt.Speed(down)} recebendo, {Fmt.Speed(up)} enviando");
            return (down, up);
        }

        private static async Task<double> Measure(int seconds, int workers, Func<Func<Action<int>, CancellationToken, Task>> create, Action<double> live, CancellationToken ct)
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            long total = 0;
            Exception? failure = null;
            async Task Worker()
            {
                var work = create();
                try { while (!stop.IsCancellationRequested) await work(n => Interlocked.Add(ref total, n), stop.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { }
                catch (Exception ex) { if (!stop.IsCancellationRequested) failure = ex; }
            }
            var tasks = Enumerable.Range(0, workers).Select(_ => Task.Run(Worker)).ToArray();
            var clock = Stopwatch.StartNew();
            var marks = new List<(double T, long B)> { (0, 0) };
            while (clock.Elapsed.TotalSeconds < seconds && !tasks.All(t => t.IsCompleted))
            {
                await Task.Delay(250, ct);
                marks.Add((clock.Elapsed.TotalSeconds, Interlocked.Read(ref total)));
                // média dos últimos 2 segundos
                var from = marks.Last(m => m.T <= Math.Max(0, clock.Elapsed.TotalSeconds - 2));
                var last = marks[marks.Count - 1];
                if (last.T > from.T) live((last.B - from.B) * 8 / (last.T - from.T));
            }
            stop.Cancel();
            await Task.WhenAll(tasks);
            if (total == 0) throw new InvalidOperationException("O servidor de teste não respondeu. " + (failure?.GetBaseException().Message ?? ""));
            // Descarta o primeiro segundo e meio, em que a conexão ainda está acelerando.
            var start = marks.LastOrDefault(m => m.T <= 1.5);
            var end = marks[marks.Count - 1];
            return end.T - start.T > 1 ? (end.B - start.B) * 8 / (end.T - start.T) : end.B * 8 / Math.Max(0.1, end.T);
        }

        // ---------- reparos ----------

        private static string Tool(string name) => Path.Combine(Runner.System32, name);

        public static async Task FlushDns()
        {
            var r = await Runner.Run(Tool("ipconfig.exe"), "/flushdns", timeoutMs: 20000);
            if (!r.Ok) throw new InvalidOperationException("O Windows não limpou o cache de DNS.");
        }

        public static async Task RenewIp(IRegistryStore reg, AdapterInfo? adapter)
        {
            if (adapter == null) throw new InvalidOperationException("Nenhuma rede conectada. Confira o cabo ou ligue o Wi-Fi.");
            if (reg.GetInt(Hive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\" + adapter.Id, "EnableDHCP") == 0)
                throw new InvalidOperationException("Esta placa usa um IP fixo, definido à mão. O roteador não pode trocar.");
            var name = "\"" + adapter.Name + "\"";
            await Runner.Run(Tool("ipconfig.exe"), "/release " + name, timeoutMs: 30000);
            await Runner.Run(Tool("ipconfig.exe"), "/renew " + name, timeoutMs: 60000);
            // O código de saída acusa erro até por outra placa desconectada; o que vale é ter um endereço.
            var now = await Task.Run(() => Primary(reg));
            if (now == null || now.Ip.Length == 0 || now.Ip.StartsWith("169.254.", StringComparison.Ordinal))
                throw new InvalidOperationException("O roteador não respondeu ao pedido de um IP novo. Reinicie o roteador.");
        }

        public static async Task ResetStack()
        {
            var a = await Runner.Run(Tool("netsh.exe"), "winsock reset", timeoutMs: 30000);
            await Runner.Run(Tool("netsh.exe"), "int ip reset", timeoutMs: 30000); // devolve 1 mesmo quando funciona em parte
            if (!a.Ok) throw new InvalidOperationException("O Windows recusou a redefinição: " + (a.Output + a.Error).Trim());
        }

        // ---------- DNS ----------

        public static string ManualDns(IRegistryStore reg, string adapterId)
        {
            var v4 = reg.GetText(Hive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\" + adapterId, "NameServer") ?? "";
            var v6 = reg.GetText(Hive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\Tcpip6\Parameters\Interfaces\" + adapterId, "NameServer") ?? "";
            return string.Join(",", (v4 + "," + v6).Split(',', ' ').Where(x => x.Length > 0));
        }

        /// <summary>Troca o DNS da placa. A lista vazia volta ao automático.</summary>
        public static void SetDns(string adapterId, string servers)
        {
            // O número da placa muda quando o PC reinicia; o identificador, não.
            var nic = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.Id.Same(adapterId))
                ?? throw new InvalidOperationException("Essa placa de rede não está conectada agora. Conecte e tente de novo.");
            int index;
            try { index = nic.GetIPProperties().GetIPv4Properties().Index; }
            catch (NetworkInformationException) { index = nic.GetIPProperties().GetIPv6Properties().Index; }
            if (!WindowsVersion.Current.Is8)
            {
                foreach (var line in NetshDns(index, servers))
                {
                    var n = Runner.Run(Tool("netsh.exe"), line, timeoutMs: 40000).GetAwaiter().GetResult();
                    // Sem IPv6 na placa, só a parte do IPv6 falha.
                    if (!n.Ok && line.Contains("ipv4")) throw new InvalidOperationException("O Windows recusou a troca do DNS: " + (n.Output + n.Error).Trim());
                }
                FlushDns().GetAwaiter().GetResult();
                return;
            }
            // Só endereços IP de verdade chegam ao comando.
            var ips = servers.Split(',').Where(s => IPAddress.TryParse(s, out _)).Select(s => "'" + s + "'").ToArray();
            // Zera antes: sem isso, um IPv6 fixado continuaria valendo ao trocar só o IPv4.
            var script = $"Set-DnsClientServerAddress -InterfaceIndex {index} -ResetServerAddresses; " +
                (ips.Length == 0 ? "" : $"Set-DnsClientServerAddress -InterfaceIndex {index} -ServerAddresses ({string.Join(",", ips)}); ") + "Clear-DnsClientCache";
            var r = Runner.PowerShell(script, default, 40000).GetAwaiter().GetResult();
            if (!r.Ok) throw new InvalidOperationException("O Windows recusou a troca do DNS: " + r.Error.Trim());
        }

        /// <summary>O Windows 7 não tem Set-DnsClientServerAddress; o netsh faz o mesmo, um endereço por vez.</summary>
        internal static List<string> NetshDns(int index, string servers)
        {
            var lines = new List<string>();
            var ips = servers.Split(',').Select(s => (Text: s.Trim(), Ip: IPAddress.TryParse(s.Trim(), out var a) ? a : null)).Where(x => x.Ip != null).ToList();
            foreach (var (name, family) in new[] { ("ipv4", AddressFamily.InterNetwork), ("ipv6", AddressFamily.InterNetworkV6) })
            {
                lines.Add($"interface {name} set dnsservers name={index} source=dhcp");
                int i = 0;
                foreach (var (text, _) in ips.Where(x => x.Ip!.AddressFamily == family))
                    lines.Add(++i == 1 ? $"interface {name} set dnsservers name={index} source=static address={text} validate=no" : $"interface {name} add dnsservers name={index} address={text} index={i} validate=no");
            }
            return lines;
        }

        // ---------- quem está usando a rede ----------

        public static List<NetUser> Users()
        {
            if (Samples.NetUsers != null) return Samples.NetUsers();
            var map = new Dictionary<int, List<string>>();
            ReadTable(2, 24, (p, o) => (Marshal.ReadInt32(p, o), new IPAddress(ReadBytes(p, o + 12, 4)), Port(p, o + 16), Marshal.ReadInt32(p, o + 20)), map);
            ReadTable(23, 56, (p, o) => (Marshal.ReadInt32(p, o + 48), new IPAddress(ReadBytes(p, o + 24, 16)), Port(p, o + 44), Marshal.ReadInt32(p, o + 52)), map);
            var result = new Dictionary<string, NetUser>(StringComparer.OrdinalIgnoreCase);
            foreach (var g in ProcessService.Read())
            {
                var remotes = g.Items.Where(i => map.ContainsKey(i.Pid)).SelectMany(i => map[i.Pid]).ToList();
                if (remotes.Count == 0) continue;
                var u = new NetUser { Name = g.Title, Path = g.Path, Connections = remotes.Count };
                u.Remotes.AddRange(remotes.Distinct().Take(6));
                result[g.Key] = u;
            }
            return result.Values.OrderByDescending(u => u.Connections).ThenBy(u => u.Name).ToList();
        }

        private static byte[] ReadBytes(IntPtr p, int offset, int count) { var b = new byte[count]; Marshal.Copy(IntPtr.Add(p, offset), b, 0, count); return b; }
        private static int Port(IntPtr p, int offset) => (Marshal.ReadByte(p, offset) << 8) | Marshal.ReadByte(p, offset + 1);

        private static void ReadTable(int family, int rowSize, Func<IntPtr, int, (int State, IPAddress Remote, int Port, int Pid)> row, Dictionary<int, List<string>> map)
        {
            int size = 0;
            Native.GetExtendedTcpTable(IntPtr.Zero, ref size, false, family, 4, 0);
            if (size == 0) return;
            size += 4096;
            var buf = Marshal.AllocHGlobal(size);
            try
            {
                if (Native.GetExtendedTcpTable(buf, ref size, false, family, 4, 0) != 0) return;
                int n = Marshal.ReadInt32(buf);
                for (int i = 0; i < n; i++)
                {
                    var (state, remote, port, pid) = row(buf, 4 + i * rowSize);
                    if (state != 5 || IPAddress.IsLoopback(remote)) continue; // só conexões abertas para fora
                    if (!map.TryGetValue(pid, out var l)) map[pid] = l = new List<string>();
                    l.Add(remote.IsIPv4MappedToIPv6 ? $"{remote.MapToIPv4()}:{port}" : family == 23 ? $"[{remote}]:{port}" : $"{remote}:{port}");
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
    }
}
