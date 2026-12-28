using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>O que o firmware conta da bateria. Campo vazio ou nulo é firmware que não diz.</summary>
    internal sealed class BatteryData
    {
        public string Maker = "", Model = "", Serial = "";
        public int? DesignedMwh, FullMwh, CycleCount, ChargePct;
        public bool? AcOnline, Charging;

        /// <summary>
        /// 100 × (1 − carga real/projeto), com 1 casa. Bateria nova carrega acima do projeto:
        /// isso conta como 0, nunca como desgaste negativo.
        /// </summary>
        public double? WearPct =>
            FullMwh is { } full && DesignedMwh is { } designed && designed > 0
                ? Math.Max(0, Math.Round(100 - 100d * full / designed, 1, MidpointRounding.AwayFromZero))
                : null;
    }

    /// <summary>
    /// Leitura completa da bateria pelo WMI: identificação, capacidades, ciclos e a carga de agora.
    /// Vai além da saúde básica que o PcInfo.Power mostra na ficha.
    /// </summary>
    internal static class BatteryInfo
    {
        private const string WmiScope = @"root\wmi";

        /// <summary>
        /// Lê a bateria da máquina. Nulo = máquina sem bateria: o aviso rápido do Windows corta o
        /// desktop antes das 5 consultas; se ele mentir, as classes de root\wmi recusam a consulta
        /// (o Wmi.Query engole e devolve listas vazias) e o Win32_Battery vem sem linhas.
        /// </summary>
        public static BatteryData? Read()
        {
            var status = System.Windows.Forms.SystemInformation.PowerStatus.BatteryChargeStatus;
            if ((status & System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) != 0 || status == System.Windows.Forms.BatteryChargeStatus.Unknown) return null;
            return From(
                Wmi.Query(WmiScope, "SELECT DesignedCapacity, ManufactureName, DeviceName, SerialNumber FROM BatteryStaticData"),
                Wmi.Query(WmiScope, "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity"),
                Wmi.Query(WmiScope, "SELECT CycleCount FROM BatteryCycleCount"),
                Wmi.Query(WmiScope, "SELECT PowerOnline, Charging FROM BatteryStatus"),
                Wmi.Query(@"root\cimv2", "SELECT EstimatedChargeRemaining FROM Win32_Battery"));
        }

        /// <summary>Monta a leitura a partir das linhas cruas. Separado do Read para testar sem bateria de verdade.</summary>
        internal static BatteryData? From(
            List<Dictionary<string, object?>> staticData,
            List<Dictionary<string, object?>> fullCharged,
            List<Dictionary<string, object?>> cycles,
            List<Dictionary<string, object?>> status,
            List<Dictionary<string, object?>> win32)
        {
            if (staticData.Count == 0 && fullCharged.Count == 0 && cycles.Count == 0 && status.Count == 0 && win32.Count == 0)
                return null; // nenhuma classe respondeu nada: máquina sem bateria
            var d = new BatteryData();
            if (staticData.FirstOrDefault() is { } s)
            {
                d.Maker = CleanText(s, "ManufactureName");
                d.Model = CleanText(s, "DeviceName");
                d.Serial = CleanText(s, "SerialNumber");
                d.DesignedMwh = Positive(s.Num("DesignedCapacity"));
            }
            d.FullMwh = Positive(fullCharged.FirstOrDefault()?.Num("FullChargedCapacity"));
            d.CycleCount = Positive(cycles.FirstOrDefault()?.Num("CycleCount")); // zero = firmware que não conta ciclos
            if (status.FirstOrDefault() is { } now)
            {
                d.AcOnline = now.Bool("PowerOnline");
                d.Charging = now.Bool("Charging");
            }
            if (win32.FirstOrDefault()?.Num("EstimatedChargeRemaining") is { } pct and >= 0)
                d.ChargePct = (int)Math.Min(100, pct); // alguns firmwares passam de 100 por instantes
            return d;
        }

        /// <summary>A frase da ficha. Cada pedaço só entra quando o dado existe; sem nenhum, "sem leitura".</summary>
        public static string Line(BatteryData d)
        {
            var parts = new List<string>();
            // A identificação primeiro: é o que o Gabriel anota para pedir a bateria certa.
            var id = (d.Maker + " " + d.Model).Trim();
            if (d.Serial.Length > 0) id = (id.Length > 0 ? id + " " : "") + "(série " + d.Serial + ")";
            if (id.Length > 0) parts.Add(id);
            if (d.WearPct is { } wear && d.DesignedMwh is { } designed && d.FullMwh is { } full)
                parts.Add($"{wear.ToString("0.#", Fmt.Culture)}% de desgaste (projeto {Fmt.Number(designed)} mWh, carga real {Fmt.Number(full)} mWh)");
            if (d.CycleCount is { } cycleCount) parts.Add(Fmt.Count(cycleCount, "ciclo", "ciclos"));
            var charge = d.ChargePct is { } pct ? pct + "%" : "";
            var supply = (d.AcOnline, d.Charging) switch
            {
                (true, true) => "carregando na tomada",
                (true, _) => "na tomada",
                (false, _) => "na bateria",
                (_, true) => "carregando",
                _ => "",
            };
            if (charge.Length > 0 || supply.Length > 0)
                parts.Add(charge.Length > 0 && supply.Length > 0 ? charge + ", " + supply : charge + supply);
            return parts.Count == 0 ? "sem leitura" : string.Join(" — ", parts);
        }

        /// <summary>Números do firmware: zero e marcadores de "não sei" (0xFFFFFFFF) viram nulo.</summary>
        private static int? Positive(long? value) => value is > 0 and <= int.MaxValue ? (int)value : null;

        /// <summary>
        /// Campo texto que, conforme o firmware, chega como string ou como vetor de códigos de
        /// caracteres (ushort/byte). Fica só o ASCII imprimível: fora disso é terminador ou enchimento.
        /// </summary>
        private static string CleanText(Dictionary<string, object?> row, string name)
        {
            if (!row.TryGetValue(name, out var value)) return "";
            var raw = value switch
            {
                string s => s,
                ushort[] u => new string(Array.ConvertAll(u, c => (char)c)),
                short[] h => new string(Array.ConvertAll(h, c => (char)(ushort)c)),
                byte[] b => new string(Array.ConvertAll(b, c => (char)c)),
                char[] c => new string(c),
                _ => "",
            };
            var sb = new StringBuilder(raw.Length);
            foreach (var c in raw)
                if (c is >= ' ' and <= '~') sb.Append(c);
            return PcInfo.Useful(sb.ToString()); // o Useful já apara e descarta "Unknown" e companhia
        }
    }
}
