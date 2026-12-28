using System;
using CMOptimizer.Services;

namespace CMOptimizer.Tests
{
    /// <summary>Um relatório de bancada verossímil para os testes de campos, HTML e envio.</summary>
    internal static class BenchSample
    {
        public static BenchReport Report(string phase, Action<BenchReport>? tune = null)
        {
            var r = new BenchReport
            {
                Phase = phase,
                AppVersion = "2.1.0",
                CreatedAt = "2026-12-27T10:30:00-03:00",
                Technician = "Bueno Gabriel",
                TechnicianGlpiId = 42,
                Ticket = "14181",
                Computer = new BenchComputer { Serial = "ABC123", Uuid = "UUID-1", Name = "DESKTOP-OS15EOH", Windows = "Windows 11 Pro" },
                Cpu = new BenchCpu { Model = "Core i5-10400", IdleTemp = 42.5, MaxTemp = 96.5, ReturnTemp = 55, SustainedClockPct = 71, DurationS = 600 },
                Gpu = new BenchGpu { Model = "GTX 1650", IdleTemp = 38, MaxTemp = 83 },
                Windows = new BenchWindows { Dism = "reparavel", Sfc = "integro", BlueScreens7d = 1, DurationS = 480 }
            };
            r.Disks.Add(new BenchDisk
            {
                Model = "KINGSTON A400",
                Serial = "S1",
                Kind = "ssd",
                Hours = 8760,
                MaxTemp = 48,
                ReadMBs = 450,
                WriteMBs = 400,
                SelfTest = "ok",
                Smart = new BenchSmart { Verdict = "ok" }
            });
            tune?.Invoke(r);
            r.Evaluate(new BenchLimits());
            return r;
        }
    }
}
