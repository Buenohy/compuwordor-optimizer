using System;
using System.Collections.Generic;
using System.Management;

namespace CMOptimizer.Core
{
    /// <summary>Consultas WMI curtas: qualquer falha vira lista vazia e uma linha no registro.</summary>
    public static class Wmi
    {
        public static List<Dictionary<string, object?>> Query(string scope, string query, int timeoutSeconds = 15) => Query(scope, query, out _, timeoutSeconds);

        public static List<Dictionary<string, object?>> Query(string scope, string query, out bool answered, int timeoutSeconds = 15)
        {
            var list = new List<Dictionary<string, object?>>();
            answered = true;
            try
            {
                using var s = new ManagementObjectSearcher(new ManagementScope(scope), new ObjectQuery(query),
                    new EnumerationOptions { Timeout = TimeSpan.FromSeconds(timeoutSeconds), ReturnImmediately = true, Rewindable = false });
                using var results = s.Get();
                foreach (var o in results)
                {
                    using (o)
                    {
                        var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                        foreach (var p in o.Properties) row[p.Name] = p.Value;
                        list.Add(row);
                    }
                }
            }
            catch (Exception ex)
            {
                answered = false;
                Log.Warn($"WMI {scope} \"{query}\": {ex.Message}");
            }
            return list;
        }

        public static string Text(this Dictionary<string, object?> row, string name) =>
            row.TryGetValue(name, out var v) ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture)?.Trim() ?? "" : "";

        public static long? Num(this Dictionary<string, object?> row, string name)
        {
            if (!row.TryGetValue(name, out var v) || v == null) return null;
            try { return Convert.ToInt64(v, System.Globalization.CultureInfo.InvariantCulture); } catch { return null; }
        }

        public static bool? Bool(this Dictionary<string, object?> row, string name) =>
            row.TryGetValue(name, out var v) && v is bool b ? b : null;
    }
}
