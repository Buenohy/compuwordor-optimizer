using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace CMOptimizer.Services
{
    /// <summary>
    /// O relatório de uma corrida da bancada, no formato combinado na ARQUITETURA-BANCADA.md (seção 5.1).
    /// Os nomes do JSON são os do contrato (em português), por isso cada campo leva o seu DataMember;
    /// o Core/Json.cs serializa como em todo o app.
    /// </summary>
    [DataContract]
    internal sealed class BenchReport
    {
        public const string PhaseIn = "entrada";
        public const string PhaseOut = "saida";

        [DataMember(Name = "origem")] public string Origin { get; set; } = "CMOptimizer";
        [DataMember(Name = "versao_app")] public string AppVersion { get; set; } = "";
        [DataMember(Name = "fase")] public string Phase { get; set; } = PhaseIn;
        [DataMember(Name = "criado_em")] public string CreatedAt { get; set; } = "";
        [DataMember(Name = "tecnico")] public string Technician { get; set; } = "";
        [DataMember(Name = "tecnico_glpi_id")] public int TechnicianGlpiId { get; set; }
        [DataMember(Name = "chamado")] public string Ticket { get; set; } = "";
        [DataMember(Name = "computador")] public BenchComputer Computer { get; set; } = new BenchComputer();
        [DataMember(Name = "cpu")] public BenchCpu Cpu { get; set; } = new BenchCpu();
        [DataMember(Name = "gpu", EmitDefaultValue = false)] public BenchGpu? Gpu { get; set; }
        [DataMember(Name = "discos")] public List<BenchDisk> Disks { get; set; } = new List<BenchDisk>();
        [DataMember(Name = "bateria", EmitDefaultValue = false)] public BenchBattery? Battery { get; set; }
        [DataMember(Name = "windows")] public BenchWindows Windows { get; set; } = new BenchWindows();
        [DataMember(Name = "veredito")] public BenchVerdict Verdict { get; set; } = new BenchVerdict();

        /// <summary>O valor que vai no JSON para cada resultado de DISM/SFC.</summary>
        public static string Token(RepairVerdict v) => v switch
        {
            RepairVerdict.Healthy => "integro",
            RepairVerdict.Repairable => "reparavel",
            RepairVerdict.Repaired => "reparado",
            RepairVerdict.Unrepairable => "irreparavel",
            RepairVerdict.PendingReboot => "reinicio_pendente",
            RepairVerdict.NotRun => "nao_rodou",
            _ => "desconhecido"
        };

        /// <summary>Calcula o veredito a partir dos limites. Os motivos saem em frase, para o técnico e o cliente.</summary>
        public void Evaluate(BenchLimits limits)
        {
            var reasons = new List<string>();
            bool failed = false;
            void Attention(string why) => reasons.Add(why);
            void Fail(string why) { reasons.Add(why); failed = true; }

            if (Cpu.Aborted) Fail($"O estresse de CPU foi interrompido por segurança: {Cpu.AbortReason.Or("temperatura acima do limite")}");
            else if (Cpu.MaxTemp is { } t && t >= limits.CpuTempAttention) Attention($"CPU atingiu {t:0} °C no estresse");
            if (Cpu.SustainedClockPct is { } clock && clock < limits.SustainedClockMinPct)
                Attention($"CPU perdeu {100 - clock:0}% de clock sob carga (throttling)");
            if (Gpu?.MaxTemp is { } g && g >= limits.GpuTempAttention) Attention($"GPU atingiu {g:0} °C no estresse");

            foreach (var d in Disks)
            {
                string name = d.Model.Or("disco");
                if (d.Smart.Verdict.Same("reprovado")) Fail($"{name}: o próprio firmware reprovou o SMART (status FAILED)");
                if (d.Smart.Pending > 0) Fail($"{name}: {d.Smart.Pending} setores pendentes no SMART (fazer backup primeiro)");
                if (d.Smart.Uncorrectable > 0) Fail($"{name}: {d.Smart.Uncorrectable} setores incorrigíveis no SMART");
                if (d.Smart.Reallocated >= limits.ReallocatedFail) Fail($"{name}: {d.Smart.Reallocated} setores realocados");
                else if (d.Smart.Reallocated > 0) Attention($"{name}: {d.Smart.Reallocated} setores realocados");
                if (d.SurfaceUnreadable is > 0) Fail($"{name}: {d.SurfaceUnreadable} blocos ilegíveis na varredura");
                if (d.SelfTest.Same("falhou")) Fail($"{name}: o self-test do próprio disco falhou");
                if (d.Smart.Crc > 0) Attention($"{name}: {d.Smart.Crc} erros de CRC (conferir o cabo)");
                if (d.Smart.LifeUsedPct is { } life && life >= limits.LifeUsedAttention) Attention($"{name}: {life}% da vida útil usada");
                if (d.SurfaceSlow is { } slow && slow > 0) Attention($"{name}: {slow} blocos lentos na varredura");
                if (d.MaxTemp is { } dt && dt >= limits.DiskTempAttention) Attention($"{name}: chegou a {dt:0} °C sob carga");
            }

            if (Windows.Dism == Token(RepairVerdict.Unrepairable)) Fail("DISM: danos que o Windows não consegue consertar");
            else if (Windows.Dism == Token(RepairVerdict.Repairable)) Attention("DISM: há danos reparáveis no Windows");
            if (Windows.Sfc == Token(RepairVerdict.Repairable)) Attention("SFC: arquivos do Windows diferentes do original");
            if (Windows.BlueScreens7d > 0) Attention($"{Windows.BlueScreens7d} tela(s) azul(is) nos últimos 7 dias");
            if (Battery?.WearPct is { } wear && wear >= limits.BatteryWearAttention) Attention($"Bateria com {wear:0}% de desgaste");

            Verdict = new BenchVerdict
            {
                Result = failed ? "reprovado" : reasons.Count > 0 ? "atencao" : "aprovado",
                Reasons = reasons
            };
        }
    }

    [DataContract]
    internal sealed class BenchComputer
    {
        [DataMember(Name = "serial")] public string Serial { get; set; } = "";
        [DataMember(Name = "uuid")] public string Uuid { get; set; } = "";
        [DataMember(Name = "nome")] public string Name { get; set; } = "";
        [DataMember(Name = "windows")] public string Windows { get; set; } = "";
    }

    [DataContract]
    internal sealed class BenchCpu
    {
        [DataMember(Name = "modelo")] public string Model { get; set; } = "";
        [DataMember(Name = "temp_ocioso", EmitDefaultValue = false)] public double? IdleTemp { get; set; }
        [DataMember(Name = "temp_max", EmitDefaultValue = false)] public double? MaxTemp { get; set; }
        [DataMember(Name = "temp_retorno", EmitDefaultValue = false)] public double? ReturnTemp { get; set; }
        [DataMember(Name = "clock_sustentado_pct", EmitDefaultValue = false)] public double? SustainedClockPct { get; set; }
        [DataMember(Name = "duracao_s")] public double DurationS { get; set; }
        [DataMember(Name = "abortado")] public bool Aborted { get; set; }
        [DataMember(Name = "motivo_aborto", EmitDefaultValue = false)] public string? AbortReason { get; set; }
        [DataMember(Name = "whea")] public int Whea { get; set; }
    }

    [DataContract]
    internal sealed class BenchGpu
    {
        [DataMember(Name = "modelo")] public string Model { get; set; } = "";
        [DataMember(Name = "temp_ocioso", EmitDefaultValue = false)] public double? IdleTemp { get; set; }
        [DataMember(Name = "temp_max", EmitDefaultValue = false)] public double? MaxTemp { get; set; }
    }

    [DataContract]
    internal sealed class BenchDisk
    {
        [DataMember(Name = "modelo")] public string Model { get; set; } = "";
        [DataMember(Name = "serial")] public string Serial { get; set; } = "";
        [DataMember(Name = "tipo")] public string Kind { get; set; } = "";
        [DataMember(Name = "horas", EmitDefaultValue = false)] public int? Hours { get; set; }
        [DataMember(Name = "smart")] public BenchSmart Smart { get; set; } = new BenchSmart();
        [DataMember(Name = "selftest_curto")] public string SelfTest { get; set; } = "nao_rodou";
        [DataMember(Name = "temp_max", EmitDefaultValue = false)] public double? MaxTemp { get; set; }
        [DataMember(Name = "leitura_mbs", EmitDefaultValue = false)] public double? ReadMBs { get; set; }
        [DataMember(Name = "escrita_mbs", EmitDefaultValue = false)] public double? WriteMBs { get; set; }
        [DataMember(Name = "superficie_lentos", EmitDefaultValue = false)] public int? SurfaceSlow { get; set; }
        [DataMember(Name = "superficie_ilegiveis", EmitDefaultValue = false)] public int? SurfaceUnreadable { get; set; }
    }

    [DataContract]
    internal sealed class BenchSmart
    {
        [DataMember(Name = "veredito")] public string Verdict { get; set; } = "desconhecido";
        [DataMember(Name = "vida_usada_pct", EmitDefaultValue = false)] public int? LifeUsedPct { get; set; }
        [DataMember(Name = "realocados")] public int Reallocated { get; set; }
        [DataMember(Name = "pendentes")] public int Pending { get; set; }
        [DataMember(Name = "incorrigiveis")] public int Uncorrectable { get; set; }
        [DataMember(Name = "crc")] public int Crc { get; set; }
    }

    [DataContract]
    internal sealed class BenchBattery
    {
        [DataMember(Name = "desgaste_pct")] public double WearPct { get; set; }
    }

    [DataContract]
    internal sealed class BenchWindows
    {
        [DataMember(Name = "dism")] public string Dism { get; set; } = "nao_rodou";
        [DataMember(Name = "dism_codigo")] public int DismCode { get; set; }
        [DataMember(Name = "sfc")] public string Sfc { get; set; } = "nao_rodou";
        [DataMember(Name = "sfc_codigo")] public int SfcCode { get; set; }
        [DataMember(Name = "telas_azuis_7d")] public int BlueScreens7d { get; set; }
        [DataMember(Name = "duracao_s")] public double DurationS { get; set; }
        [DataMember(Name = "saida_resumida")] public string Summary { get; set; } = "";
    }

    [DataContract]
    internal sealed class BenchVerdict
    {
        [DataMember(Name = "resultado")] public string Result { get; set; } = "nao_avaliado";
        [DataMember(Name = "motivos")] public List<string> Reasons { get; set; } = new List<string>();
    }

    /// <summary>
    /// Limites que separam aprovado, atenção e reprovado. Ficam num lugar só, com os padrões conservadores
    /// da arquitetura; a calibração fina por família de peça é validação registrada lá.
    /// </summary>
    internal sealed class BenchLimits
    {
        public double CpuTempAttention { get; set; } = 95;
        public double GpuTempAttention { get; set; } = 90;
        public double DiskTempAttention { get; set; } = 60;
        /// <summary>Clock sustentado abaixo disso (% do base) = throttling digno de nota.</summary>
        public double SustainedClockMinPct { get; set; } = 80;
        /// <summary>Realocados a partir daqui reprovam; abaixo, só atenção.</summary>
        public int ReallocatedFail { get; set; } = 50;
        public int LifeUsedAttention { get; set; } = 90;
        public double BatteryWearAttention { get; set; } = 40;
    }
}
