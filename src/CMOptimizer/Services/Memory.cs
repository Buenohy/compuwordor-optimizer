using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    public sealed class MemoryInfo
    {
        public long Total { get; internal set; }
        public long Available { get; internal set; }
        public long Cached { get; internal set; }
        public long Used => Math.Max(0, Total - Available);
        public long Free => Math.Max(0, Available - Cached);
        public double UsedFraction => Total > 0 ? (double)Used / Total : 0;

        public static MemoryInfo Read()
        {
            if (Samples.Memory != null) return Samples.Memory();
            var m = new Native.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(Native.MEMORYSTATUSEX)) };
            var r = new MemoryInfo();
            if (Native.GlobalMemoryStatusEx(ref m)) { r.Total = (long)m.ullTotalPhys; r.Available = (long)m.ullAvailPhys; }
            var p = new Native.PERFORMANCE_INFORMATION { cb = (uint)Marshal.SizeOf(typeof(Native.PERFORMANCE_INFORMATION)) };
            if (Native.GetPerformanceInfo(ref p, p.cb))
                r.Cached = Math.Min(r.Available, (long)(p.SystemCache.ToUInt64() * p.PageSize.ToUInt64()));
            return r;
        }
    }

    public sealed class BoostResult
    {
        public long MemoryFreed { get; internal set; }
        public long TempFreed { get; internal set; }
        public int Apps { get; internal set; }
        public MemoryInfo Before { get; internal set; } = new();
        public MemoryInfo After { get; internal set; } = new();
    }

    /// <summary>
    /// "Otimizar agora": devolve ao Windows a memória parada dos apps em segundo plano e apaga temporários.
    /// Não fecha nada e não mexe no programa que está na tela.
    /// </summary>
    public static class BoostService
    {
        /// <summary>O botão Otimizar: memória e, se a pessoa deixou marcado, temporários.</summary>
        public static Task<BoostResult> Run(AppSettings settings, CancellationToken ct = default) => Task.Run(() =>
        {
            var r = FreeMemory(settings, ct);
            if (settings.BoostCleansTemp)
            {
                foreach (var t in CareCleaner.TempTargets()) r.TempFreed += Cleaner.Clean(t, null, ct).Freed;
                settings.TotalFreed += r.TempFreed;
                settings.Save();
                Log.Info($"Otimização: {Fmt.Bytes(r.TempFreed)} de temporários");
            }
            return r;
        }, ct);

        /// <summary>Só a parte da memória. Leva cerca de um segundo.</summary>
        internal static BoostResult FreeMemory(AppSettings settings, CancellationToken ct)
        {
            var r = new BoostResult { Before = MemoryInfo.Read() };

            var ignore = new HashSet<string>(settings.BoostIgnore, StringComparer.OrdinalIgnoreCase);
            ProcessService.Snapshot();
            Thread.Sleep(500); // o uso de CPU é a média entre duas leituras
            var procs = ProcessService.Snapshot();
            var frontName = ProcessService.FrontName();
            foreach (var p in procs)
            {
                if (ct.IsCancellationRequested) break;
                // Fora: sistema, o app da tela (pode ser um jogo), apps trabalhando agora e os que a pessoa protegeu.
                if (p.Pid <= 4 || p.Session == 0 || ProcessService.IsCritical(p.Name) || p.Name.Same(frontName) || ignore.Contains(p.Name)) continue;
                if (p.Cpu > 5 || GameGuard.Covers(p.Path)) continue;
                var h = Native.OpenProcess(Native.PROCESS_QUERY_INFORMATION | Native.PROCESS_SET_QUOTA, false, p.Pid);
                if (h == IntPtr.Zero) continue;
                try { if (Native.EmptyWorkingSet(h)) r.Apps++; } finally { Native.CloseHandle(h); }
            }

            if (settings.BoostPurgesStandby && Elevation.IsAdmin) PurgeStandby();

            Thread.Sleep(400); // o Windows leva um instante para contar a memória devolvida
            r.After = MemoryInfo.Read();
            r.MemoryFreed = Math.Max(0, r.After.Available - r.Before.Available);
            settings.LastBoost = DateTime.Now.ToString("o");
            settings.Save();
            Log.Info($"Otimização: {Fmt.Bytes(r.MemoryFreed)} de memória, {r.Apps} processos");
            return r;
        }

        /// <summary>Esvazia a memória em espera (o cache de arquivos do Windows).</summary>
        public static bool PurgeStandby()
        {
            try
            {
                if (!Native.EnablePrivilege("SeProfileSingleProcessPrivilege")) return false;
                int command = 4; // MemoryPurgeStandbyList
                var status = Native.NtSetSystemInformation(80, ref command, sizeof(int));
                if (status != 0) Log.Warn("Memória em espera: 0x" + status.ToString("X"));
                return status == 0;
            }
            catch (Exception ex) { Log.Error("Memória em espera", ex); return false; }
        }
    }
}
