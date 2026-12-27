using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    public sealed class HealthItem
    {
        public string Id { get; set; } = "";
        public string Title { get; set; } = "";
        public string Detail { get; set; } = "";
        public string Level { get; set; } = nameof(Services.Level.Unknown);
        public string Icon { get; set; } = "info";
        /// <summary>Texto do botão e página do app que resolve.</summary>
        public string? Action { get; set; }
        public string? Page { get; set; }
        /// <summary>Programa ou tela do Windows, quando a solução fica fora do app.</summary>
        public string? Uri { get; set; }

        public Level Value => (Level)Enum.Parse(typeof(Level), Level);
        internal HealthItem With(Level level, string detail) { Level = level.ToString(); Detail = detail; return this; }
        internal HealthItem Fix(string action, string? page, string? uri = null) { Action = action; Page = page; Uri = uri; return this; }
    }

    public sealed class HealthReport
    {
        public string When { get; set; } = "";
        public List<HealthItem> Items { get; set; } = new();

        public DateTime Date => DateTime.TryParse(When, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d.ToLocalTime() : DateTime.MinValue;
        public int Good => Items.Count(i => i.Value is Level.Ok or Level.Info);
        public int Known => Items.Count(i => i.Value != Level.Unknown);
        public List<HealthItem> Problems => Items.Where(i => i.Value is Level.Attention or Level.Critical).OrderByDescending(i => i.Value).ToList();

        /// <summary>"Tudo em ordem" só quando tudo respondeu.</summary>
        public string Headline
        {
            get
            {
                if (Problems.Count > 0) return $"{Good} de {Known} em ordem";
                var silent = Items.Count - Known;
                return silent == 0 ? "Tudo em ordem" : $"{Good} em ordem, {silent} sem resposta do Windows";
            }
        }

        public static HealthReport? Last() => Json.Load<HealthReport>(AppPaths.LastHealthFile);
    }

    /// <summary>Exame de saúde: cada verificação roda separada, com tempo limite, para uma não travar as outras.</summary>
    public sealed class HealthService
    {
        private readonly IRegistryStore _reg;
        private readonly StartupService _startup;

        public HealthService(IRegistryStore reg, StartupService startup) { _reg = reg; _startup = startup; }

        private sealed class Check
        {
            public string Id = "", Title = "", Icon = "";
            public Func<HealthItem, HealthItem> Run = i => i;
        }

        private List<Check> Checks()
        {
            var list = new List<Check>
            {
                new() { Id = "espaco", Title = "Espaço no disco", Icon = "hard-drives", Run = Space },
                new() { Id = "discos", Title = "Saúde dos discos", Icon = "hard-drive", Run = Disks },
                new() { Id = "temperatura", Title = "Temperatura", Icon = "thermometer", Run = Heat },
                new() { Id = "memoria", Title = "Memória", Icon = "memory", Run = Memory },
                new() { Id = "temporarios", Title = "Arquivos temporários", Icon = "broom", Run = Temp },
                new() { Id = "inicializacao", Title = "Inicialização", Icon = "rocket-launch", Run = Startup },
                new() { Id = "antivirus", Title = "Antivírus", Icon = "shield-check", Run = i => From(i, SecurityService.Antivirus()).Fix("Ver segurança", "seguranca") },
                new() { Id = "firewall", Title = "Firewall", Icon = "fire-simple", Run = i => From(i, SecurityService.Firewall()).Fix("Ver segurança", "seguranca") },
                new() { Id = "atualizacoes", Title = "Windows Update", Icon = "arrows-clockwise", Run = Updates },
                new() { Id = "ligado", Title = "Tempo ligado", Icon = "timer", Run = Uptime },
                new() { Id = "internet", Title = "Internet", Icon = "wifi-high", Run = Internet },
                new() { Id = "dispositivos", Title = "Dispositivos e drivers", Icon = "plug", Run = Devices },
                new() { Id = "travamentos", Title = "Travamentos recentes", Icon = "warning-circle", Run = Crashes }
            };
            if (HasBattery()) list.Add(new Check { Id = "bateria", Title = "Bateria", Icon = "battery-charging", Run = Battery });
            return list;
        }

        public int CheckCount => Checks().Count;

        public async Task<HealthReport> Run(Action<int, HealthItem>? done, CancellationToken ct)
        {
            var checks = Checks();
            var items = new HealthItem[checks.Count];
            await Task.WhenAll(checks.Select(async (c, index) =>
            {
                var item = new HealthItem { Id = c.Id, Title = c.Title, Icon = c.Icon };
                var work = Task.Run(() => c.Run(item), ct);
                try
                {
                    if (await Task.WhenAny(work, Task.Delay(25_000, ct)) != work) item.With(Level.Unknown, "O Windows demorou demais para responder");
                    else item = await work;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { Log.Error("Exame: " + c.Title, ex); item.With(Level.Unknown, "Não deu para verificar"); }
                items[index] = item;
                done?.Invoke(index, item);
            }));
            var report = new HealthReport { When = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture), Items = items.ToList() };
            try { Json.Save(AppPaths.LastHealthFile, report); } catch (Exception ex) { Log.Error("Gravar exame", ex); }
            Log.Info($"Exame de saúde: {report.Good} de {report.Known} em ordem");
            return report;
        }

        private static HealthItem From(HealthItem i, SecurityItem s) => i.With(s.Level, s.Detail);

        private static HealthItem Space(HealthItem i)
        {
            var v = DiskInfo.System();
            if (v == null || v.Total == 0) return i.With(Level.Unknown, "Não deu para ler o disco");
            var text = $"{Fmt.Bytes(v.Free)} livres de {Fmt.Bytes(v.Total)}";
            if (v.Room == DiskRoom.Full) return i.With(Level.Critical, text + ". O Windows precisa de folga para atualizar e funcionar bem.").Fix("Liberar espaço", "limpeza");
            if (v.Room == DiskRoom.Tight) return i.With(Level.Attention, text).Fix("Liberar espaço", "limpeza");
            return i.With(Level.Ok, text).Fix("Ver discos", "armazenamento");
        }

        private static HealthItem Disks(HealthItem i)
        {
            var disks = DiskInfo.Physical();
            if (disks.Count == 0) return i.With(Level.Unknown, "O Windows não informou o estado dos discos");
            var bad = disks.Where(d => d.Health is 1 or 2).ToList();
            if (bad.Count > 0) return i.With(bad.Any(d => d.Health == 2) ? Level.Critical : Level.Attention,
                $"{string.Join(", ", bad.Select(d => d.Name))}: o disco avisou que pode falhar. Faça uma cópia dos seus arquivos.").Fix("Ver discos", "armazenamento");
            if (disks.All(d => d.Health == null)) return i.With(Level.Unknown, "O Windows não informou o estado dos discos");
            var worn = disks.FirstOrDefault(d => d.WearPercent >= 80);
            if (worn != null) return i.With(Level.Attention, $"{worn.Name} já usou {worn.WearPercent}% da vida útil prevista").Fix("Ver discos", "armazenamento");
            return i.With(Level.Ok, disks.Count == 1 ? $"{disks[0].Name} está saudável" : $"{disks.Count} discos saudáveis").Fix("Ver discos", "armazenamento");
        }

        private static HealthItem Memory(HealthItem i)
        {
            var m = MemoryInfo.Read();
            var text = $"{Fmt.Bytes(m.Used)} de {Fmt.Bytes(m.Total)} em uso ({Fmt.Percent(m.UsedFraction)})";
            i.Fix("Ver processos", "processos");
            return m.UsedFraction > 0.92 ? i.With(Level.Critical, text) : m.UsedFraction > 0.82 ? i.With(Level.Attention, text) : i.With(Level.Ok, text);
        }

        private static HealthItem Temp(HealthItem i)
        {
            long total = 0;
            foreach (var t in CleanCatalog.Build().Where(t => t.Id == CleanCatalog.UserTemp || (t.Id == CleanCatalog.WindowsTemp && Elevation.IsAdmin)))
            {
                Cleaner.Scan(t, CancellationToken.None);
                total += t.Bytes;
            }
            i.Fix("Limpar", "limpeza");
            return i.With(total > 1L << 30 ? Level.Attention : Level.Ok, total < 1 << 20 ? "Nada para limpar" : Fmt.Bytes(total) + " podem ser apagados");
        }

        private HealthItem Startup(HealthItem i)
        {
            var on = _startup.Apps().Where(a => a.Enabled).ToList();
            var broken = on.Count(a => a.Broken);
            i.Fix("Ver itens", "inicializacao");
            var text = on.Count == 0 ? "Nenhum app abre junto com o Windows" : Fmt.Count(on.Count, "app abre", "apps abrem") + " junto com o Windows";
            if (broken > 0) return i.With(Level.Attention, text + $"; {Fmt.Count(broken, "aponta", "apontam")} para um programa que não existe mais");
            return i.With(on.Count > 10 ? Level.Attention : Level.Ok, text);
        }

        private static HealthItem Updates(HealthItem i)
        {
            i.Fix("Ver atualizações", "atualizacoes");
            var s = WindowsUpdateService.Status().GetAwaiter().GetResult();
            if (s.RebootRequired) return i.With(Level.Attention, "Há uma atualização esperando o PC reiniciar");
            if (!s.Known) return i.With(Level.Unknown, "O Windows Update não respondeu");
            var last = s.LastInstall ?? s.LastSearch;
            if (last == null) return i.With(Level.Attention, "O Windows ainda não procurou atualizações");
            var days = (DateTime.Now - last.Value).TotalDays;
            return i.With(days > 40 ? Level.Attention : Level.Ok, "Última atualização instalada " + Fmt.Age(last.Value));
        }

        private static HealthItem Uptime(HealthItem i)
        {
            // O contador não zera com a Inicialização rápida: desligar o PC não é o mesmo que reiniciar.
            var up = TimeSpan.FromMilliseconds(TickCount());
            var text = "Ligado há " + Fmt.Duration(up);
            return up.TotalDays > 7 ? i.With(Level.Attention, text + " sem reiniciar. Reiniciar libera memória e termina atualizações.") : i.With(Level.Ok, text);
        }

        private static double TickCount() => Native.GetTickCount64();

        private static HealthItem Internet(HealthItem i)
        {
            i.Fix("Testar rede", "rede");
            if (!NetworkInterface.GetIsNetworkAvailable()) return i.With(Level.Attention, "Sem rede conectada");
            try
            {
                using var c = new System.Net.Sockets.TcpClient();
                var ok = c.ConnectAsync("1.1.1.1", 443).Wait(4000);
                return ok ? i.With(Level.Ok, "Conectada") : i.With(Level.Attention, "Sem saída para a internet");
            }
            catch (AggregateException) { return i.With(Level.Attention, "Sem saída para a internet"); }
        }

        private static HealthItem Heat(HealthItem i)
        {
            i.Fix("Ver temperaturas", "temperatura");
            var all = AppServices.Current.Heat.Once().GetAwaiter().GetResult();
            var read = all.Where(r => r.Now != null).ToList();
            if (read.Count == 0) return i.With(Level.Unknown, "Nenhuma peça informou a temperatura");
            var hot = read.Where(r => r.Level is Level.Attention or Level.Critical).OrderByDescending(r => r.Level).ToList();
            if (hot.Count > 0) return i.With(hot[0].Level, string.Join(", ", hot.Select(r => $"{r.Title} {(r.Level == Level.Critical ? "quente demais" : "quente")}: {HeatReading.Text(r.Now!.Value)}")) + ". Confira a ventoinha e a poeira.");
            return i.With(Level.Ok, HeatMonitor.Line(read, 5));
        }

        private static HealthItem Devices(HealthItem i)
        {
            i.Fix("Ver drivers", "drivers");
            // 22 = desativado de propósito; 45 = não conectado agora.
            var bad = Wmi.Query(@"root\cimv2", "SELECT Name, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0", out var answered)
                .Where(d => d.Num("ConfigManagerErrorCode") is not (22 or 45)).Select(d => d.Text("Name").Or("Dispositivo desconhecido")).Distinct().ToList();
            if (!answered) return i.With(Level.Unknown, "O Windows não informou o estado dos dispositivos");
            if (bad.Count == 0)
            {
                // Desatualizado não é defeito: informa, sem alarme.
                var last = DriverCheck.LastResult(AppPaths.DriversFile);
                return last is { Outdated: > 0 } d ? i.With(Level.Info, $"Nenhum com erro. {Fmt.Count(d.Outdated, "driver tem", "drivers têm")} versão mais nova") : i.With(Level.Ok, "Nenhum dispositivo com erro");
            }
            return i.With(Level.Attention, Fmt.Count(bad.Count, "dispositivo", "dispositivos") + " com problema: " + string.Join(", ", bad.Take(3)) + (bad.Count > 3 ? "..." : ""));
        }

        private static HealthItem Crashes(HealthItem i)
        {
            i.Fix("Ver histórico", null, "perfmon.exe|/rel");
            // 41: o PC desligou sem encerrar. 1001 de BugCheck: tela azul. 7 dias em milissegundos.
            const string filter = "*[System[(Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41 or Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] and EventID=1001) and TimeCreated[timediff(@SystemTime) <= 604800000]]]";
            int blue = 0, power = 0;
            try
            {
                using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, filter));
                for (var e = reader.ReadEvent(); e != null && blue + power < 100; e = reader.ReadEvent())
                    using (e) { if (e.Id == 1001) blue++; else power++; }
            }
            catch (EventLogException ex) { Log.Warn("Eventos: " + ex.Message); return i.With(Level.Unknown, "Não deu para ler os eventos do Windows"); }
            if (blue + power == 0) return i.With(Level.Ok, "Nenhum nos últimos 7 dias");
            var parts = new List<string>();
            if (blue > 0) parts.Add(Fmt.Count(blue, "tela azul", "telas azuis"));
            if (power > blue) parts.Add(Fmt.Count(power - blue, "desligamento inesperado", "desligamentos inesperados"));
            return i.With(blue > 0 ? Level.Critical : Level.Attention, string.Join(" e ", parts) + " nos últimos 7 dias");
        }

        private static bool HasBattery()
        {
            try { return (System.Windows.Forms.SystemInformation.PowerStatus.BatteryChargeStatus & System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) == 0
                         && System.Windows.Forms.SystemInformation.PowerStatus.BatteryChargeStatus != System.Windows.Forms.BatteryChargeStatus.Unknown; }
            catch { return false; }
        }

        private static HealthItem Battery(HealthItem i)
        {
            i.Fix("Energia", null, "ms-settings:batterysaver");
            var design = Wmi.Query(@"root\wmi", "SELECT DesignedCapacity FROM BatteryStaticData").FirstOrDefault()?.Num("DesignedCapacity");
            var full = Wmi.Query(@"root\wmi", "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity").FirstOrDefault()?.Num("FullChargedCapacity");
            if (design is not > 0 || full is not > 0) return i.With(Level.Ok, "Presente");
            var health = Math.Min(1, (double)full.Value / design.Value);
            var text = $"Ainda guarda {Fmt.Percent(health)} da carga de quando era nova";
            return i.With(health < 0.5 ? Level.Attention : Level.Ok, text);
        }
    }
}
