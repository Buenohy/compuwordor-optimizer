using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    /// <summary>Mede a velocidade contra um servidor local que solta e recebe dados num ritmo conhecido.</summary>
    [TestFixture]
    public class SpeedTests
    {
        private sealed class Server : IDisposable
        {
            private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
            private readonly object _gate = new();
            private readonly double _bytesPerSecond;
            private readonly Stopwatch _clock = Stopwatch.StartNew();
            private double _next;
            public readonly List<string> Requests = new();
            public string Url { get; }

            public Server(double bytesPerSecond)
            {
                _bytesPerSecond = bytesPerSecond;
                _listener.Start();
                Url = "http://127.0.0.1:" + ((IPEndPoint)_listener.LocalEndpoint).Port;
                new Thread(() => { try { while (true) { var c = _listener.AcceptTcpClient(); new Thread(() => Talk(c)) { IsBackground = true }.Start(); } } catch (SocketException) { } }) { IsBackground = true }.Start();
            }

            // Um ritmo só para todas as conexões, como o cabo de internet.
            private void Pace(int bytes)
            {
                double wait;
                lock (_gate)
                {
                    var now = _clock.Elapsed.TotalSeconds;
                    _next = Math.Max(_next, now) + bytes / _bytesPerSecond;
                    wait = _next - now;
                }
                if (wait > 0) Thread.Sleep((int)(wait * 1000));
            }

            private void Talk(TcpClient client)
            {
                try
                {
                    using (client)
                    using (var s = client.GetStream())
                    {
                        client.ReceiveBufferSize = 16384;
                        client.SendBufferSize = 16384;
                        while (true)
                        {
                            var head = new StringBuilder();
                            while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal)) { var b = s.ReadByte(); if (b < 0) return; head.Append((char)b); }
                            var text = head.ToString();
                            lock (Requests) Requests.Add(text);
                            var buf = new byte[8192];
                            if (text.StartsWith("GET", StringComparison.Ordinal))
                            {
                                const int size = 25_000_000;
                                var h = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: " + size + "\r\n\r\n");
                                s.Write(h, 0, h.Length);
                                for (int left = size; left > 0; left -= buf.Length) { Pace(buf.Length); s.Write(buf, 0, Math.Min(buf.Length, left)); }
                            }
                            else
                            {
                                int left = int.Parse(System.Text.RegularExpressions.Regex.Match(text, @"Content-Length: (\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Groups[1].Value);
                                while (left > 0) { var n = s.Read(buf, 0, Math.Min(buf.Length, left)); if (n <= 0) return; left -= n; Pace(n); }
                                var h = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 0\r\n\r\n");
                                s.Write(h, 0, h.Length);
                            }
                        }
                    }
                }
                catch (IOException) { }
                catch (ObjectDisposedException) { }
            }

            public void Dispose() => _listener.Stop();
        }

        [TestCase(1_000_000, Description = "8 Mbps: um envio de 1 MB sozinho leva 1 segundo")]
        [TestCase(12_500_000, Description = "100 Mbps")]
        public void Numero_medido_bate_com_o_ritmo_do_servidor(double bytesPerSecond)
        {
            using var server = new Server(bytesPerSecond);
            var live = 0;
            var (down, up) = Task.Run(() => NetworkService.SpeedTest(server.Url, 4, 4, (_, _) => live++, CancellationToken.None)).GetAwaiter().GetResult();
            var real = bytesPerSecond * 8;
            TestContext.Progress.WriteLine($"   ritmo {real / 1e6:0} Mbps, medido {down / 1e6:0.0} recebendo e {up / 1e6:0.0} enviando");
            Assert.That(down, Is.EqualTo(real).Within(12).Percent);
            Assert.That(up, Is.EqualTo(real).Within(20).Percent);
            Assert.That(live, Is.GreaterThan(10));
            Assert.That(server.Requests.Exists(r => r.Contains("Expect:")), Is.False);
        }

        [Test]
        public void Sem_servidor_avisa_em_vez_de_mostrar_zero()
        {
            var ex = Assert.CatchAsync<InvalidOperationException>(() => NetworkService.SpeedTest("http://127.0.0.1:9", 3, 3, (_, _) => { }, CancellationToken.None));
            Assert.That(ex!.Message, Does.StartWith("O servidor de teste não respondeu"));
        }
    }
}
