using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>Uma placa de vídeo da ficha técnica.</summary>
    internal sealed class SpecGpu
    {
        public string Name { get; set; } = "";
        /// <summary>Quem montou a placa (ASUS, Gigabyte...), pelo vendor do subsystem PCI; vazio quando não reconhecido.</summary>
        public string Maker { get; set; } = "";
        public long MemoryBytes { get; set; }
        /// <summary>Dedicada, e não o vídeo de dentro do processador.</summary>
        public bool Own { get; set; }
    }

    /// <summary>Um pente de memória da ficha técnica.</summary>
    internal sealed class SpecRam
    {
        public string Maker { get; set; } = "";
        public string Part { get; set; } = "";
        public string Serial { get; set; } = "";
        /// <summary>"DDR3", "DDR4", "DDR5"...; vazio quando o SMBIOS não diz (Windows 7).</summary>
        public string Type { get; set; } = "";
        public string Slot { get; set; } = "";
        public long CapacityBytes { get; set; }
        public int Mhz { get; set; }
    }

    /// <summary>Um disco da ficha técnica. Quem preenche é o integrador, com os números do smartctl.</summary>
    internal sealed class SpecDisk
    {
        public string Model { get; set; } = "";
        public string Maker { get; set; } = "";
        /// <summary>"NVMe", "SSD" ou "HD".</summary>
        public string Kind { get; set; } = "";
        public long SizeBytes { get; set; }
        /// <summary>Vida restante em %; nulo quando a peça não informa (caso típico de HD).</summary>
        public int? HealthPct { get; set; }
        /// <summary>Veredito pronto da aba: "saudável", "atenção" ou "falhando". A ficha não recalcula régua.</summary>
        public string HealthWord { get; set; } = "";
        public double? TempC { get; set; }
        public long? UsedBytes { get; set; }
        public long? FreeBytes { get; set; }
        public int? Hours { get; set; }
        public long? WrittenBytes { get; set; }
        /// <summary>O disco não conta a gravação direto e o número veio de uma conta aproximada.</summary>
        public bool WrittenApprox { get; set; }
        /// <summary>Contagem de inícios/paradas do smartctl; típica de HD, mas sai sempre que houver o dado.</summary>
        public long? StartStop { get; set; }
    }

    /// <summary>Tudo que a ficha técnica da ordem de serviço imprime, já coletado ou preenchido por fora.</summary>
    internal sealed class SpecData
    {
        public string CpuModel { get; set; } = "";
        public string CpuSocket { get; set; } = "";
        public List<SpecGpu> Gpus { get; } = new();
        public string BoardMaker { get; set; } = "";
        public string BoardModel { get; set; } = "";
        public int RamSlots { get; set; }
        public List<SpecRam> Ram { get; } = new();
        /// <summary>Fica vazio na coleta: o integrador põe aqui o que o smartctl leu.</summary>
        public List<SpecDisk> Disks { get; } = new();
        public string WindowsName { get; set; } = "";
        public string WindowsVersion { get; set; } = "";
        public bool? Uefi { get; set; }
        public bool? SecureBoot { get; set; }
        public string TpmVersion { get; set; } = "";
        /// <summary>Frase pronta de Win11Verdict, para sair como está na ficha.</summary>
        public string Win11 { get; set; } = "";
        /// <summary>A chave fica guardada para quem precisar; a ficha só imprime sim/não.</summary>
        public string OemKey { get; set; } = "";
        public bool OemKeyPresent => OemKey.Length > 0;
        public bool IsLaptop { get; set; }
        /// <summary>Preenchidas por fora (sensores e BitLocker não se leem aqui).</summary>
        public string BatteryLine { get; set; } = "";
        public string BitLockerLine { get; set; } = "";
        /// <summary>Campos manuais do técnico: a coleta não tem como saber.</summary>
        public string CmosBattery { get; set; } = "";
        public string PsuMaker { get; set; } = "";
        public string PsuModel { get; set; } = "";
        public string PsuWatts { get; set; } = "";
        /// <summary>Selo de eficiência da fonte ("80 Plus Gold"), também preenchido à mão pela aba.</summary>
        public string PsuSeal { get; set; } = "";
    }

    /// <summary>
    /// A ficha técnica que o técnico cola na ordem de serviço. A coleta (WMI, Registro, firmware) fica
    /// separada da formatação, que é pura e testável; discos e as linhas de bateria e BitLocker chegam
    /// prontos de fora, de quem já os leu.
    /// </summary>
    internal static class SpecSheet
    {
        private const string Cim = @"root\cimv2";

        // ---------- coleta ----------

        /// <summary>
        /// Lê as peças uma vez. O que a leitura do Meu PC já sabe (nome da CPU, encaixes, notebook)
        /// vem dela, cacheada por abertura do app; o resto, cada assunto falha sozinho: o que não der
        /// vira campo vazio e uma linha no registro.
        /// </summary>
        public static SpecData Collect(AppServices s)
        {
            var d = new SpecData();
            var info = PcInfo.Read(s);
            void Try(string what, Action run)
            {
                try { run(); } catch (Exception ex) { Log.Warn("Ficha técnica, " + what + ": " + ex.Message); }
            }
            d.CpuModel = info.CpuName;
            d.RamSlots = info.RamSlots;
            d.IsLaptop = info.IsLaptop;
            Try("Soquete", () => d.CpuSocket = PcInfo.Useful(One("SELECT SocketDesignation FROM Win32_Processor")?.Text("SocketDesignation")));
            Try("Placas de vídeo", () =>
            {
                foreach (var (row, name, bytes) in PcInfo.VideoCards(s.Registry))
                    d.Gpus.Add(new SpecGpu { Name = name, Maker = GpuMaker(row.Text("PNPDeviceID")), MemoryBytes = bytes, Own = PcInfo.IsOwn(name, bytes) });
            });
            Try("Placa-mãe", () =>
            {
                var b = One("SELECT Manufacturer, Product FROM Win32_BaseBoard");
                d.BoardMaker = PcInfo.Short(PcInfo.Useful(b?.Text("Manufacturer")));
                d.BoardModel = PcInfo.Useful(b?.Text("Product"));
            });
            Try("Memória", () => Memory(d));
            Try("Windows", () =>
            {
                d.WindowsName = s.Windows.Name;
                d.WindowsVersion = s.Windows.FullBuild;
            });
            Try("Modo de inicialização", () =>
            {
                try { if (Native.GetFirmwareType(out var type)) d.Uefi = type == 2; }
                catch (EntryPointNotFoundException) { } // Windows 7: sem a função, fica sem resposta
            });
            Try("Secure Boot", () => d.SecureBoot =
                s.Registry.GetInt(Hive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled")
                switch { 1 => true, 0 => false, _ => null });
            // O SpecVersion vem como "2.0, 0, 1.38": só a primeira parte interessa.
            Try("TPM", () => d.TpmVersion = Wmi.Query(@"root\cimv2\Security\MicrosoftTpm", "SELECT SpecVersion FROM Win32_Tpm")
                .FirstOrDefault()?.Text("SpecVersion").Split(',')[0].Trim() ?? "");
            Try("Chave OEM", () => d.OemKey = MsdmKey());
            Try("Windows 11", () =>
            {
                var ram = d.Ram.Sum(m => m.CapacityBytes);
                if (ram == 0) ram = MemoryInfo.Read().Total; // pentes sem Capacity ainda têm o total do Windows
                d.Win11 = Win11Verdict(d.TpmVersion, d.Uefi, d.SecureBoot, ram, d.CpuModel);
            });
            return d;
        }

        private static Dictionary<string, object?>? One(string query) => Wmi.Query(Cim, query).FirstOrDefault();

        private static void Memory(SpecData d)
        {
            var rows = Wmi.Query(Cim, "SELECT Capacity, Speed, ConfiguredClockSpeed, Manufacturer, PartNumber, SerialNumber, SMBIOSMemoryType, DeviceLocator FROM Win32_PhysicalMemory");
            // No Windows 7 as colunas novas não existem e a consulta inteira falha: repete sem elas.
            if (rows.Count == 0) rows = Wmi.Query(Cim, "SELECT Capacity, Speed, Manufacturer, PartNumber, SerialNumber, DeviceLocator FROM Win32_PhysicalMemory");
            foreach (var x in rows)
                d.Ram.Add(new SpecRam
                {
                    Maker = RamMaker(x.Text("Manufacturer")),
                    Part = PcInfo.Useful(x.Text("PartNumber")),
                    Serial = PcInfo.Useful(x.Text("SerialNumber")),
                    Type = PcInfo.DdrWord(x.Num("SMBIOSMemoryType")),
                    Slot = PcInfo.Useful(x.Text("DeviceLocator")),
                    CapacityBytes = x.Num("Capacity") ?? 0,
                    Mhz = (int)(x.Num("ConfiguredClockSpeed") ?? x.Num("Speed") ?? 0)
                });
        }

        /// <summary>Chave OEM gravada na tabela ACPI MSDM da placa-mãe; vazio quando a placa não tem.</summary>
        private static string MsdmKey()
        {
            const uint acpi = 0x41435049; // "ACPI"
            const uint msdm = 0x4D44534D; // "MSDM" como o Windows espera, little-endian
            try
            {
                var size = Native.GetSystemFirmwareTable(acpi, msdm, null, 0);
                if (size == 0 || size > (1 << 16)) return "";
                var table = new byte[size];
                return Native.GetSystemFirmwareTable(acpi, msdm, table, size) == 0 ? "" : OemKeyFrom(table);
            }
            catch (EntryPointNotFoundException) { return ""; } // por folga: a função existe desde o Vista
        }

        // ---------- partes puras, testáveis ----------

        /// <summary>Procura a chave de produto (XXXXX-XXXXX-XXXXX-XXXXX-XXXXX) no texto ASCII da tabela MSDM.</summary>
        internal static string OemKeyFrom(byte[] table)
        {
            if (table.Length == 0) return "";
            var text = Encoding.ASCII.GetString(table);
            var m = Regex.Match(text, @"(?<![0-9A-Z-])[0-9A-Z]{5}(?:-[0-9A-Z]{5}){4}(?![0-9A-Z-])");
            return m.Success ? m.Value : "";
        }

        /// <summary>Quem montou a placa de vídeo, pelo vendor do SUBSYS do PNPDeviceID; fora do mapa fica vazio.</summary>
        internal static string GpuMaker(string pnpDeviceId)
        {
            var m = Regex.Match(pnpDeviceId, @"SUBSYS_[0-9A-F]{4}([0-9A-F]{4})", RegexOptions.IgnoreCase);
            if (!m.Success) return "";
            return m.Groups[1].Value.ToUpperInvariant() switch
            {
                "1043" => "ASUS", "1458" => "Gigabyte", "1462" => "MSI", "3842" => "EVGA",
                "196E" => "PNY", "19DA" => "Zotac", "1569" => "Palit", "7377" => "Colorful",
                "1849" => "ASRock", "148C" => "PowerColor", "1682" => "XFX", "1B4C" => "Galax/KFA2",
                "10DE" => "NVIDIA", "1002" => "AMD", "8086" => "Intel",
                _ => ""
            };
        }

        /// <summary>Alguns SMBIOS trazem o código JEDEC em vez do nome do fabricante do pente.</summary>
        internal static string RamMaker(string manufacturer)
        {
            switch (manufacturer.Trim().ToUpperInvariant())
            {
                case "859B": return "Crucial";
                case "029E": return "Corsair";
                case "04CD": return "G.Skill";
                case "0198": case "198": return "Kingston";
                case "CE00": case "00CE": return "Samsung";
                case "AD00": case "00AD": return "SK Hynix";
                case "2C00": case "002C": return "Micron";
                default: return PcInfo.Useful(manufacturer);
            }
        }

        private static readonly (string Find, string Name)[] DiskMakers =
        {
            ("Samsung", "Samsung"), ("Kingston", "Kingston"), ("Western Digital", "WD"), ("WDC", "WD"), ("WD", "WD"),
            ("Seagate", "Seagate"), ("Crucial", "Crucial"), ("SanDisk", "SanDisk"), ("Intel", "Intel"),
            ("ADATA", "ADATA"), ("Netac", "Netac"), ("Lexar", "Lexar"), ("Toshiba", "Toshiba"),
            ("Hitachi", "Hitachi"), ("HGST", "HGST"), ("KingSpec", "KingSpec"), ("XrayDisk", "XrayDisk")
        };

        /// <summary>Marca do disco pelo modelo; sem marca conhecida, fica a primeira palavra mesmo.</summary>
        internal static string DiskMaker(string model)
        {
            var t = model.Trim();
            foreach (var (find, name) in DiskMakers)
                if (Regex.IsMatch(t, @"(?<![A-Za-z])" + Regex.Escape(find) + @"(?![A-Za-z])", RegexOptions.IgnoreCase)) return name;
            return t.Split(' ')[0];
        }

        /// <summary>
        /// Frase pronta sobre o Windows 11 para a ordem de serviço. O Secure Boot não decide: a Microsoft
        /// pede placa capaz (UEFI), não ele ligado. Sem nenhum dado, fica vazio e a ficha omite a parte.
        /// </summary>
        internal static string Win11Verdict(string tpm, bool? uefi, bool? secureBoot, long ramBytes, string cpuModel)
        {
            if (tpm.Length == 0 && uefi == null && ramBytes <= 0 && cpuModel.Trim().Length == 0) return "";
            if (ramBytes > 0 && ramBytes < 4L << 30) return "Não apto ao Windows 11 (menos de 4 GB de memória)";
            if (tpm.Length == 0) return "Não apto ao Windows 11 (sem TPM 2.0)";
            if (!tpm.StartsWith("2", StringComparison.Ordinal)) return $"Não apto ao Windows 11 (TPM {tpm}, precisa do 2.0)";
            var cpu = CpuAllowed(cpuModel);
            if (cpu == false) return "Não apto ao Windows 11 (processador fora da lista da Microsoft)";
            // Sem resposta do GetFirmwareType só no Windows 7, onde o modo é quase sempre o antigo.
            if (uefi != true) return "Não apto ao Windows 11 (BIOS antiga, sem UEFI)";
            return cpu == null ? "Conferir CPU na lista da Microsoft" : "Apto ao Windows 11";
        }

        /// <summary>true/false quando a heurística reconhece a CPU; nulo quando só a lista oficial diz.</summary>
        private static bool? CpuAllowed(string cpuModel)
        {
            if (Regex.IsMatch(cpuModel, @"\bCore\s+Ultra\b", RegexOptions.IgnoreCase)) return true; // linha de 2023 em diante
            var intel = Regex.Match(cpuModel, @"\bi[3579][- ]?(\d{3,5})(G\d)?", RegexOptions.IgnoreCase);
            if (intel.Success)
            {
                var digits = intel.Groups[1].Value;
                if (digits.Length == 3) return false; // três dígitos é 1ª geração (i7-920)
                // Móveis com sufixo G (i7-1165G7): os dois primeiros dígitos são a geração.
                var gen = intel.Groups[2].Success && digits.Length == 4
                    ? int.Parse(digits.Substring(0, 2), CultureInfo.InvariantCulture)
                    : int.Parse(digits.Substring(0, digits.Length - 3), CultureInfo.InvariantCulture);
                return gen >= 8;
            }
            var ryzen = Regex.Match(cpuModel, @"\bRyzen\s+\d\s+(?:PRO\s+)?(\d{4})", RegexOptions.IgnoreCase);
            if (ryzen.Success) return int.Parse(ryzen.Groups[1].Value, CultureInfo.InvariantCulture) >= 2000;
            return null;
        }

        // ---------- formatação ----------

        /// <summary>O texto da ordem de serviço. Linha de item fixo sem dado sai com "_____" para o técnico completar à mão.</summary>
        public static string Text(SpecData d)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Check List");
            sb.AppendLine();
            sb.AppendLine("X Processador: " + Join(" | ", d.CpuModel, Prefixed("Socket ", d.CpuSocket)).Or("_____"));
            foreach (var g in d.Gpus.Where(g => g.Own))
                sb.AppendLine("X Placa de Vídeo: " + Join(" ", Mark("Marca", g.Maker), Mark("Modelo", g.Name),
                    g.MemoryBytes > 0 ? Fmt.Whole(g.MemoryBytes) : "").Or("_____"));
            foreach (var g in d.Gpus.Where(g => !g.Own))
                sb.AppendLine("X Placa de Vídeo Integrada: " + Mark("Modelo", g.Name).Or("_____"));
            sb.AppendLine("X Placa Mãe: " + Join(" | ",
                Join(" ", Mark("Marca", d.BoardMaker), Mark("Modelo", d.BoardModel)),
                d.RamSlots > 0 ? d.RamSlots + " Slots de memória ram" : "").Or("_____"));
            sb.AppendLine("X Memória RAM: " + string.Join(" + ", d.Ram.Select(RamPiece)).Or("_____"));
            foreach (var disk in d.Disks) sb.AppendLine(DiskLine(disk));
            sb.AppendLine("X Bateria 3V: " + d.CmosBattery.Or("_____") + " (medir com multímetro)");
            sb.AppendLine("X Sistema Operacional: " + Join(" | ", d.WindowsName, Prefixed("Versão ", d.WindowsVersion), Firmware(d)).Or("_____"));
            sb.AppendLine($"X Fonte: (Marca: {d.PsuMaker.Or("_____")}) | (Modelo: {d.PsuModel.Or("_____")}) | " +
                $"{d.PsuWatts.Or("____")}W (etiqueta)" + Prefixed(" | ", Mark("Selo", d.PsuSeal)));
            if (d.BitLockerLine.Length > 0) sb.AppendLine("X BitLocker: " + d.BitLockerLine);
            if (d.BatteryLine.Length > 0) sb.AppendLine("X Bateria: " + d.BatteryLine);
            var extras = Extras(d);
            if (extras.Length > 0) sb.AppendLine("Extras: " + extras);
            return sb.ToString();
        }

        /// <summary>O checklist físico do notebook, em branco: as ondas futuras preenchem os estados.</summary>
        public static string NotebookText(SpecData d)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Notebook");
            sb.AppendLine();
            sb.AppendLine("Tela: _____");
            sb.AppendLine("Câmera: _____");
            sb.AppendLine("Som Alto-falante: _____");
            sb.AppendLine("Som Fone de ouvido P2: _____");
            sb.AppendLine("Som Microfone P2: _____");
            sb.AppendLine("USB: _____");
            sb.AppendLine("Saída de Vídeo VGA: _____");
            sb.AppendLine("Saída de Vídeo HDMI: _____");
            sb.AppendLine("Teclado: _____");
            sb.AppendLine("Touchpad: _____");
            sb.AppendLine("Saída de Cabo de Rede: _____");
            sb.AppendLine("Wi-Fi: _____");
            sb.AppendLine("Bluetooth: _____");
            sb.AppendLine("Bateria: " + d.BatteryLine.Or("_____"));
            sb.AppendLine("Bateria estufada?: _____");
            return sb.ToString();
        }

        /// <summary>Une só as partes com dado, para a linha não ficar com separador sobrando.</summary>
        private static string Join(string separator, params string[] parts) =>
            string.Join(separator, parts.Where(p => p.Length > 0));

        private static string Mark(string label, string value) => value.Length > 0 ? $"({label}: {value})" : "";

        private static string Prefixed(string prefix, string value) => value.Length > 0 ? prefix + value : "";

        private static string RamPiece(SpecRam m) => Join(" ",
            Mark("Marca", m.Maker),
            m.CapacityBytes > 0 ? Fmt.Whole(m.CapacityBytes) : "",
            m.Type,
            m.Mhz > 0 ? m.Mhz + "MHz" : "",
            Prefixed("Serial Number: ", m.Serial));

        /// <summary>A linha do disco no padrão que o técnico copia do HD Sentinel, com o conteúdo entre parênteses.</summary>
        private static string DiskLine(SpecDisk d)
        {
            // Com o %, a Saúde já é a vida restante estimada: o número sai uma vez só, sem pedaço repetido.
            var health =
                d.HealthPct is { } pct ? "Saúde " + pct + "%" + (d.HealthWord.Length > 0 ? $" ({d.HealthWord})" : "") :
                d.HealthWord.Length > 0 ? "Saúde: " + d.HealthWord : "";
            var text = Join(" | ",
                Join(" ", Mark("Marca", d.Maker), Mark("Modelo", d.Model), d.SizeBytes > 0 ? Fmt.Whole(d.SizeBytes) : ""),
                health,
                d.TempC is { } t ? "Temperatura " + t.ToString("0.#", Fmt.Culture) + "°C" : "",
                d.UsedBytes is { } u ? Fmt.Bytes(u) + " Usados" : "",
                d.FreeBytes is { } f ? Fmt.Bytes(f) + " Livres" : "",
                d.Hours is { } h ? "Tempo Ligado: " + (h < 24 ? h + " horas" : $"{h / 24} dias, {h % 24} horas") : "",
                d.WrittenBytes is { } w ? "Gravação na vida toda " + Fmt.Bytes(w) + (d.WrittenApprox ? " (aprox.)" : "") : "",
                d.StartStop is { } ss ? "Inícios/paradas: " + Fmt.Number(ss) : "");
            return "X Armazenamento" + Prefixed(" ", d.Kind) + ": " + (text.Length > 0 ? "(" + text + ")" : "_____");
        }

        private static string Firmware(SpecData d)
        {
            if (d.Uefi == null) return "";
            var boot = d.Uefi == true ? "UEFI" : "Legacy";
            return d.SecureBoot == null ? boot : boot + ", Secure Boot " + (d.SecureBoot == true ? "ligado" : "desligado");
        }

        private static string Extras(SpecData d)
        {
            var parts = new List<string>();
            if (d.TpmVersion.Length > 0) parts.Add("TPM " + d.TpmVersion);
            if (d.Win11.Length > 0) parts.Add(d.Win11);
            // O "não" só sai junto de outro dado: uma ficha sem coleta não ganha a linha por causa de um bool padrão.
            if (d.OemKeyPresent) parts.Add("Chave OEM na placa: sim");
            else if (parts.Count > 0) parts.Add("Chave OEM na placa: não");
            return string.Join(" | ", parts);
        }
    }
}
