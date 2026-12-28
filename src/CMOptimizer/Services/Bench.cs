using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>Um disco físico que a corrida vai examinar.</summary>
    internal sealed class BenchDrive
    {
        public int Number { get; set; }
        public string Model { get; set; } = "";
        public string Serial { get; set; } = "";
        public string Kind { get; set; } = "Disco";
        public long Size { get; set; }
    }

    /// <summary>Como terminou o estresse da placa de vídeo.</summary>
    internal sealed class GpuStressResult
    {
        public bool Ran { get; set; }
        /// <summary>Erros de memória que o memtest_vulkan acusou; nulo quando o teste não rodou.</summary>
        public int? Errors { get; set; }
    }

    /// <summary>Durações e limites de uma corrida. Os padrões são o protocolo completo da arquitetura (§4).</summary>
    internal sealed class BenchRunOptions
    {
        public TimeSpan Idle { get; set; } = TimeSpan.FromMinutes(2);
        public TimeSpan CpuTime { get; set; } = TimeSpan.FromMinutes(10);
        public TimeSpan Cooldown { get; set; } = TimeSpan.FromMinutes(2);
        public TimeSpan GpuTime { get; set; } = TimeSpan.FromMinutes(5);
        /// <summary>Acima disso o estresse aborta sozinho; a faixa de atenção do veredito fica abaixo, em BenchLimits.</summary>
        public float CpuAbortTemp { get; set; } = 97f;
        /// <summary>Varre o disco inteiro em vez de começo + fim + faixas sorteadas.</summary>
        public bool FullSurface { get; set; }
        public bool SelfTest { get; set; } = true;
        public TimeSpan SelfTestLimit { get; set; } = TimeSpan.FromMinutes(6);
        public TimeSpan SelfTestPoll { get; set; } = TimeSpan.FromSeconds(20);
        /// <summary>DISM completo + SFC; falso = só o DISM rápido.</summary>
        public bool DeepWindowsCheck { get; set; } = true;
        public long WriteBytes { get; set; } = 512L << 20;
        public int SampleMs { get; set; } = 1000;

        /// <summary>Corrida rápida para ensaio: segundos em vez de minutos, sem self-test e só o DISM rápido.</summary>
        public static BenchRunOptions Fast() => new BenchRunOptions
        {
            Idle = TimeSpan.FromSeconds(15),
            CpuTime = TimeSpan.FromSeconds(60),
            Cooldown = TimeSpan.FromSeconds(15),
            GpuTime = TimeSpan.FromSeconds(30),
            SelfTest = false,
            DeepWindowsCheck = false,
            WriteBytes = 128L << 20
        };
    }

    /// <summary>
    /// As leituras e cargas de verdade da corrida, trocáveis uma a uma nos testes (o mesmo jeito do
    /// FsSession). <see cref="Real"/> liga tudo aos serviços do app e às ferramentas do kit.
    /// </summary>
    internal sealed class BenchProbe
    {
        public Func<BenchComputer> Identity = () => new BenchComputer { Name = Environment.MachineName };
        public Func<string> CpuName = () => "";
        public Func<string> GpuName = () => "";
        public Func<double?> CpuTemp = () => null;
        public Func<double?> GpuTemp = () => null;
        public Func<int, double?> DiskTemp = _ => null;
        /// <summary>% do clock base agora (passa de 100 com turbo); nulo sem contador.</summary>
        public Func<double?> CpuClockPct = () => null;
        public Func<List<BenchDrive>> Drives = () => new List<BenchDrive>();
        public Func<int, IBlockDevice> OpenDisk = DiskSurface.OpenPhysical;
        public Func<int, CancellationToken, Task<SmartData?>> ReadSmart = (_, _) => Task.FromResult<SmartData?>(null);
        public Func<int, CancellationToken, Task<bool>> StartSelfTest = (_, _) => Task.FromResult(false);
        public Func<int, CancellationToken, Task> AbortSelfTest = (_, _) => Task.CompletedTask;
        /// <summary>(bytes, disco) para MB/s por arquivo temporário num volume do disco; nulo sem volume com folga.</summary>
        public Func<long, int, CancellationToken, double?> WriteSpeed = (_, _, _) => null;
        public Func<TimeSpan, Func<float?>?, float, Action<double, float?>?, CancellationToken, Task<StressResult>> CpuLoad = CpuStress.Run;
        public Func<TimeSpan, Action<double>?, CancellationToken, Task<GpuStressResult>> GpuLoad = (_, _, _) => Task.FromResult(new GpuStressResult());
        public Func<DateTime, int> WheaSince = _ => 0;
        public Func<int> BlueScreens7d = () => 0;
        public Func<double?> BatteryWearPct = () => null;
        /// <summary>(verificação profunda, começo da corrida) para os resultados frescos de DISM e SFC.</summary>
        public Func<bool, DateTime, CancellationToken, Task<(CheckOutcome? Dism, CheckOutcome? Sfc)>> WindowsChecks =
            (_, _, _) => Task.FromResult<(CheckOutcome?, CheckOutcome?)>((null, null));

        // Uma consulta PDH só para o app inteiro: corrida roda uma por vez.
        private static readonly ClockMeter Meter = new ClockMeter();

        public static BenchProbe Real(AppServices s, BenchContext ctx)
        {
            var p = new BenchProbe();
            if (SmartCtl.Locate(ctx.ToolsFolder) is { } smart)
            {
                p.ReadSmart = (n, ct) => smart.Read(n, ct);
                p.StartSelfTest = (n, ct) => smart.StartShortTest(n, ct);
                p.AbortSelfTest = (n, ct) => smart.Abort(n, ct);
            }
            else Log.Info("Bancada: smartctl não está no kit; a corrida segue sem SMART nem self-test.");
            if (BenchTools.Find(ctx.ToolsFolder, "memtest_vulkan.exe") is { } memtest)
                p.GpuLoad = (time, progress, ct) => MemtestVulkan(memtest, time, progress, ct);
            else Log.Info("Bancada: memtest_vulkan não está no kit; a placa de vídeo fica sem estresse.");

            p.Identity = () => ReadIdentity(s);
            p.CpuName = () => PcInfo.Read(s).CpuName;
            p.GpuName = () => PcInfo.Read(s).GpuName;
            p.CpuTemp = () => s.Heat.Items.Where(r => r.Kind == HeatKind.Cpu).Select(r => r.Now).Max();
            p.GpuTemp = () => s.Heat.Items.Where(r => r.Kind == HeatKind.Gpu).Select(r => r.Now).Max();
            p.DiskTemp = n => s.Heat.Items.Where(r => r.Key == "disco" + n).Select(r => r.Now).Max();
            p.CpuClockPct = Meter.Read;
            // O disco do kit é descoberto na hora (consulta WMI): a corrida roda fora da thread da tela.
            p.Drives = () => RealDrives(KitDisk(ctx.Folder));
            p.WriteSpeed = MeasureWrite;
            p.WheaSince = since => CountSystemEvents("Microsoft-Windows-WHEA-Logger", null, DateTime.Now - since);
            p.BlueScreens7d = () => CountSystemEvents("Microsoft-Windows-WER-SystemErrorReporting", 1001, TimeSpan.FromDays(7));
            p.BatteryWearPct = ReadBatteryWear;
            p.WindowsChecks = (deep, start, ct) => RunWindowsChecks(s, deep, start, ct);
            return p;
        }

        // ---------- as implementações de verdade ----------

        // A identidade (série + UUID filtrados) é uma só no app, a mesma que a aba do agente usa para casar.
        internal static BenchComputer ReadIdentity(AppServices s) => new BenchComputer
        {
            Serial = BenchMachine.Serial(),
            Uuid = BenchMachine.Uuid(),
            Name = BenchMachine.Hostname,
            Windows = $"{s.Windows.Name} (compilação {s.Windows.FullBuild})"
        };

        /// <summary>O número do disco do kit, só quando ele é removível: é o único que a corrida não examina.</summary>
        internal static int? KitDisk(string folder)
        {
            try
            {
                var root = Path.GetPathRoot(Path.GetFullPath(folder));
                if (root == null || new DriveInfo(root).DriveType != DriveType.Removable) return null;
                return (int?)Wmi.Query(@"root\Microsoft\Windows\Storage",
                    $"SELECT DiskNumber FROM MSFT_Partition WHERE DriveLetter = '{root[0]}'").FirstOrDefault()?.Num("DiskNumber");
            }
            catch (Exception ex) when (ex is IOException or ArgumentException) { return null; }
        }

        private static List<BenchDrive> RealDrives(int? skip)
        {
            var list = new List<BenchDrive>();
            var rows = Wmi.Query(@"root\Microsoft\Windows\Storage", "SELECT DeviceId, FriendlyName, SerialNumber, MediaType, BusType, Size FROM MSFT_PhysicalDisk", out var answered);
            foreach (var d in rows)
            {
                if (!int.TryParse(d.Text("DeviceId"), out var n) || n == skip) continue;
                var bus = d.Num("BusType");
                if (bus is 9 or 14 or 15 or 16) continue; // iSCSI e discos virtuais: não são a mídia deste PC
                list.Add(new BenchDrive
                {
                    Number = n,
                    Model = d.Text("FriendlyName"),
                    Serial = d.Text("SerialNumber"),
                    Kind = bus == 17 ? "NVMe" : d.Num("MediaType") switch { 3 => "HD", 4 => "SSD", _ => bus == 7 ? "USB" : "Disco" },
                    Size = d.Num("Size") ?? 0
                });
            }
            // Lista vazia com a consulta respondida é verdade (só havia o kit): o reserva é para quando ela não existe.
            if (answered) return list.OrderBy(x => x.Number).ToList();
            // Windows 7: a consulta de armazenamento moderna não existe.
            foreach (var d in Wmi.Query(@"root\cimv2", "SELECT Index, Model, SerialNumber, InterfaceType, Size FROM Win32_DiskDrive"))
            {
                int n = (int)(d.Num("Index") ?? -1);
                if (n < 0 || n == skip) continue;
                list.Add(new BenchDrive
                {
                    Number = n, Model = d.Text("Model"), Serial = d.Text("SerialNumber"),
                    Kind = d.Text("InterfaceType").Same("USB") ? "USB" : "Disco", Size = d.Num("Size") ?? 0
                });
            }
            return list.OrderBy(x => x.Number).ToList();
        }

        /// <summary>
        /// Escreve um arquivo temporário num volume do disco e mede o ritmo. WriteThrough para medir o
        /// disco e não o cache; o conteúdo é pseudoaleatório para SSD que comprime não inflar o número.
        /// </summary>
        internal static double? MeasureWrite(long bytes, int disk, CancellationToken ct)
        {
            string? root = null;
            foreach (var part in Wmi.Query(@"root\Microsoft\Windows\Storage", $"SELECT DriveLetter FROM MSFT_Partition WHERE DiskNumber = {disk}"))
            {
                var letter = part.Text("DriveLetter").TrimEnd('\0');
                if (letter.Length == 0 || !char.IsLetter(letter[0])) continue;
                try
                {
                    var di = new DriveInfo(letter);
                    if (di.IsReady && di.TotalFreeSpace > bytes + (2L << 30)) { root = di.RootDirectory.FullName; break; }
                }
                catch (Exception ex) when (ex is IOException or ArgumentException) { }
            }
            if (root == null) return null;

            var file = Path.Combine(root, "cmo-bancada-escrita.tmp");
            var buffer = new byte[4 << 20];
            new Random(42).NextBytes(buffer);
            try
            {
                var clock = Stopwatch.StartNew();
                long written = 0;
                using (var f = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, FileOptions.WriteThrough))
                {
                    while (written < bytes)
                    {
                        ct.ThrowIfCancellationRequested();
                        int n = (int)Math.Min(buffer.Length, bytes - written);
                        f.Write(buffer, 0, n);
                        written += n;
                    }
                    f.Flush(true);
                }
                return Math.Round(written / (double)(1 << 20) / Math.Max(0.001, clock.Elapsed.TotalSeconds), 1);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"Teste de escrita no disco {disk}: {ex.Message}");
                return null;
            }
            finally
            {
                try { File.Delete(file); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("O arquivo do teste de escrita ficou para trás: " + ex.Message); }
            }
        }

        internal static int CountSystemEvents(string provider, int? id, TimeSpan window)
        {
            long ms = Math.Max(0, (long)window.TotalMilliseconds);
            string filter = $"*[System[Provider[@Name='{provider}']{(id is { } i ? $" and EventID={i}" : "")} and TimeCreated[timediff(@SystemTime) <= {ms}]]]";
            int count = 0;
            try
            {
                using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, filter));
                for (var e = reader.ReadEvent(); e != null && count < 100; e = reader.ReadEvent()) using (e) count++;
            }
            catch (EventLogException ex) { Log.Warn($"Eventos ({provider}): {ex.Message}"); }
            return count;
        }

        private static double? ReadBatteryWear()
        {
            var status = System.Windows.Forms.SystemInformation.PowerStatus.BatteryChargeStatus;
            if ((status & System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) != 0 || status == System.Windows.Forms.BatteryChargeStatus.Unknown) return null;
            var full = Wmi.Query(@"root\wmi", "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity").FirstOrDefault()?.Num("FullChargedCapacity");
            var design = Wmi.Query(@"root\wmi", "SELECT DesignedCapacity FROM BatteryStaticData").FirstOrDefault()?.Num("DesignedCapacity");
            if (full is not > 0 || design is not > 0) return null;
            return Math.Round(Math.Max(0, 100 - 100d * full.Value / design.Value), 1);
        }

        private static async Task<(CheckOutcome?, CheckOutcome?)> RunWindowsChecks(AppServices s, bool deep, DateTime start, CancellationToken ct)
        {
            var runner = s.SystemCheck;
            if (runner.Busy)
            {
                Log.Warn("Bancada: o verificador do Windows já está ocupado; DISM e SFC ficaram de fora.");
                return (null, null);
            }
            var wanted = SystemChecks.All.Where(c => deep ? c.Id != "dism-rapido" : c.Id == "dism-rapido").ToArray();
            if (wanted.Length == 0) return (null, null);
            using var stop = ct.Register(runner.Stop);
            await runner.Run(wanted).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            // Só o que acabou de rodar: resultado guardado de outro dia não entra no relatório.
            CheckOutcome? Fresh(string id) => runner.Last(id) is { } o && o.Date >= start.AddMinutes(-1) ? o : null;
            return (Fresh("dism-completo") ?? Fresh("dism-rapido"), Fresh("sfc"));
        }

        /// <summary>
        /// Roda o memtest_vulkan do kit pelo tempo pedido (ele não tem duração própria: é encerrado na
        /// hora) e conta os erros de memória que ele escrever. "1" escolhe a primeira placa sem perguntar.
        /// </summary>
        internal static async Task<GpuStressResult> MemtestVulkan(string exe, TimeSpan time, Action<double>? progress, CancellationToken ct)
        {
            var result = new GpuStressResult();
            int errors = 0;
            bool spoke = false;
            using var end = CancellationTokenSource.CreateLinkedTokenSource(ct);
            end.CancelAfter(time);
            var clock = Stopwatch.StartNew();
            var pump = Task.Run(async () =>
            {
                while (!end.IsCancellationRequested)
                {
                    progress?.Invoke(Math.Min(1, clock.Elapsed.TotalSeconds / Math.Max(0.001, time.TotalSeconds)));
                    try { await Task.Delay(1000, end.Token).ConfigureAwait(false); } catch (OperationCanceledException) { }
                }
            });
            try
            {
                var r = await Runner.Run(exe, "1", line =>
                {
                    spoke = true;
                    if (line.Has("error") && !line.Has("no error") && !line.Has("0 error")) Interlocked.Increment(ref errors);
                }, end.Token).ConfigureAwait(false);
                // Saiu sozinho antes da hora: sem Vulkan no driver ou placa sem suporte.
                result.Ran = r.Ok && spoke && clock.Elapsed >= TimeSpan.FromTicks(time.Ticks / 2);
                if (!result.Ran) Log.Warn($"memtest_vulkan terminou cedo (código {r.ExitCode}); estresse de GPU não contou.");
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                result.Ran = spoke; // morto na hora marcada: rodou o tempo inteiro
            }
            finally
            {
                end.Cancel();
                await pump.ConfigureAwait(false);
            }
            ct.ThrowIfCancellationRequested();
            if (result.Ran) result.Errors = errors;
            return result;
        }

        /// <summary>
        /// % Processor Performance pelo PDH com nome em inglês, que existe em qualquer idioma do Windows.
        /// Cada leitura cobre o intervalo desde a anterior, então amostrar durante a carga dá a média sob carga.
        /// </summary>
        private sealed class ClockMeter
        {
            private IntPtr _query, _counter;
            private bool _primed, _dead;

            public double? Read()
            {
                if (_dead) return null;
                try
                {
                    if (_query == IntPtr.Zero &&
                        (PdhOpenQuery(IntPtr.Zero, IntPtr.Zero, out _query) != 0 ||
                         PdhAddEnglishCounter(_query, @"\Processor Information(_Total)\% Processor Performance", IntPtr.Zero, out _counter) != 0))
                    {
                        _dead = true;
                        return null;
                    }
                    if (PdhCollectQueryData(_query) != 0) { _dead = true; return null; }
                    if (!_primed) { _primed = true; return null; } // contador de taxa precisa de duas coletas
                    var v = new PDH_FMT_COUNTERVALUE();
                    return PdhGetFormattedCounterValue(_counter, 0x200 /* double */, IntPtr.Zero, ref v) == 0 && v.CStatus == 0 ? v.Value : (double?)null;
                }
                catch (EntryPointNotFoundException) { _dead = true; return null; }
            }

            [StructLayout(LayoutKind.Sequential)]
            private struct PDH_FMT_COUNTERVALUE { public uint CStatus; public double Value; }

            [DllImport("pdh.dll")] private static extern int PdhOpenQuery(IntPtr source, IntPtr user, out IntPtr query);
            [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern int PdhAddEnglishCounter(IntPtr query, string path, IntPtr user, out IntPtr counter);
            [DllImport("pdh.dll")] private static extern int PdhCollectQueryData(IntPtr query);
            [DllImport("pdh.dll")] private static extern int PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr type, ref PDH_FMT_COUNTERVALUE value);
        }
    }

    /// <summary>
    /// A corrida da bancada: mede o PC ocioso, estressa processador e placa de vídeo, examina cada
    /// disco e verifica o Windows, nessa ordem (§4 da arquitetura), e devolve o relatório avaliado.
    /// Uma corrida por vez no app inteiro; cancelar vale em qualquer fase e nada fica gravado.
    /// </summary>
    internal sealed class BenchRun
    {
        private static int _running;

        /// <summary>Já há uma corrida em andamento neste app.</summary>
        public static bool Busy => Volatile.Read(ref _running) == 1;

        /// <summary>(texto da fase, fração de 0 a 1 ou nula, temperatura atual ou nula). Pode vir de qualquer linha.</summary>
        public event Action<string, double?, double?>? Progress;

        public async Task<BenchReport> Run(BenchContext ctx, BenchProbe probe, BenchRunOptions o, CancellationToken ct)
        {
            if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
                throw new InvalidOperationException("Já há uma corrida em andamento.");
            try { return await Task.Run(() => Drive(ctx, probe, o, ct), CancellationToken.None).ConfigureAwait(false); }
            finally { Volatile.Write(ref _running, 0); }
        }

        private void Tell(string text, double? fraction = null, double? temp = null) => Progress?.Invoke(text, fraction, temp);

        private async Task<BenchReport> Drive(BenchContext ctx, BenchProbe probe, BenchRunOptions o, CancellationToken ct)
        {
            var benchStart = DateTime.Now;
            var report = new BenchReport
            {
                AppVersion = AppPaths.Version,
                Phase = ctx.Phase,
                CreatedAt = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                Technician = ctx.Technician?.Name ?? "",
                TechnicianGlpiId = ctx.Technician?.Id ?? 0,
                Ticket = ctx.Ticket,
                Computer = probe.Identity()
            };
            report.Cpu.Model = probe.CpuName();
            Log.Info($"Bancada: corrida da fase \"{report.Phase}\" começou em {report.Computer.Name.Or("PC sem nome")}.");

            // 1) Ocioso: a referência de temperatura antes de qualquer carga.
            report.Cpu.IdleTemp = await Settle("Medindo o PC ocioso", o.Idle, probe.CpuTemp, o, ct).ConfigureAwait(false);
            var idleGpu = probe.GpuTemp();

            // 2) Estresse de CPU, com o clock amostrado sob carga (depois do aquecimento inicial).
            var stressStart = DateTime.Now;
            var clocks = new List<double>();
            var lastClock = DateTime.MinValue;
            var load = await probe.CpuLoad(o.CpuTime, () => (float?)probe.CpuTemp(), o.CpuAbortTemp, (fraction, temp) =>
            {
                if (fraction >= 0.25 && (DateTime.Now - lastClock).TotalSeconds >= 3)
                {
                    lastClock = DateTime.Now;
                    if (probe.CpuClockPct() is { } c) clocks.Add(c);
                }
                Tell("Estressando o processador", fraction, temp);
            }, ct).ConfigureAwait(false);
            if (load.End == StressEnd.Canceled) throw new OperationCanceledException(ct);
            report.Cpu.MaxTemp = load.MaxTemp;
            report.Cpu.DurationS = Math.Round(load.Seconds, 1);
            report.Cpu.Aborted = load.End == StressEnd.TooHot;
            report.Cpu.AbortReason = load.End == StressEnd.TooHot ? load.Reason : null;
            if (clocks.Count > 0) report.Cpu.SustainedClockPct = Math.Round(clocks.Average(), 1);

            // 3) Esfriando: quão rápido volta ao normal diz muito da refrigeração.
            report.Cpu.ReturnTemp = await Settle("Esfriando", o.Cooldown, probe.CpuTemp, o, ct).ConfigureAwait(false);
            report.Cpu.Whea = probe.WheaSince(stressStart);

            // 4) Placa de vídeo.
            var gpuModel = probe.GpuName();
            GpuStressResult? gpu = null;
            if (gpuModel.Length > 0 || idleGpu != null)
            {
                double? gpuMax = null;
                gpu = await probe.GpuLoad(o.GpuTime, fraction =>
                {
                    var t = probe.GpuTemp();
                    if (t != null && (gpuMax == null || t > gpuMax)) gpuMax = t;
                    Tell("Estressando a placa de vídeo", fraction, t);
                }, ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                report.Gpu = new BenchGpu { Model = gpuModel, IdleTemp = idleGpu, MaxTemp = gpu.Ran ? gpuMax : null };
            }

            // 5) Discos, um a um.
            foreach (var drive in probe.Drives())
            {
                ct.ThrowIfCancellationRequested();
                var disk = new BenchDisk { Model = drive.Model, Serial = drive.Serial, Kind = drive.Kind };
                report.Disks.Add(disk);
                string label = drive.Model.Or("disco " + drive.Number);
                double? maxTemp = null;
                void Bump(double? t) { if (t != null && (maxTemp == null || t > maxTemp)) maxTemp = t; }
                Bump(probe.DiskTemp(drive.Number));

                Tell("Lendo o SMART de " + label);
                var smart = await probe.ReadSmart(drive.Number, ct).ConfigureAwait(false);
                if (smart != null)
                {
                    disk.Smart.Verdict = smart.Smart.Verdict;
                    disk.Smart.LifeUsedPct = smart.Smart.LifeUsedPct;
                    disk.Smart.Reallocated = smart.Smart.Reallocated;
                    disk.Smart.Pending = smart.Smart.Pending;
                    disk.Smart.Uncorrectable = smart.Smart.Uncorrectable;
                    disk.Smart.Crc = smart.Smart.Crc;
                    disk.Hours = smart.Hours;
                    if (smart.Model.Length > 0) { disk.Model = smart.Model; label = smart.Model; }
                    if (smart.Serial.Length > 0) disk.Serial = smart.Serial;
                    if (smart.Kind != "Disco") disk.Kind = smart.Kind;
                    Bump(smart.Temp);
                }

                if (disk.Smart.Pending > 0 || disk.Smart.Uncorrectable > 0)
                {
                    // Regra da arquitetura: SMART crítico pula o estresse para não piorar o disco; backup primeiro.
                    Log.Info($"Bancada: {label} com setores pendentes ou incorrigíveis; estresse pulado.");
                    Tell(label + ": SMART crítico, estresse pulado (fazer backup primeiro)");
                    disk.MaxTemp = maxTemp;
                    continue;
                }

                Tell("Varrendo a superfície de " + label, 0);
                try
                {
                    using var device = probe.OpenDisk(drive.Number);
                    // A varredura avisa a cada bloco (milhões num disco cheio): a tela só precisa de 4 por segundo.
                    var beat = DateTime.MinValue;
                    var scan = await DiskSurface.ScanAsync(device, new SurfaceOptions { Full = o.FullSurface }, fraction =>
                    {
                        var now = DateTime.Now;
                        if (fraction < 1 && (now - beat).TotalMilliseconds < 250) return;
                        beat = now;
                        Bump(probe.DiskTemp(drive.Number));
                        Tell("Varrendo a superfície de " + label, fraction);
                    }, ct).ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                    disk.ReadMBs = Math.Round(scan.AvgMBs, 1);
                    disk.SurfaceSlow = scan.SlowCount;
                    disk.SurfaceUnreadable = scan.UnreadableCount;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Sem administrador (ou disco que sumiu) a varredura fica de fora; o resto da corrida segue.
                    Log.Warn($"Varredura de {label}: {ex.Message}");
                }

                Tell("Medindo a escrita de " + label);
                disk.WriteMBs = await Task.Run(() => probe.WriteSpeed(o.WriteBytes, drive.Number, ct), CancellationToken.None).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();

                if (o.SelfTest && smart != null)
                    disk.SelfTest = await SelfTest(drive.Number, label, probe, o, ct).ConfigureAwait(false);

                Bump(probe.DiskTemp(drive.Number));
                disk.MaxTemp = maxTemp;
            }

            // 6) Windows: DISM e SFC só de leitura, mais as telas azuis da semana.
            Tell(o.DeepWindowsCheck ? "Verificando o Windows (DISM completo e SFC)" : "Verificando o Windows (DISM rápido)");
            var wall = Stopwatch.StartNew();
            var (dism, sfc) = await probe.WindowsChecks(o.DeepWindowsCheck, benchStart, ct).ConfigureAwait(false);
            report.Windows = MapWindows(dism, sfc, probe.BlueScreens7d());
            if (report.Windows.DurationS == 0) report.Windows.DurationS = Math.Round(wall.Elapsed.TotalSeconds, 1);

            // 7) Bateria e veredito.
            if (probe.BatteryWearPct() is { } wear) report.Battery = new BenchBattery { WearPct = wear };
            report.Evaluate(new BenchLimits());
            if (gpu is { Ran: true, Errors: > 0 })
            {
                // O modelo do relatório é da onda 1 e não tem campo para isso; o veredito carrega o achado.
                report.Verdict.Reasons.Add($"Placa de vídeo: o memtest_vulkan acusou {gpu.Errors} erro(s) de memória");
                report.Verdict.Result = "reprovado";
            }
            Tell("Corrida concluída", 1);
            Log.Info($"Bancada: corrida terminou em {Math.Round((DateTime.Now - benchStart).TotalMinutes, 1)} min: {report.Verdict.Result} ({report.Verdict.Reasons.Count} motivo(s)).");
            return report;
        }

        /// <summary>Espera o tempo pedido lendo a temperatura; devolve a média da metade final, já assentada.</summary>
        private async Task<double?> Settle(string what, TimeSpan time, Func<double?> read, BenchRunOptions o, CancellationToken ct)
        {
            var clock = Stopwatch.StartNew();
            var tail = new List<double>();
            while (clock.Elapsed < time)
            {
                ct.ThrowIfCancellationRequested();
                var t = read();
                if (t != null && clock.Elapsed.Ticks >= time.Ticks / 2) tail.Add(t.Value);
                Tell(what, clock.Elapsed.TotalSeconds / Math.Max(0.001, time.TotalSeconds), t);
                var left = (int)(time - clock.Elapsed).TotalMilliseconds;
                if (left > 0) await Task.Delay(Math.Max(1, Math.Min(o.SampleMs, left)), ct).ConfigureAwait(false);
            }
            if (read() is { } last) tail.Add(last);
            return tail.Count > 0 ? Math.Round(tail.Average(), 1) : (double?)null;
        }

        private async Task<string> SelfTest(int disk, string label, BenchProbe probe, BenchRunOptions o, CancellationToken ct)
        {
            Tell("Self-test curto de " + label);
            if (!await probe.StartSelfTest(disk, ct).ConfigureAwait(false)) return "nao_rodou";
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed < o.SelfTestLimit)
            {
                await Task.Delay(o.SelfTestPoll, ct).ConfigureAwait(false);
                var now = await probe.ReadSmart(disk, ct).ConfigureAwait(false);
                var status = now?.SelfTest ?? "desconhecido";
                if (status != "andamento") return status is "ok" or "falhou" ? status : "desconhecido";
                Tell("Self-test curto de " + label, Math.Min(1, clock.Elapsed.TotalSeconds / o.SelfTestLimit.TotalSeconds));
            }
            await probe.AbortSelfTest(disk, ct).ConfigureAwait(false);
            Log.Warn($"Bancada: o self-test de {label} não terminou no prazo e foi abortado.");
            return "nao_rodou";
        }

        /// <summary>Os resultados de DISM e SFC no formato do relatório; o que não rodou fica "nao_rodou".</summary>
        internal static BenchWindows MapWindows(CheckOutcome? dism, CheckOutcome? sfc, int blueScreens)
        {
            var w = new BenchWindows { BlueScreens7d = blueScreens };
            var parts = new List<string>();
            if (dism != null)
            {
                w.Dism = BenchReport.Token(dism.VerdictValue);
                w.DismCode = dism.ExitCode;
                parts.Add("DISM: " + dism.Text);
            }
            if (sfc != null)
            {
                w.Sfc = BenchReport.Token(sfc.VerdictValue);
                w.SfcCode = sfc.ExitCode;
                parts.Add("SFC: " + sfc.Text);
            }
            w.DurationS = Math.Round((dism?.Seconds ?? 0) + (sfc?.Seconds ?? 0), 1);
            w.Summary = string.Join(". ", parts);
            return w;
        }
    }
}
