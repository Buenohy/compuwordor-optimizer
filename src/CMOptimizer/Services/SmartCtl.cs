using System;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>O que o smartctl disse de um disco, já nos valores que o relatório da bancada usa.</summary>
    internal sealed class SmartData
    {
        public string Model { get; set; } = "";
        public string Serial { get; set; } = "";
        public string Kind { get; set; } = "Disco";
        public int? Hours { get; set; }
        public double? Temp { get; set; }
        /// <summary>Total gravado na vida do disco, em bytes. No SATA é estimado (atributo 241 × 512).</summary>
        public long? WrittenBytes { get; set; }
        public bool WrittenApprox { get; set; }
        public BenchSmart Smart { get; } = new BenchSmart();
        /// <summary>O self-test como o disco o vê agora: ok, falhou, andamento, nao_rodou ou desconhecido.</summary>
        public string SelfTest { get; set; } = "desconhecido";
    }

    /// <summary>
    /// Fala com o smartctl do kit (smartmontools, GPL): SMART completo e self-test curto de SATA e NVMe,
    /// sempre em JSON para a leitura não depender do idioma. Sem o exe no kit, a corrida segue sem SMART.
    /// </summary>
    internal sealed class SmartCtl
    {
        private const int WaitMs = 60_000;
        private readonly string _exe;

        public SmartCtl(string exe) { _exe = exe; }

        public static SmartCtl? Locate(string toolsFolder) =>
            BenchTools.Find(toolsFolder, "smartctl.exe") is { } exe ? new SmartCtl(exe) : null;

        /// <summary>No Windows o smartctl chama o PhysicalDrive N de /dev/pdN.</summary>
        internal static string Device(int disk) => "/dev/pd" + disk;

        public async Task<SmartData?> Read(int disk, CancellationToken ct = default)
        {
            var r = await Runner.Run(_exe, "-a -j " + Device(disk), null, ct, Encoding.UTF8, null, WaitMs);
            return Parse(r.Output);
        }

        /// <summary>Pede o self-test curto. Falso quando o disco não aceitou (os bits 0 a 2 do código acusam falha de comando).</summary>
        public async Task<bool> StartShortTest(int disk, CancellationToken ct = default)
        {
            var r = await Runner.Run(_exe, "-t short -j " + Device(disk), null, ct, Encoding.UTF8, null, WaitMs);
            return (r.ExitCode & 0b111) == 0;
        }

        public Task Abort(int disk, CancellationToken ct = default) =>
            Runner.Run(_exe, "-X " + Device(disk), null, ct, Encoding.UTF8, null, WaitMs);

        // ---------- leitura do JSON ----------

        internal static SmartData? Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            SmartJson? root;
            try { root = Json.Read<SmartJson>(json); }
            catch (Exception ex) when (ex is SerializationException or System.Xml.XmlException or ArgumentException)
            {
                Log.Warn("smartctl: resposta ilegível (" + ex.Message + ")");
                return null;
            }
            if (root == null || (root.Device == null && root.ModelName == null)) return null;

            var d = new SmartData
            {
                Model = root.ModelName ?? "",
                Serial = root.SerialNumber ?? "",
                SelfTest = SelfTestOf(root)
            };
            bool nvme = (root.Device?.Protocol).Same("NVMe");
            d.Kind = nvme ? "NVMe" : root.RotationRate is > 0 ? "HD" : root.RotationRate == 0 ? "SSD" : "Disco";
            if (root.PowerOn?.Hours is { } h and >= 0 and < 1_000_000) d.Hours = (int)h;
            if (root.Temperature?.Current is { } t and > 0 and < 125) d.Temp = t;

            var s = d.Smart;
            s.Verdict = root.Status?.Passed == true ? "aprovado" : root.Status?.Passed == false ? "reprovado" : "desconhecido";
            if (nvme && root.Nvme is { } log)
            {
                if (log.CriticalWarning is > 0) s.Verdict = "reprovado";
                if (log.PercentageUsed is { } used) s.LifeUsedPct = (int)Math.Min(100, Math.Max(0, used));
                // No NVMe os erros de mídia fazem o papel dos setores incorrigíveis do SATA.
                s.Uncorrectable = ClampInt(log.MediaErrors);
                // A norma NVMe conta a escrita em unidades de 1000 blocos de 512 bytes.
                if (log.DataUnitsWritten is > 0 and < long.MaxValue / 512_000 and var du) d.WrittenBytes = du * 512_000;
            }
            else if (root.Attrs?.Table is { } table)
            {
                long Raw(int id) => table.FirstOrDefault(a => a.Id == id)?.Raw?.Value ?? 0;
                int? Norm(int id) => table.FirstOrDefault(a => a.Id == id)?.Value;
                s.Reallocated = ClampInt(Raw(5));
                s.Pending = ClampInt(Raw(197));
                s.Uncorrectable = ClampInt(Raw(198));
                s.Crc = ClampInt(Raw(199));
                if (d.Hours == null && Raw(9) is > 0 and < 1_000_000 and var hours) d.Hours = (int)hours;
                // O valor bruto do atributo 194 traz a temperatura no byte baixo (o resto é mínima/máxima).
                if (d.Temp == null && (Raw(194) & 0xFF) is > 0 and < 125 and var temp) d.Temp = temp;
                // 241 costuma ser LBAs gravados (setores de 512); alguns fabricantes usam outra unidade, daí "aprox.".
                if (Raw(241) is > 0 and < long.MaxValue / 512 and var written) { d.WrittenBytes = written * 512; d.WrittenApprox = true; }
                if (d.Kind == "SSD" && (Norm(231) ?? Norm(202) ?? Norm(177)) is { } left and >= 0 and <= 100)
                    s.LifeUsedPct = 100 - (int)left;
            }
            return d;
        }

        /// <summary>O estado do self-test nas duas formas do JSON: a do SATA e a do NVMe.</summary>
        internal static string SelfTestOf(SmartJson root)
        {
            if (root.AtaData?.SelfTest?.Status is { } s)
            {
                if (s.RemainingPercent != null) return "andamento";
                return s.Passed switch { true => "ok", false => "falhou", _ => "desconhecido" };
            }
            if (root.NvmeTest is { } t)
            {
                if ((t.Current?.Value ?? 0) != 0) return "andamento";
                var r = t.Table?.FirstOrDefault()?.Result?.Value;
                // 0 = terminou sem erro; 5 a 7 = falha de verdade; o resto é teste interrompido.
                return r == null ? "desconhecido" : r == 0 ? "ok" : r is >= 5 and <= 7 ? "falhou" : "nao_rodou";
            }
            return "desconhecido";
        }

        private static int ClampInt(long? v) => v is { } x ? (int)Math.Min(Math.Max(0, x), int.MaxValue) : 0;
    }

    // ---------- só os pedaços do JSON do smartctl que a bancada lê ----------

    [DataContract]
    internal sealed class SmartJson
    {
        [DataMember(Name = "model_name")] public string? ModelName { get; set; }
        [DataMember(Name = "serial_number")] public string? SerialNumber { get; set; }
        [DataMember(Name = "rotation_rate")] public int? RotationRate { get; set; }
        [DataMember(Name = "device")] public SmartDevice? Device { get; set; }
        [DataMember(Name = "smart_status")] public SmartStatus? Status { get; set; }
        [DataMember(Name = "power_on_time")] public SmartPowerOn? PowerOn { get; set; }
        [DataMember(Name = "temperature")] public SmartTemp? Temperature { get; set; }
        [DataMember(Name = "nvme_smart_health_information_log")] public NvmeHealth? Nvme { get; set; }
        [DataMember(Name = "ata_smart_attributes")] public AtaAttrs? Attrs { get; set; }
        [DataMember(Name = "ata_smart_data")] public AtaData? AtaData { get; set; }
        [DataMember(Name = "nvme_self_test_log")] public NvmeSelfTest? NvmeTest { get; set; }
    }

    [DataContract] internal sealed class SmartDevice { [DataMember(Name = "protocol")] public string? Protocol { get; set; } }
    [DataContract] internal sealed class SmartStatus { [DataMember(Name = "passed")] public bool? Passed { get; set; } }
    [DataContract] internal sealed class SmartPowerOn { [DataMember(Name = "hours")] public long? Hours { get; set; } }
    [DataContract] internal sealed class SmartTemp { [DataMember(Name = "current")] public int? Current { get; set; } }

    [DataContract]
    internal sealed class NvmeHealth
    {
        [DataMember(Name = "critical_warning")] public int? CriticalWarning { get; set; }
        [DataMember(Name = "percentage_used")] public int? PercentageUsed { get; set; }
        [DataMember(Name = "media_errors")] public long? MediaErrors { get; set; }
        [DataMember(Name = "data_units_written")] public long? DataUnitsWritten { get; set; }
    }

    [DataContract] internal sealed class AtaAttrs { [DataMember(Name = "table")] public System.Collections.Generic.List<AtaAttr>? Table { get; set; } }

    [DataContract]
    internal sealed class AtaAttr
    {
        [DataMember(Name = "id")] public int Id { get; set; }
        [DataMember(Name = "value")] public int? Value { get; set; }
        [DataMember(Name = "raw")] public AtaRaw? Raw { get; set; }
    }

    [DataContract] internal sealed class AtaRaw { [DataMember(Name = "value")] public long? Value { get; set; } }
    [DataContract] internal sealed class AtaData { [DataMember(Name = "self_test")] public AtaSelfTest? SelfTest { get; set; } }
    [DataContract] internal sealed class AtaSelfTest { [DataMember(Name = "status")] public AtaSelfTestStatus? Status { get; set; } }

    [DataContract]
    internal sealed class AtaSelfTestStatus
    {
        [DataMember(Name = "passed")] public bool? Passed { get; set; }
        [DataMember(Name = "remaining_percent")] public int? RemainingPercent { get; set; }
    }

    [DataContract]
    internal sealed class NvmeSelfTest
    {
        [DataMember(Name = "current_self_test_operation")] public NvmeTestOp? Current { get; set; }
        [DataMember(Name = "table")] public System.Collections.Generic.List<NvmeTestRow>? Table { get; set; }
    }

    [DataContract] internal sealed class NvmeTestOp { [DataMember(Name = "value")] public int? Value { get; set; } }
    [DataContract] internal sealed class NvmeTestRow { [DataMember(Name = "self_test_result")] public NvmeTestResult? Result { get; set; } }
    [DataContract] internal sealed class NvmeTestResult { [DataMember(Name = "value")] public int? Value { get; set; } }
}
