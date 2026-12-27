using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    public enum DiskRoom { Fine, Tight, Full }

    public sealed class VolumeInfo
    {
        public string Root { get; internal set; } = "";
        public string Label { get; internal set; } = "";
        public long Total { get; internal set; }
        public long Free { get; internal set; }
        public long Used => Total - Free;
        public double UsedFraction => Total > 0 ? (double)Used / Total : 0;
        public bool IsSystem { get; internal set; }
        /// <summary>Folga do disco. Em discos muito grandes, 10% livres ainda é bastante espaço.</summary>
        public DiskRoom Room
        {
            get
            {
                double free = 1 - UsedFraction, gb = Free / (1024d * 1024 * 1024);
                if (Total <= 0) return DiskRoom.Fine;
                if (gb < 10 || (free < .05 && gb < 50)) return DiskRoom.Full;
                return gb < 25 || (free < .10 && gb < 100) ? DiskRoom.Tight : DiskRoom.Fine;
            }
        }
        public string Title => (Label.Length > 0 ? Label : "Disco local") + " (" + Root.TrimEnd('\\') + ")";
    }

    public sealed class PhysicalDisk
    {
        public string Name { get; internal set; } = "";
        public string Media { get; internal set; } = "";
        public long Size { get; internal set; }
        /// <summary>0 = saudável, 1 = atenção, 2 = com defeito, nulo = sem informação.</summary>
        public int? Health { get; internal set; }
        public int? WearPercent { get; internal set; }
        public int? Temperature { get; internal set; }
        public long? Hours { get; internal set; }
    }

    public static class DiskInfo
    {
        public static List<VolumeInfo> Volumes()
        {
            if (Samples.Volumes != null) return Samples.Volumes();
#if PREVIA
            // Ensaio: finge que o disco do Windows está quase cheio.
            if (int.TryParse(Environment.GetEnvironmentVariable("CMO_LIVRE_GB"), out var gb))
                return new List<VolumeInfo> { new() { Root = @"C:\", Total = 237L << 30, Free = (long)gb << 30, IsSystem = true } };
#endif
            var list = new List<VolumeInfo>();
            var sys = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? @"C:\";
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (d.DriveType is not (DriveType.Fixed or DriveType.Removable) || !d.IsReady) continue;
                    list.Add(new VolumeInfo { Root = d.Name, Label = d.VolumeLabel ?? "", Total = d.TotalSize, Free = d.TotalFreeSpace, IsSystem = d.Name.Same(sys) });
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            return list.OrderByDescending(v => v.IsSystem).ThenBy(v => v.Root).ToList();
        }

        public static VolumeInfo? System() => Volumes().FirstOrDefault(v => v.IsSystem) ?? Volumes().FirstOrDefault();

        public static List<PhysicalDisk> Physical()
        {
            if (Samples.Disks != null) return Samples.Disks();
            const string scope = @"root\Microsoft\Windows\Storage";
            var list = new List<PhysicalDisk>();
            if (!WindowsVersion.Current.Is8)
            {
                // O Windows 7 só diz se o disco avisou que vai falhar.
                foreach (var d in Wmi.Query(@"root\cimv2", "SELECT Model, Size, Status, InterfaceType FROM Win32_DiskDrive"))
                    list.Add(new PhysicalDisk
                    {
                        Name = d.Text("Model"), Media = d.Text("InterfaceType").Same("USB") ? "USB" : "Disco", Size = d.Num("Size") ?? 0,
                        Health = d.Text("Status") switch { "OK" => 0, "Pred Fail" => 1, "Error" or "NonRecover" => 2, _ => null }
                    });
                return list;
            }
            // Desgaste e temperatura só aparecem para administradores.
            var counters = Elevation.IsAdmin
                ? Wmi.Query(scope, "SELECT DeviceId, Wear, Temperature, PowerOnHours FROM MSFT_StorageReliabilityCounter")
                : new List<Dictionary<string, object?>>();
            foreach (var d in Wmi.Query(scope, "SELECT DeviceId, FriendlyName, MediaType, BusType, Size, HealthStatus FROM MSFT_PhysicalDisk"))
            {
                var c = counters.FirstOrDefault(x => x.Text("DeviceId") == d.Text("DeviceId"));
                var temp = c?.Num("Temperature");
                list.Add(new PhysicalDisk
                {
                    Name = d.Text("FriendlyName"),
                    Media = d.Num("BusType") == 17 ? "SSD NVMe" : d.Num("MediaType") switch { 3 => "HD", 4 => "SSD", _ => d.Num("BusType") == 7 ? "USB" : "Disco" },
                    Size = d.Num("Size") ?? 0,
                    Health = d.Num("HealthStatus") is { } h && h <= 2 ? (int)h : null,
                    WearPercent = (int?)c?.Num("Wear"),
                    Temperature = temp is > 0 and < 120 ? (int)temp : null,
                    Hours = c?.Num("PowerOnHours") is > 0 and var ho ? ho : null
                });
            }
            return list;
        }
    }
}
