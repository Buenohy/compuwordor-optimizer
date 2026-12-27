using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace CMOptimizer.Tests
{
    /// <summary>Servidor HTTP mínimo neste PC, para os testes nunca dependerem da internet.</summary>
    internal sealed class MiniServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly Func<string, string, (int Code, byte[] Body)> _answer;
        public readonly List<(string Head, string Body)> Requests = new();
        public string Url { get; }
        /// <summary>Fecha a conexão depois de tantos bytes, como uma internet que cai no meio.</summary>
        public int? CutAfter { get; set; }

        /// <param name="answer">Recebe o caminho e o corpo do pedido.</param>
        public MiniServer(Func<string, string, (int, byte[])> answer)
        {
            _answer = answer;
            _listener.Start();
            Url = "http://127.0.0.1:" + ((IPEndPoint)_listener.LocalEndpoint).Port;
            // Stop() no meio do Accept lança estas três conforme o momento; qualquer uma encerra o laço de boa.
            new Thread(() => { try { while (true) { var c = _listener.AcceptTcpClient(); new Thread(() => Talk(c)) { IsBackground = true }.Start(); } } catch (SocketException) { } catch (ObjectDisposedException) { } catch (InvalidOperationException) { } }) { IsBackground = true }.Start();
        }

        private void Talk(TcpClient client)
        {
            try
            {
                using (client) using (var s = client.GetStream())
                {
                    var head = new StringBuilder();
                    while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal)) { var b = s.ReadByte(); if (b < 0) return; head.Append((char)b); }
                    var text = head.ToString();
                    int length = 0;
                    foreach (var l in text.Split('\n')) if (l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) length = int.Parse(l.Substring(15).Trim());
                    if (text.IndexOf("100-continue", StringComparison.OrdinalIgnoreCase) >= 0) { var go = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n"); s.Write(go, 0, go.Length); }
                    var body = new byte[length];
                    for (int n = 0; n < length;) { var r = s.Read(body, n, length - n); if (r <= 0) return; n += r; }
                    var sent = Encoding.UTF8.GetString(body);
                    lock (Requests) Requests.Add((text, sent));
                    var (code, data) = _answer(text.Split(' ')[1], sent);
                    var h = Encoding.ASCII.GetBytes($"HTTP/1.1 {code} X\r\nContent-Length: {data.Length}\r\nConnection: close\r\n\r\n");
                    s.Write(h, 0, h.Length);
                    s.Write(data, 0, CutAfter is { } cut ? Math.Min(cut, data.Length) : data.Length);
                }
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
        }

        public void Dispose() => _listener.Stop();
    }
}
