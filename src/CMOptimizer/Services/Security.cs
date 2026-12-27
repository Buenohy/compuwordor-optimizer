using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>Info: opcional, a escolha é da pessoa e não conta como problema.</summary>
    public enum Level { Ok, Info, Attention, Critical, Unknown }

    public sealed class SecurityItem
    {
        public string Id { get; internal set; } = "";
        public string Title { get; internal set; } = "";
        public string Detail { get; internal set; } = "";
        public Level Level { get; internal set; }
        /// <summary>Tela do Windows onde isso é resolvido.</summary>
        public string? Uri { get; internal set; }
        public string Icon { get; internal set; } = "shield-check";
        public string Action { get; internal set; } = "Abrir";
    }

    /// <summary>
    /// Mostra o estado da proteção do Windows. O app só liga proteções; desligar qualquer uma
    /// delas fica para as telas do próprio Windows.
    /// </summary>
    public static class SecurityService
    {
        public static List<SecurityItem> Read(IRegistryStore reg)
        {
            if (Samples.Security != null) return Samples.Security();
            var win = WindowsVersion.Current;
            var list = new List<SecurityItem>();
            if (!win.Is10) list.Add(EndOfSupport(win));
            list.Add(Antivirus());
            list.Add(Firewall());
            list.Add(Uac(reg));
            if (win.Is8) { list.Add(SmartScreen(reg)); list.Add(SecureBoot(reg)); }
            if (win.Is10) list.Add(MemoryIntegrity());
            list.Add(Encryption());
            list.Add(RemoteDesktop(reg));
            return list;
        }

        /// <summary>Um Windows que não recebe mais correções é o maior risco do PC, e nenhum ajuste resolve.</summary>
        internal static SecurityItem EndOfSupport(WindowsVersion win) => new()
        {
            Id = "suporte-windows", Title = "Correções de segurança", Uri = "https://support.microsoft.com/pt-br/windows", Icon = "windows-logo", Level = Level.Critical,
            Detail = "A Microsoft não corrige mais as falhas do " + (win.Is8 ? "Windows 8" : "Windows 7") + ". Planeje a troca por um Windows mais novo", Action = "Ver opções"
        };

        internal static SecurityItem Antivirus()
        {
            var item = new SecurityItem { Id = "antivirus", Title = "Antivírus", Uri = "windowsdefender://threat", Icon = "bug" };
            var products = Wmi.Query(@"root\SecurityCenter2", "SELECT displayName, productState FROM AntivirusProduct", out var answered)
                .Select(p => (Name: p.Text("displayName"), State: (int)(p.Num("productState") ?? 0))).ToList();
            // productState: o segundo byte diz se está ligado (0x10) e o último se as definições estão vencidas (0x10).
            var active = products.FirstOrDefault(p => ((p.State >> 8) & 0xF0) == 0x10);
            if (active.Name != null)
            {
                bool old = (active.State & 0x10) != 0;
                item.Level = old ? Level.Attention : Level.Ok;
                item.Detail = old ? $"{active.Name} ligado, mas com definições vencidas" : $"{active.Name} ligado e atualizado";
                if (active.Name.Has("Defender") && Defender() is { } d)
                {
                    if (d.SignatureAgeDays is > 3 and < 10000) { item.Level = Level.Attention; item.Detail = $"Definições de vírus de {d.SignatureAgeDays} dias atrás"; }
                    else if (d.QuickScan is { } q) item.Detail += $". Última verificação rápida: {Fmt.When(q)}";
                }
                return item;
            }
            if (Defender() is { } def)
            {
                item.Level = def.RealTime == true ? Level.Ok : def.RealTime == false ? Level.Critical : Level.Unknown;
                item.Detail = def.RealTime == true ? "Microsoft Defender ligado" : "Proteção em tempo real desligada";
                return item;
            }
            // O Windows 7 não traz antivírus: lista vazia quer dizer que não há nenhum.
            bool none = products.Count == 0 && answered && !WindowsVersion.Current.Is8;
            item.Level = products.Count == 0 && !none ? Level.Unknown : Level.Critical;
            item.Detail = none ? "Nenhum antivírus instalado" : products.Count == 0 ? "O Windows não informou o estado do antivírus" : "Nenhum antivírus ligado";
            return item;
        }

        public sealed class DefenderState
        {
            public bool? RealTime { get; internal set; }
            public long? SignatureAgeDays { get; internal set; }
            public DateTime? QuickScan { get; internal set; }
        }

        public static DefenderState? Defender()
        {
            var row = Wmi.Query(@"root\Microsoft\Windows\Defender", "SELECT RealTimeProtectionEnabled, AntivirusSignatureAge, QuickScanEndTime FROM MSFT_MpComputerStatus").FirstOrDefault();
            if (row == null) return null;
            DateTime? scan = null;
            var raw = row.Text("QuickScanEndTime");
            if (raw.Length > 14) try { scan = System.Management.ManagementDateTimeConverter.ToDateTime(raw); } catch { }
            if (scan?.Year < 2000) scan = null; // nunca verificou
            return new DefenderState { RealTime = row.Bool("RealTimeProtectionEnabled"), SignatureAgeDays = row.Num("AntivirusSignatureAge"), QuickScan = scan };
        }

        internal static SecurityItem Firewall()
        {
            var item = new SecurityItem { Id = "firewall", Title = "Firewall", Uri = "windowsdefender://network", Icon = "fire-simple" };
            var off = FirewallOff();
            if (off == null) { item.Level = Level.Unknown; item.Detail = "O Windows não informou o estado do firewall"; return item; }
            if (off.Count == 0) { item.Level = Level.Ok; item.Detail = "Ligado em todos os tipos de rede"; return item; }
            // Antivírus com firewall próprio desliga o do Windows e assume o lugar dele.
            var other = Wmi.Query(@"root\SecurityCenter2", "SELECT displayName, productState FROM FirewallProduct")
                .FirstOrDefault(p => (((p.Num("productState") ?? 0) >> 8) & 0xF0) == 0x10);
            if (other != null) { item.Level = Level.Ok; item.Detail = other.Text("displayName") + " está no lugar do firewall do Windows"; return item; }
            item.Level = off.Count == 3 ? Level.Critical : Level.Attention;
            item.Detail = off.Count == 3 ? "Desligado" : "Desligado em: " + string.Join(", ", off);
            item.Action = "Ligar";
            return item;
        }

        /// <summary>Tipos de rede em que o firewall está desligado, ou nulo se não deu para saber.</summary>
        private static List<string>? FirewallOff()
        {
            var kinds = new[] { (Id: 1, Key: "DomainProfile", Name: "domínio"), (Id: 2, Key: "StandardProfile", Name: "rede particular"), (Id: 4, Key: "PublicProfile", Name: "rede pública") };
            try
            {
                var type = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
                if (type != null)
                {
                    var fw = Activator.CreateInstance(type);
                    try
                    {
                        return kinds.Where(k => !(bool)type.InvokeMember("FirewallEnabled", System.Reflection.BindingFlags.GetProperty, null, fw, new object[] { k.Id })).Select(k => k.Name).ToList();
                    }
                    finally { Marshal.FinalReleaseComObject(fw); }
                }
            }
            catch (Exception ex) { Log.Warn("Firewall: " + ex.GetBaseException().Message); }
            // Reserva: o mesmo estado, lido do Registro.
            const string root = @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\";
            var read = kinds.Select(k => (k.Name, On: WindowsRegistry.Instance.GetInt(Hive.LocalMachine, root + k.Key, "EnableFirewall"))).ToList();
            return read.Any(p => p.On == null) ? null : read.Where(p => p.On == 0).Select(p => p.Name).ToList();
        }

        public static async Task TurnOnFirewall()
        {
            var r = await Runner.Run(Path.Combine(Runner.System32, "netsh.exe"), "advfirewall set allprofiles state on", timeoutMs: 30000);
            if (!r.Ok) throw new InvalidOperationException("O Windows recusou ligar o firewall: " + (r.Output + r.Error).Trim());
        }

        internal static SecurityItem Uac(IRegistryStore reg)
        {
            const string key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";
            var on = reg.GetInt(Hive.LocalMachine, key, "EnableLUA") ?? 1;
            var prompt = reg.GetInt(Hive.LocalMachine, key, "ConsentPromptBehaviorAdmin") ?? 5;
            var item = new SecurityItem { Id = "uac", Title = "Aviso de administrador (UAC)", Uri = "UserAccountControlSettings.exe", Icon = "user" };
            if (on == 0) { item.Level = Level.Critical; item.Detail = "Desligado: qualquer programa pode mudar o sistema sem avisar"; }
            else if (prompt == 0) { item.Level = Level.Attention; item.Detail = "Ligado, mas nunca avisa"; }
            else { item.Level = Level.Ok; item.Detail = "O Windows pergunta antes de um programa mudar o sistema"; }
            return item;
        }

        internal static SecurityItem SmartScreen(IRegistryStore reg)
        {
            var v = reg.GetText(Hive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer", "SmartScreenEnabled");
            var policy = reg.GetInt(Hive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System", "EnableSmartScreen");
            bool off = v.Same("Off") || policy == 0;
            return new SecurityItem
            {
                Id = "smartscreen", Title = "SmartScreen", Uri = "windowsdefender://appbrowser", Icon = "download-simple",
                Level = off ? Level.Attention : Level.Ok,
                Detail = off ? "Desligado: downloads perigosos abrem sem aviso" : "Confere programas baixados antes de abrir"
            };
        }

        internal static SecurityItem SecureBoot(IRegistryStore reg)
        {
            var v = reg.GetInt(Hive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled");
            return new SecurityItem
            {
                Id = "secureboot", Title = "Inicialização segura", Uri = "windowsdefender://devicesecurity", Icon = "power",
                Level = v == 1 ? Level.Ok : v == 0 ? Level.Info : Level.Unknown,
                Detail = v == 1 ? "Ligada" : v == 0 ? "Desligada. Dá para ligar na BIOS (UEFI) da placa-mãe" : "Este PC não informa"
            };
        }

        internal static SecurityItem MemoryIntegrity()
        {
            var row = Wmi.Query(@"root\Microsoft\Windows\DeviceGuard", "SELECT SecurityServicesRunning FROM Win32_DeviceGuard").FirstOrDefault();
            var item = new SecurityItem { Id = "hvci", Title = "Integridade da memória", Uri = "windowsdefender://coreisolation", Icon = "memory" };
            bool? on = row != null && row.TryGetValue("SecurityServicesRunning", out var v) && v is Array a ? a.Cast<object>().Any(x => Convert.ToInt32(x) == 2) : null;
            // Sem administrador o Windows pode negar a consulta; o Registro guarda a escolha.
            on ??= WindowsRegistry.Instance.GetInt(Hive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled") is { } e ? e == 1 : null;
            if (on == null) { item.Level = Level.Unknown; item.Detail = "Este PC não informa"; return item; }
            // Desligada não é alarme: alguns jogos e drivers antigos pedem isso e a escolha é da pessoa.
            item.Level = on == true ? Level.Ok : Level.Info;
            item.Detail = on == true ? "Ligada: drivers são conferidos antes de rodar" : "Desligada. Protege contra drivers maliciosos, com pequeno custo em jogos";
            return item;
        }

        internal static SecurityItem Encryption()
        {
            var item = new SecurityItem { Id = "bitlocker", Title = "Criptografia do disco", Uri = "ms-settings:deviceencryption", Icon = "lock" };
            int? state = null;
            try { state = Sta.Run(BitLockerState).GetAwaiter().GetResult(); }
            catch (Exception ex) { Log.Warn("BitLocker: " + ex.GetBaseException().Message); }
            // 1 ligada, 3 criptografando, 5 suspensa, 6 bloqueada, 8 pronta mas sem a chave salva na conta
            item.Level = state == null ? Level.Unknown : state is 1 or 3 or 6 ? Level.Ok : Level.Info;
            item.Detail = state switch
            {
                null => "Não disponível neste Windows",
                1 or 6 => "Ligada no disco do Windows",
                3 => "O Windows está criptografando o disco",
                5 => "Ligada, mas suspensa: volta ao reiniciar ou pela tela do Windows",
                8 => "Falta entrar com uma conta Microsoft para o Windows ativar",
                _ => "Desligada. Se o PC for roubado, dá para ler seus arquivos"
            };
            return item;
        }

        /// <summary>A própria pasta do disco sabe o estado do BitLocker, sem precisar de administrador.</summary>
        private static int? BitLockerState()
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type == null) return null;
            dynamic shell = Activator.CreateInstance(type);
            try
            {
                var root = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
                object? v = shell.NameSpace(root)?.Self?.ExtendedProperty("System.Volume.BitLockerProtection");
                return v == null ? null : Convert.ToInt32(v);
            }
            finally { Marshal.FinalReleaseComObject(shell); }
        }

        internal static SecurityItem RemoteDesktop(IRegistryStore reg)
        {
            var deny = reg.GetInt(Hive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Terminal Server", "fDenyTSConnections") ?? 1;
            return new SecurityItem
            {
                Id = "rdp", Title = "Área de trabalho remota", Uri = "ms-settings:remotedesktop", Icon = "monitor",
                Level = deny == 0 ? Level.Info : Level.Ok,
                Detail = deny == 0 ? "Ligada: outros PCs podem entrar neste. Desligue se você não usa" : "Desligada"
            };
        }

        // ---------- Microsoft Defender ----------

        public static string? DefenderTool()
        {
            var platform = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Windows Defender\Platform");
            try
            {
                var newest = Directory.Exists(platform)
                    ? new DirectoryInfo(platform).GetDirectories().OrderByDescending(d => d.LastWriteTimeUtc).Select(d => Path.Combine(d.FullName, "MpCmdRun.exe")).FirstOrDefault(File.Exists)
                    : null;
                if (newest != null) return newest;
            }
            catch { }
            // No Windows 7, o antivírus gratuito da Microsoft era o Security Essentials.
            return new[] { @"Microsoft Security Client\MpCmdRun.exe", @"Windows Defender\MpCmdRun.exe" }
                .Select(p => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), p)).FirstOrDefault(File.Exists);
        }

        /// <summary>Verificação rápida (1) ou completa (2). Código 0: nada encontrado; 2: ameaça encontrada.</summary>
        public static Task<RunResult> Scan(int type, CancellationToken ct) =>
            Runner.Run(DefenderTool() ?? throw new FileNotFoundException("O Microsoft Defender não está neste PC."), $"-Scan -ScanType {type}", null, ct);

        public static Task<RunResult> UpdateSignatures(CancellationToken ct) =>
            Runner.Run(DefenderTool() ?? throw new FileNotFoundException("O Microsoft Defender não está neste PC."), "-SignatureUpdate", null, ct);
    }
}
