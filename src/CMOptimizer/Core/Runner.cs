using System;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CMOptimizer.Core
{
    public sealed class RunResult
    {
        public int ExitCode { get; set; }
        public string Output { get; set; } = "";
        public string Error { get; set; } = "";
        public bool Ok => ExitCode == 0;
    }

    /// <summary>Executa programas do Windows sem abrir janela e devolve o que eles escreveram.</summary>
    public static class Runner
    {
        public static string System32 { get; } = Environment.GetFolderPath(Environment.SpecialFolder.System);

        public static Task<RunResult> Run(string exe, string args, Action<string>? onLine = null,
            CancellationToken ct = default, Encoding? encoding = null, string? input = null, int timeoutMs = 0)
        {
            return Task.Run(() =>
            {
                Log.Info($"Executando: {exe} {args}");
                var psi = new ProcessStartInfo(exe, args)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    RedirectStandardInput = input != null,
                    WorkingDirectory = System32
                };
                if (encoding != null) { psi.StandardOutputEncoding = encoding; psi.StandardErrorEncoding = encoding; }
                using var p = new Process { StartInfo = psi };
                var output = new StringBuilder();
                var error = new StringBuilder();
                p.OutputDataReceived += (_, e) =>
                {
                    if (e.Data == null) return;
                    lock (output) output.AppendLine(e.Data);
                    onLine?.Invoke(e.Data);
                };
                p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (error) error.AppendLine(e.Data); };
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                if (input != null)
                {
                    var bytes = new UTF8Encoding(false).GetBytes(input);
                    p.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                    p.StandardInput.Close();
                }
                var clock = Stopwatch.StartNew();
                while (!p.WaitForExit(120))
                {
                    if (ct.IsCancellationRequested || (timeoutMs > 0 && clock.ElapsedMilliseconds > timeoutMs))
                    {
                        // Espera o processo morrer de verdade: quem cancelou vai mexer nos arquivos dele em seguida.
                        try { p.Kill(); p.WaitForExit(5000); } catch { }
                        ct.ThrowIfCancellationRequested();
                        throw new TimeoutException($"{System.IO.Path.GetFileName(exe)} demorou demais para responder.");
                    }
                }
                p.WaitForExit();
                var r = new RunResult { ExitCode = p.ExitCode, Output = output.ToString(), Error = error.ToString() };
                if (!r.Ok) Log.Warn($"{exe} terminou com código {r.ExitCode}. {r.Error.Trim()}");
                return r;
            }, ct);
        }

        /// <summary>Roda um script curto no PowerShell que já vem no Windows. A saída volta em UTF-8.</summary>
        /// <param name="bypass">Libera módulos baixados só nesta execução; a política do Windows não muda.</param>
        public static Task<RunResult> PowerShell(string script, CancellationToken ct = default, int timeoutMs = 120_000, bool bypass = false)
        {
            var exe = System.IO.Path.Combine(System32, @"WindowsPowerShell\v1.0\powershell.exe");
            const string header = "$ErrorActionPreference='Stop'; $ProgressPreference='SilentlyContinue'; " +
                                  "[Console]::OutputEncoding=New-Object System.Text.UTF8Encoding $false; ";
            return Run(exe, "-NoLogo -NoProfile -NonInteractive " + (bypass ? "-ExecutionPolicy Bypass " : "") + "-Command " + Quote(header + script), null, ct, Encoding.UTF8, null, timeoutMs);
        }

        /// <summary>Coloca um argumento entre aspas do jeito que os programas do Windows esperam.</summary>
        public static string Quote(string arg)
        {
            var sb = new StringBuilder("\"");
            int slashes = 0;
            foreach (var c in arg)
            {
                if (c == '\\') { slashes++; continue; }
                if (c == '"') sb.Append('\\', slashes * 2 + 1);
                else sb.Append('\\', slashes);
                slashes = 0;
                sb.Append(c);
            }
            return sb.Append('\\', slashes * 2).Append('"').ToString();
        }

        /// <summary>Abre um programa, página, pasta ou tela de Configurações.</summary>
        public static void Open(string target, string? args = null)
        {
            if (ControlPanel.Translate(target, WindowsVersion.Current) is { } old) (target, args) = old;
            Log.Info($"Abrindo: {target} {args}");
            Process.Start(new ProcessStartInfo(target, args ?? "") { UseShellExecute = true })?.Dispose();
        }

        public static bool TryOpen(string target, string? args = null)
        {
            try { Open(target, args); return true; }
            catch (Exception ex) { Log.Error("Não abriu " + target, ex); return false; }
        }

        /// <summary>Abre a pasta já com o arquivo selecionado.</summary>
        public static void Reveal(string path)
        {
            try
            {
                if (Native.SHParseDisplayName(path, IntPtr.Zero, out var pidl, 0, out _) == 0 && pidl != IntPtr.Zero)
                {
                    try { if (Native.SHOpenFolderAndSelectItems(pidl, 0, IntPtr.Zero, 0) == 0) return; }
                    finally { System.Runtime.InteropServices.Marshal.FreeCoTaskMem(pidl); }
                }
            }
            catch (Exception ex) { Log.Warn("Reveal: " + ex.Message); }
            TryOpen("explorer.exe", "/select,\"" + path + "\"");
        }
    }
}
