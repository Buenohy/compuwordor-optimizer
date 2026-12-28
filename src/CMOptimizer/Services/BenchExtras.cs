using System.Runtime.Serialization;

namespace CMOptimizer.Services
{
    /// <summary>
    /// O que o atendimento coleta fora das corridas (parte 2 da arquitetura): a ficha para a OS,
    /// o estado do BitLocker, o resumo dos logs e, nas ondas seguintes, backup, portas e notebook.
    /// Vale por atendimento (não por fase) e persiste em extras.json no kit, como os relatórios.
    /// </summary>
    [DataContract]
    internal sealed class BenchExtras
    {
        [DataMember(Name = "ficha", EmitDefaultValue = false)] public string? SpecText { get; set; }
        [DataMember(Name = "checklist_notebook", EmitDefaultValue = false)] public string? NotebookText { get; set; }
        [DataMember(Name = "bateria_desgaste_pct", EmitDefaultValue = false)] public double? BatteryWearPct { get; set; }
        [DataMember(Name = "bateria_ciclos", EmitDefaultValue = false)] public int? BatteryCycles { get; set; }
        [DataMember(Name = "bitlocker", EmitDefaultValue = false)] public string? BitLocker { get; set; }
        [DataMember(Name = "logs_resumo", EmitDefaultValue = false)] public string? EventsSummary { get; set; }
        [DataMember(Name = "backup", EmitDefaultValue = false)] public string? Backup { get; set; }
        [DataMember(Name = "portas", EmitDefaultValue = false)] public string? Ports { get; set; }

        /// <summary>A pasta de destino escolhida na aba Backup, lembrada pelo atendimento.</summary>
        [DataMember(Name = "backup_pasta", EmitDefaultValue = false)] public string? BackupFolder { get; set; }

        // Entradas manuais da ficha (etiqueta e multímetro), lembradas por atendimento.
        [DataMember(Name = "bateria_3v", EmitDefaultValue = false)] public string? CmosBattery { get; set; }
        [DataMember(Name = "fonte_marca", EmitDefaultValue = false)] public string? PsuMaker { get; set; }
        [DataMember(Name = "fonte_modelo", EmitDefaultValue = false)] public string? PsuModel { get; set; }
        [DataMember(Name = "fonte_watts", EmitDefaultValue = false)] public string? PsuWatts { get; set; }
    }
}
