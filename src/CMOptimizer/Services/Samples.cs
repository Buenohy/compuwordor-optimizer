using System;
using System.Collections.Generic;

namespace CMOptimizer.Services
{
    /// <summary>
    /// Pontos em que a prévia das telas (tests/Previa) troca os dados do PC por exemplos.
    /// No programa de verdade todos ficam nulos.
    /// </summary>
    internal static class Samples
    {
        public static Func<MemoryInfo>? Memory;
        public static Func<(List<HeatReading>, HeatGap)>? Heat;
        public static Func<double>? Cpu;
        public static Action<LiveMeter>? Live;
        public static Func<PcInfo>? Pc;
        public static Func<long>? Uptime;
        public static Func<long>? Temp;
        public static Func<List<ProcGroup>>? Processes;
        public static Func<List<StartupItem>>? Tasks;
        public static Func<List<SecurityItem>>? Security;
        public static Func<List<VolumeInfo>>? Volumes;
        public static Func<List<PhysicalDisk>>? Disks;
        public static Func<List<InstalledApp>>? StoreApps;
        public static Func<UpdateStatus>? UpdateStatus;
        public static Func<List<UpdateItem>>? Updates;
        public static Func<List<DriverDevice>>? Devices;
        public static Func<List<WindowsDriver>>? WindowsDrivers;
        public static Func<List<UpdateHistoryItem>>? UpdateHistory;
        public static Func<List<NetUser>>? NetUsers;
        public static Func<List<RouteHop>>? Route;
        public static Func<List<DnsResult>>? Dns;
        public static Func<List<GameInfo>>? Games;
        public static Func<List<TunedApp>>? Tuned;
        public static Func<List<RestorePoint>>? Points;
        public static Func<List<DefaultAppItem>>? Defaults;
    }
}
