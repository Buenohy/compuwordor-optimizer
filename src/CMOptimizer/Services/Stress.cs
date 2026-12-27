using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace CMOptimizer.Services
{
    /// <summary>Como uma rodada de estresse terminou.</summary>
    internal enum StressEnd
    {
        /// <summary>Rodou o tempo pedido até o fim.</summary>
        Completed,
        /// <summary>O técnico cancelou.</summary>
        Canceled,
        /// <summary>Parou sozinho porque a temperatura passou do limite de segurança.</summary>
        TooHot
    }

    /// <summary>O que uma rodada de estresse de processador mediu.</summary>
    internal sealed class StressResult
    {
        public StressEnd End { get; internal set; }
        /// <summary>Quantas linhas de execução trabalharam (uma por núcleo lógico).</summary>
        public int Threads { get; internal set; }
        public double Seconds { get; internal set; }
        /// <summary>Maior temperatura vista durante a carga; nula sem leitor de sensores.</summary>
        public float? MaxTemp { get; internal set; }
        /// <summary>Voltas de cálculo somadas: serve para conferir que a carga de fato rodou.</summary>
        public long Loops { get; internal set; }
        /// <summary>Por que parou antes da hora, em frase para o técnico.</summary>
        public string? Reason { get; internal set; }
    }

    /// <summary>
    /// Estresse de processador do próprio app: ocupa todos os núcleos com contas até o tempo acabar.
    /// É uma ação deliberada do técnico na bancada, então NÃO passa pelo Calm: o objetivo aqui é
    /// justamente esquentar. Em compensação, as linhas de carga rodam abaixo do normal de prioridade
    /// (aquecem igual, porque sobra núcleo, e a tela continua respondendo) e param na hora ao cancelar
    /// ou ao passar do limite de temperatura.
    /// </summary>
    internal static class CpuStress
    {
        /// <param name="cpuTemp">Leitura atual da CPU em °C, ou nula quando não há sensor; vem de fora para o teste injetar.</param>
        /// <param name="tempLimit">Passou disso, a rodada aborta por segurança.</param>
        /// <param name="progress">(fração de 0 a 1, temperatura atual). Pode vir de qualquer thread.</param>
        public static Task<StressResult> Run(TimeSpan duration, Func<float?>? cpuTemp = null, float tempLimit = 95f,
            Action<double, float?>? progress = null, CancellationToken ct = default) => Task.Run(() =>
        {
            int n = Math.Max(1, Environment.ProcessorCount);
            var loops = new long[n];
            bool stop = false;
            var workers = new Thread[n];
            for (int i = 0; i < n; i++)
            {
                int slot = i;
                workers[i] = new Thread(() => loops[slot] = Burn(ref stop))
                {
                    IsBackground = true,
                    Priority = ThreadPriority.BelowNormal,
                    Name = "estresse-cpu-" + slot
                };
            }

            var result = new StressResult { Threads = n, End = StressEnd.Completed };
            var clock = Stopwatch.StartNew();
            foreach (var w in workers) w.Start();
            try
            {
                while (clock.Elapsed < duration)
                {
                    if (ct.IsCancellationRequested)
                    {
                        result.End = StressEnd.Canceled;
                        result.Reason = "Cancelado pelo técnico.";
                        break;
                    }
                    var t = ReadTemp(cpuTemp);
                    if (t != null && (result.MaxTemp == null || t > result.MaxTemp)) result.MaxTemp = t;
                    if (t >= tempLimit)
                    {
                        result.End = StressEnd.TooHot;
                        result.Reason = $"A CPU chegou a {t:0} °C (limite de segurança: {tempLimit:0} °C).";
                        break;
                    }
                    progress?.Invoke(Math.Min(1, clock.Elapsed.TotalSeconds / Math.Max(0.001, duration.TotalSeconds)), t);
                    // 250 ms: rápido o bastante para abortar por calor antes de passar muito do limite.
                    Thread.Sleep(Math.Min(250, Math.Max(1, (int)(duration - clock.Elapsed).TotalMilliseconds)));
                }
            }
            finally
            {
                Volatile.Write(ref stop, true);
                foreach (var w in workers) w.Join(2000);
                clock.Stop();
            }
            result.Seconds = clock.Elapsed.TotalSeconds;
            foreach (var l in loops) result.Loops += l;
            progress?.Invoke(1, result.MaxTemp);
            return result;
        }, CancellationToken.None);

        private static float? ReadTemp(Func<float?>? cpuTemp)
        {
            try { return cpuTemp?.Invoke(); }
            catch (Exception) { return null; } // sensor que falhou no meio não derruba o estresse
        }

        /// <summary>
        /// Quatro correntes de conta independentes preenchem as portas de execução do núcleo, e o
        /// embaralhado inteiro ocupa o resto. As constantes mantêm os valores finitos (a série converge),
        /// para a carga não degenerar em infinito/NaN.
        /// </summary>
        private static long Burn(ref bool stop)
        {
            float a0 = 1.1f, a1 = 2.2f, a2 = 3.3f, a3 = 4.4f;
            const float m = 0.9995f, c0 = 0.618f, c1 = 0.414f, c2 = 0.732f, c3 = 0.302f;
            ulong x = 88172645463325252UL;
            long loops = 0;
            while (!Volatile.Read(ref stop))
            {
                for (int i = 0; i < 2048; i++)
                {
                    a0 = a0 * m + c0;
                    a1 = a1 * m + c1;
                    a2 = a2 * m + c2;
                    a3 = a3 * m + c3;
                    x ^= x << 13;
                    x ^= x >> 7;
                    x ^= x << 17;
                }
                loops++;
            }
            // O resultado das contas entra na soma para o compilador não poder descartar o laço.
            return loops + (a0 + a1 + a2 + a3 > float.MaxValue ? 1 : 0) + (long)(x & 1);
        }
    }
}
