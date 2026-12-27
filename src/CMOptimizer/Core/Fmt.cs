using System;
using System.Globalization;

namespace CMOptimizer.Core
{
    /// <summary>Formatação de tamanhos, datas e contagens em português.</summary>
    public static class Fmt
    {
        public static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("pt-BR");

        /// <summary>Código de saída como aparece na documentação do Windows: 0xE000022F, e não -536870353.</summary>
        public static string Code(int code) => code < 0 ? "0x" + code.ToString("X8") : code.ToString(Culture);

        /// <summary>Usa a mesma conta do Windows: 1 GB = 1024 MB.</summary>
        public static string Bytes(long bytes)
        {
            if (bytes < 0) return "-" + Bytes(-bytes);
            if (bytes < 1024) return bytes == 1 ? "1 byte" : bytes + " bytes";
            double v = bytes / 1024d;
            string[] units = { "KB", "MB", "GB", "TB", "PB" };
            int i = 0;
            while (v >= 1000 && i < units.Length - 1) { v /= 1024; i++; }
            string f = i == 0 ? "0" : v < 10 ? (i >= 2 ? "0.0#" : "0.0") : v < 100 && i >= 2 ? "0.0" : "0";
            if (i == 3) f = "0.0#";
            return v.ToString(f, Culture) + " " + units[i];
        }

        /// <summary>Tamanho de peça, que costuma ser redondo: "64 GB" em vez de "64,0 GB".</summary>
        public static string Whole(long bytes) => Bytes(bytes).Replace(",0 ", " ").Replace(",00 ", " ");

        public static string Percent(double fraction) =>
            (fraction * 100).ToString(fraction is > 0 and < 0.01 ? "0.0" : "0", Culture) + "%";

        public static string Number(long n) => n.ToString("N0", Culture);

        /// <summary>"1 arquivo", "1.250 arquivos".</summary>
        public static string Count(long n, string singular, string plural) =>
            Number(n) + " " + (n == 1 ? singular : plural);

        public static string When(DateTime d, DateTime? now = null)
        {
            var n = now ?? DateTime.Now;
            if (d == DateTime.MinValue || d.Year < 1990) return "nunca";
            var days = (n.Date - d.Date).Days;
            if (days == 0) return "hoje, " + d.ToString("HH:mm", Culture);
            if (days == 1) return "ontem, " + d.ToString("HH:mm", Culture);
            if (days is > 1 and < 7) return $"há {days} dias";
            return d.ToString("dd/MM/yyyy", Culture);
        }

        public static string Age(DateTime d, DateTime? now = null)
        {
            var n = now ?? DateTime.Now;
            var days = (int)(n - d).TotalDays;
            if (days <= 0) return "hoje";
            if (days == 1) return "há 1 dia";
            if (days < 60) return $"há {days} dias";
            if (days < 730) return $"há {days / 30} meses";
            return $"há {days / 365} anos";
        }

        public static string Duration(TimeSpan t)
        {
            if (t.TotalSeconds < 1) return "menos de 1 s";
            if (t.TotalMinutes < 1) return $"{(int)t.TotalSeconds} s";
            if (t.TotalHours < 1) return $"{(int)t.TotalMinutes} min";
            if (t.TotalDays < 1) return t.Minutes == 0 ? $"{(int)t.TotalHours} h" : $"{(int)t.TotalHours} h {t.Minutes} min";
            var d = (int)t.TotalDays;
            return (d == 1 ? "1 dia" : d + " dias") + (t.Hours > 0 ? $" e {t.Hours} h" : "");
        }

        public static string Speed(double bitsPerSecond)
        {
            var mbps = bitsPerSecond / 1_000_000d;
            if (mbps >= 1000) return (mbps / 1000).ToString("0.0#", Culture) + " Gbps";
            return mbps.ToString(mbps < 10 ? "0.0" : "0", Culture) + " Mbps";
        }

        public static string Ms(double ms) => ms < 1 ? "menos de 1 ms" : ms.ToString(ms < 10 ? "0.0" : "0", Culture) + " ms";
    }
}
