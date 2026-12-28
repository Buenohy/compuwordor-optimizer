using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    /// <summary>Tudo contra um servidor de mentira neste PC: nenhum teste fala com o VirusTotal.</summary>
    [TestFixture]
    public class VirusTotalTests
    {
        private static readonly string Key = new('a', 64);
        private const string NotFound = "{\"error\":{\"code\":\"NotFoundError\",\"message\":\"File not found\"}}";

        private static string Report(int malicious, int suspicious = 0, int clean = 60, string label = "") =>
            "{\"data\":{\"id\":\"x\",\"type\":\"file\",\"attributes\":{\"meaningful_name\":\"a.exe\",\"tags\":[\"peexe\"],\"last_analysis_stats\":{\"malicious\":" + malicious + ",\"suspicious\":" + suspicious +
            ",\"undetected\":" + clean + ",\"harmless\":2,\"timeout\":1,\"confirmed-timeout\":0,\"failure\":0,\"type-unsupported\":4}," +
            (label.Length > 0 ? "\"popular_threat_classification\":{\"suggested_threat_label\":\"" + label + "\",\"popular_threat_name\":[{\"count\":9,\"value\":\"x\"}]}," : "") + "\"last_analysis_date\":1760000000}}}";

        private sealed class Server : IDisposable
        {
            private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
            private readonly Func<string, int, (int Code, string Body)> _answer;
            public readonly List<(DateTime At, string Head)> Requests = new();
            public string Url { get; }

            /// <param name="answer">Recebe o hash pedido e quantas consultas já vieram antes.</param>
            public Server(Func<string, int, (int, string)> answer)
            {
                _answer = answer;
                _listener.Start();
                Url = "http://127.0.0.1:" + ((IPEndPoint)_listener.LocalEndpoint).Port + "/api/v3";
                // Stop() no meio do Accept lança estas três conforme o momento; qualquer uma encerra o laço de boa.
                new Thread(() => { try { while (true) { var c = _listener.AcceptTcpClient(); new Thread(() => Talk(c)) { IsBackground = true }.Start(); } } catch (SocketException) { } catch (ObjectDisposedException) { } catch (InvalidOperationException) { } }) { IsBackground = true }.Start();
            }

            private void Talk(TcpClient client)
            {
                try
                {
                    using (client) using (var s = client.GetStream())
                        while (true)
                        {
                            var head = new StringBuilder();
                            while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal)) { var b = s.ReadByte(); if (b < 0) return; head.Append((char)b); }
                            var text = head.ToString();
                            int before;
                            lock (Requests) { before = Requests.Count; Requests.Add((DateTime.UtcNow, text)); }
                            var (code, body) = _answer(text.Split(' ')[1].Split('/').Last(), before);
                            var data = Encoding.UTF8.GetBytes(body);
                            var h = Encoding.ASCII.GetBytes($"HTTP/1.1 {code} X\r\nContent-Type: application/json\r\nContent-Length: {data.Length}\r\n\r\n");
                            s.Write(h, 0, h.Length); s.Write(data, 0, data.Length);
                        }
                }
                catch (IOException) { }
                catch (ObjectDisposedException) { }
            }

            public void Dispose() => _listener.Stop();
        }

        private static VtReport Ask(VtClient c, string hash, int left = 1) => Task.Run(() => c.File(hash, left, CancellationToken.None)).GetAwaiter().GetResult();

        [Test]
        public void Le_acusado_limpo_e_nunca_enviado()
        {
            using var s = new Server((hash, _) => hash[0] == 'b' ? (200, Report(38, 1, 30, "trojan.agenttesla/msil")) : hash[0] == 'c' ? (200, Report(0)) : (404, NotFound));
            using var c = new VtClient(Key, s.Url);
            var bad = Ask(c, new string('b', 64));
            Assert.That((bad.Known, bad.Hits, bad.Engines, bad.Label), Is.EqualTo((true, 39, 71, "trojan.agenttesla/msil")));
            var clean = Ask(c, new string('c', 64));
            Assert.That((clean.Known, clean.Hits, clean.Engines), Is.EqualTo((true, 0, 62)));
            Assert.That(Ask(c, new string('d', 64)).Known, Is.False);
            // Só a impressão digital vai no pedido, com a chave no cabeçalho e nunca no endereço.
            foreach (var (_, head) in s.Requests)
            {
                Assert.That(head, Does.StartWith("GET /api/v3/files/"));
                Assert.That(head.ToLowerInvariant(), Does.Contain("x-apikey: " + Key));
                Assert.That(head.Split('\n')[0], Does.Not.Contain(Key));
                Assert.That(head.ToLowerInvariant(), Does.Not.Contain("content-length"));
            }
        }

        [Test]
        public void Nunca_passa_de_quatro_consultas_por_janela()
        {
            using var s = new Server((_, _) => (200, Report(0)));
            using var c = new VtClient(Key, s.Url, TimeSpan.FromMilliseconds(800));
            for (int i = 0; i < 11; i++) Ask(c, i.ToString("x").PadLeft(64, '0'), 11 - i);
            var t = s.Requests.Select(r => r.At).ToList();
            Assert.That(t, Has.Count.EqualTo(11));
            for (int i = 0; i + 4 < t.Count; i++) Assert.That((t[i + 4] - t[i]).TotalMilliseconds, Is.GreaterThan(770), $"da {i + 1}ª à {i + 5}ª");
        }

        [Test]
        public void Fila_curta_nao_espera()
        {
            using var s = new Server((_, _) => (200, Report(0)));
            using var c = new VtClient(Key, s.Url, TimeSpan.FromSeconds(60));
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 4; i++) Ask(c, i.ToString().PadLeft(64, '0'), 4 - i);
            Assert.That(clock.Elapsed.TotalSeconds, Is.LessThan(5));
        }

        [Test]
        public void Limite_do_minuto_espera_e_o_do_dia_para()
        {
            using (var s = new Server((_, before) => before == 0 ? (429, "{\"error\":{\"code\":\"QuotaExceededError\",\"message\":\"Quota exceeded\"}}") : (200, Report(0))))
            using (var c = new VtClient(Key, s.Url, TimeSpan.FromMilliseconds(200)))
                Assert.That(Ask(c, Key).Known, "depois de esperar, a segunda tentativa funciona");
            using (var s = new Server((_, _) => (429, "{}")))
            using (var c = new VtClient(Key, s.Url, TimeSpan.FromMilliseconds(200)))
                Assert.That(Assert.Throws<VtException>(() => Ask(c, Key))!.Problem, Is.EqualTo(VtProblem.Quota));
        }

        [TestCase(401, "{\"error\":{\"code\":\"WrongCredentialsError\"}}", VtProblem.BadKey)]
        [TestCase(404, "<html>rede do hotel</html>", VtProblem.Other)]
        [TestCase(200, "<html>entre na rede</html>", VtProblem.Other)]
        [TestCase(400, "{}", VtProblem.Other)]
        public void Respostas_estranhas_viram_aviso_e_nao_resultado(int code, string body, VtProblem expected)
        {
            using var s = new Server((_, _) => (code, body));
            using var c = new VtClient(Key, s.Url, TimeSpan.FromMilliseconds(100));
            Assert.That(Assert.Throws<VtException>(() => Ask(c, Key))!.Problem, Is.EqualTo(expected));
        }

        [Test]
        public void Sem_internet_avisa()
        {
            using var c = new VtClient(Key, "http://127.0.0.1:9/api/v3", TimeSpan.FromMilliseconds(80));
            Assert.That(Assert.Throws<VtException>(() => Ask(c, Key))!.Problem, Is.EqualTo(VtProblem.Offline));
        }

        // ---------- conferência inteira ----------

        private Sandbox _box = null!;
        [SetUp] public void Setup() => _box = new Sandbox();
        [TearDown] public void End() => _box.Dispose();

        private VirusTotalScan Scan(Server s, Dictionary<string, SignInfo> signs) => new(Path.Combine(_box.Root, "vt.json"))
        {
            NewClient = k => new VtClient(k, s.Url, TimeSpan.FromMilliseconds(120)),
            ReadSignatures = (_, _) => Task.FromResult(signs)
        };

        private static void Run(VirusTotalScan v, List<VtProgram> list, bool all = false) =>
            Task.Run(() => v.Run(Key, all, () => (list.Select(p => new VtProgram { Path = p.Path, Title = p.Title }).ToList(), 3))).GetAwaiter().GetResult();

        [Test]
        public void Confere_guarda_e_nao_pergunta_duas_vezes()
        {
            var bad = _box.Text("ruim.exe", "ruim"); var clean = _box.Text("limpo.exe", "limpo"); var copy = _box.Text("copia.exe", "limpo");
            var fresh = _box.Text("novo.exe", "novo"); var few = _box.Text("poucos.exe", "poucos"); var ms = _box.Text("windows.exe", "windows");
            string H(string p) => FileHash.Sha256(p);
            var map = new Dictionary<string, string> { [H(bad)] = Report(38, 0, 30, "trojan.x"), [H(clean)] = Report(0), [H(few)] = Report(1, 1), [H(ms)] = Report(0) };
            using var s = new Server((hash, _) => map.TryGetValue(hash, out var j) ? (200, j) : (404, NotFound));
            var signs = new Dictionary<string, SignInfo>(StringComparer.OrdinalIgnoreCase)
            {
                [ms] = new() { State = SignState.Microsoft, Signer = "Microsoft Windows" }, [clean] = new() { State = SignState.Signed, Signer = "Fábrica" }, [bad] = new() { State = SignState.Unsigned }
            };
            var list = new[] { ms, clean, copy, fresh, few, bad, Path.Combine(_box.Root, "sumiu.exe") }.Select(p => new VtProgram { Path = p, Title = Path.GetFileNameWithoutExtension(p) }).ToList();

            var v = Scan(s, signs);
            Run(v, list);
            Assert.That(v.Problem, Is.Null);
            VtProgram P(string name) => v.Programs.Single(p => p.Title == name);
            Assert.That(P("ruim").Level, Is.EqualTo(Level.Critical));
            Assert.That(P("poucos").Level, Is.EqualTo(Level.Attention));
            Assert.That(P("limpo").Level, Is.EqualTo(Level.Ok));
            Assert.That(P("copia").Level, Is.EqualTo(Level.Ok), "mesmo arquivo, mesmo resultado");
            Assert.That(P("novo").Level, Is.EqualTo(Level.Info));
            Assert.That(P("windows").State, Is.EqualTo(VtState.Trusted));
            Assert.That(P("sumiu").State, Is.EqualTo(VtState.NoAccess));
            Assert.That(v.Hidden, Is.EqualTo(3));
            Assert.That(s.Requests, Has.Count.EqualTo(4), "a cópia não repete a consulta e o da Microsoft fica de fora");
            Assert.That(s.Requests[0].Head, Does.Contain(H(bad)), "sem assinatura vai primeiro");
            Assert.That(v.Summary(), Is.EqualTo("1 programa acusado por vários antivírus"));
            Assert.That(VirusTotalScan.Sort(v.Programs)[0].Title, Is.EqualTo("ruim"));

            // Outra vez, com o app reaberto: tudo sai do que ficou guardado.
            var again = Scan(s, signs);
            Run(again, list);
            Assert.That(s.Requests, Has.Count.EqualTo(4));
            Assert.That(again.Programs.Single(p => p.Title == "ruim").Level, Is.EqualTo(Level.Critical));
            // Incluindo os da Microsoft, só ele é consultado.
            Run(again, list, true);
            Assert.That(s.Requests, Has.Count.EqualTo(5));
            Assert.That(again.Programs.Single(p => p.Title == "windows").Level, Is.EqualTo(Level.Ok));
        }

        [Test]
        public void Sem_chave_confere_so_neste_PC()
        {
            var odd = _box.Text("fatura.pdf.exe", "x"); var signed = _box.Text("bom.exe", "y"); var ms = _box.Text("windows.exe", "z"); var broken = _box.Text("mudou.exe", "w");
            using var s = new Server((_, _) => (200, Report(0)));
            var v = Scan(s, new Dictionary<string, SignInfo>(StringComparer.OrdinalIgnoreCase)
            {
                [odd] = new() { State = SignState.Unsigned }, [signed] = new() { State = SignState.Signed, Signer = "Fábrica" }, [ms] = new() { State = SignState.Microsoft }, [broken] = new() { State = SignState.Broken }
            });
            var list = new[] { odd, signed, ms, broken }.Select(p => new VtProgram { Path = p, Title = Path.GetFileNameWithoutExtension(p) }).ToList();
            Task.Run(() => v.Run(null, false, () => (list, 0))).GetAwaiter().GetResult();
            Assert.That(s.Requests, Is.Empty, "sem chave, nada vai para a internet");
            VtProgram P(string name) => v.Programs.Single(p => p.Title == name);
            Assert.That((P("fatura.pdf").State, P("fatura.pdf").Level), Is.EqualTo((VtState.Local, (Level?)Level.Critical)));
            Assert.That((P("bom").Level, P("windows").State, P("mudou").Level), Is.EqualTo(((Level?)Level.Ok, VtState.Trusted, (Level?)Level.Attention)));
            Assert.That(P("bom").Hash, Has.Length.EqualTo(64), "o hash fica pronto para procurar no site");
            Assert.That(v.Finished, Is.Not.Null);
            Assert.That(v.Summary(), Is.EqualTo("1 programa muito estranho"));
            Assert.That(v.Programs[0].Title, Is.EqualTo("fatura.pdf"), "o pior primeiro");
            Assert.That(v.Find(odd.ToUpperInvariant())?.Title, Is.EqualTo("fatura.pdf"));

            // Com a chave, a mesma lista vai para o VirusTotal.
            Run(v, list);
            Assert.That(s.Requests, Has.Count.EqualTo(3));
            Assert.That(P("fatura.pdf").Level, Is.EqualTo(Level.Critical), "o nome disfarçado continua estranho");
        }

        [Test]
        public void Chave_recusada_para_e_pede_outra()
        {
            var a = _box.Text("a.exe", "a"); var b = _box.Text("b.exe", "b");
            using var s = new Server((_, _) => (401, "{}"));
            var v = Scan(s, new Dictionary<string, SignInfo>());
            Run(v, new List<VtProgram> { new() { Path = a, Title = "a" }, new() { Path = b, Title = "b" } });
            Assert.That(v.KeyRefused);
            Assert.That(v.Problem, Does.Contain("recusou a chave"));
            Assert.That(s.Requests, Has.Count.EqualTo(1));
            Assert.That(v.Programs.All(p => p.State == VtState.Waiting));
        }

        [Test]
        public void Parar_guarda_o_que_ja_foi_conferido()
        {
            var files = Enumerable.Range(0, 12).Select(i => _box.Text($"p{i:00}.exe", "conteúdo " + i)).ToList();
            VirusTotalScan v = null!;
            using var s = new Server((_, before) => { if (before == 5) v.Stop(); return (200, Report(0)); });
            v = Scan(s, new Dictionary<string, SignInfo>());
            Run(v, files.Select(f => new VtProgram { Path = f, Title = Path.GetFileName(f) }).ToList());
            Assert.That(v.Problem, Does.StartWith("Interrompido"));
            Assert.That(v.Programs.Count(p => p.State == VtState.Done), Is.EqualTo(5));
            Assert.That(v.Phase, Is.EqualTo(VtPhase.Idle));
        }

        // ---------- peças ----------

        [Test]
        public void Impressao_digital_confere_com_o_valor_publicado()
        {
            Assert.That(FileHash.Sha256(_box.Text("abc.txt", "abc")), Is.EqualTo("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"));
            Assert.That(FileHash.Sha256(_box.Text("vazio.txt", "")), Is.EqualTo("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"));
        }

        [TestCase(@"Valid|1|C:\Windows\System32\svchost.exe|CN=Microsoft Windows Publisher, O=Microsoft Corporation, L=Redmond, S=Washington, C=US", SignState.Microsoft, "Microsoft Corporation")]
        [TestCase(@"Valid|0|C:\Program Files\Microsoft VS Code\Code.exe|CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond, S=Washington, C=US", SignState.Microsoft, "Microsoft Corporation")]
        [TestCase(@"Valid|0|C:\Windows\System32\DriverStore\x\nv.exe|CN=Microsoft Windows Hardware Compatibility Publisher, O=Microsoft Corporation, C=US", SignState.Signed, "Fabricante de driver")]
        [TestCase(@"Valid|0|C:\Program Files (x86)\Steam\steam.exe|CN=Valve Corp., O=Valve Corp., L=Bellevue, S=Washington, C=US", SignState.Signed, "Valve Corp.")]
        [TestCase(@"NotSigned|0|C:\a.exe|", SignState.Unsigned, "")]
        [TestCase(@"HashMismatch|0|C:\a.exe|CN=Valve Corp., O=Valve Corp.", SignState.Broken, "")]
        [TestCase(@"NotTrusted|0|C:\a.exe|CN=Eu mesmo", SignState.Unsigned, "")]
        [TestCase(@"Erro|0|C:\a.exe|", SignState.Unknown, "")]
        public void Linha_de_assinatura(string line, SignState state, string signer)
        {
            var p = Signatures.Parse(line + "\r")!.Value;
            Assert.That((p.Info.State, p.Info.Signer), Is.EqualTo((state, signer)));
            Assert.That(p.Path, Is.EqualTo(line.Split('|')[2]));
        }

        [Test]
        public void Assinatura_quebrada_nunca_aparece_como_em_ordem()
        {
            var p = new VtProgram { State = VtState.Done, Report = new VtReport { Known = true, Engines = 70 }, Sign = new SignInfo { State = SignState.Broken } };
            Assert.That(p.Level, Is.EqualTo(Level.Attention));
        }

        [Test]
        public void Chave_fica_protegida_no_disco()
        {
            var stored = Secret.Protect(Key);
            Assert.That(stored, Does.Not.Contain(Key));
            Assert.That(Encoding.UTF8.GetString(Convert.FromBase64String(stored)), Does.Not.Contain(Key));
            Assert.That(Secret.Open(stored), Is.EqualTo(Key));
            Assert.That(Secret.Open("lixo"), Is.Null);
            Assert.That(Secret.Open(null), Is.Null);
            Assert.That(VtClient.LooksLikeKey(Key));
            Assert.That(VtClient.LooksLikeKey(Key + "a"), Is.False);
            Assert.That(VtClient.LooksLikeKey("g" + Key.Substring(1)), Is.False);
        }
    }
}
