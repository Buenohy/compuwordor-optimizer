using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace CMOptimizer.Core
{
    /// <summary>Conexões seguras com a internet e downloads conferidos.</summary>
    internal static class Web
    {
        /// <summary>
        /// O Windows 7 e o 8.1 sabem falar TLS 1.2, mas só usam se o programa pedir; quase todo site hoje exige.
        /// Do Windows 10 em diante, o próprio Windows escolhe a melhor versão.
        /// </summary>
        public static void Prepare(WindowsVersion windows)
        {
            if (!windows.Is10) ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        }

        public static HttpClient Client(TimeSpan timeout)
        {
            var c = new HttpClient { Timeout = timeout };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("CMOptimizer/" + AppPaths.Version);
            return c;
        }

        /// <summary>
        /// Baixa para um arquivo e confere o SHA-256. Se a conferência falhar, apaga o que baixou e lança erro.
        /// </summary>
        /// <param name="progress">De 0 a 1; nulo quando o servidor não diz o tamanho.</param>
        public static async Task Download(string url, string file, string sha256, Action<double?>? progress = null, CancellationToken ct = default)
        {
            Log.Info("Baixando " + url);
            using var http = Client(TimeSpan.FromSeconds(60));
            using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
            try
            {
                string hash;
                stall.CancelAfter(TimeSpan.FromSeconds(60));
                using (var r = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stall.Token).ConfigureAwait(false))
                {
                    r.EnsureSuccessStatusCode();
                    var total = r.Content.Headers.ContentLength;
                    using var source = await r.Content.ReadAsStreamAsync().ConfigureAwait(false);
                    using var target = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, true);
                    using var sha = SHA256.Create();
                    var buffer = new byte[1 << 16];
                    long done = 0;
                    int n;
                    // Conexão lenta pode demorar o quanto precisar; parada por um minuto, desiste.
                    while ((n = await source.ReadAsync(buffer, 0, buffer.Length, stall.Token).ConfigureAwait(false)) > 0)
                    {
                        stall.CancelAfter(TimeSpan.FromSeconds(60));
                        sha.TransformBlock(buffer, 0, n, null, 0);
                        await target.WriteAsync(buffer, 0, n, stall.Token).ConfigureAwait(false);
                        done += n;
                        progress?.Invoke(total > 0 ? Math.Min(1, (double)done / total.Value) : null);
                    }
                    sha.TransformFinalBlock(buffer, 0, 0);
                    hash = BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
                }
                if (!hash.Equals(sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"O arquivo baixado não confere com o original ({Path.GetFileName(file)}: {hash}).");
            }
            catch (Exception ex)
            {
                try { File.Delete(file); } catch (IOException) { }
                ct.ThrowIfCancellationRequested();
                if (ex is OperationCanceledException) throw new TimeoutException("O download parou no meio. Confira a internet e tente de novo.", ex);
                throw;
            }
        }
    }
}
