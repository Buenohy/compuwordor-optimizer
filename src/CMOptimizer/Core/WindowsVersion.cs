using System;

namespace CMOptimizer.Core
{
    /// <summary>Versão do Windows lida do Registro (as APIs antigas mentem o número).</summary>
    public sealed class WindowsVersion
    {
        private const string Key = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";

        public int Build { get; set; }
        public int Revision { get; set; }
        public string Release { get; set; } = "";
        public string Edition { get; set; } = "";

        public bool Is11 => Build >= 22000;
        public bool Is10 => Build >= 10240;
        public bool Is8 => Build >= 9200;

        public string Name
        {
            get
            {
                var n = Edition.Length > 0 ? Edition : "Windows";
                if (Is11) n = n.Replace("Windows 10", "Windows 11");
                return Release.Length > 0 ? n + " " + Release : n;
            }
        }

        public string FullBuild => Revision > 0 ? $"{Build}.{Revision}" : Build.ToString();

        /// <summary>
        /// As chaves "Pesquisas na Web" e "Microsoft Store" da pesquisa chegaram às Configurações
        /// nas compilações 26100.9278, 26200.9278 e 28000.3086.
        /// </summary>
        public bool HasSearchSuggestionSwitches =>
            Build is 26100 or 26200 ? Revision >= 9278 :
            Build is >= 26300 and < 28000 ? true :
            Build >= 28000 && (Build > 28000 || Revision >= 3086);

        public static WindowsVersion Read(IRegistryStore reg)
        {
            int.TryParse(reg.GetText(Hive.LocalMachine, Key, "CurrentBuildNumber"), out var build);
            return new WindowsVersion
            {
                Build = build,
                Revision = reg.GetInt(Hive.LocalMachine, Key, "UBR") ?? 0,
                Release = reg.GetText(Hive.LocalMachine, Key, "DisplayVersion") ?? "",
                Edition = reg.GetText(Hive.LocalMachine, Key, "ProductName") ?? ""
            };
        }

        private static WindowsVersion? _current;
        public static WindowsVersion Current => _current ??= Read(WindowsRegistry.Instance);
    }
}
