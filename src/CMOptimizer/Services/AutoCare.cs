using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>Uma coisa que a otimização automática fez: por quê e o que mudou.</summary>
    public sealed class CareEvent
    {
        public string When { get; set; } = "";
        /// <summary>memoria, temporarios, disco ou processador.</summary>
        public string Kind { get; set; } = "";
        public string Reason { get; set; } = "";
        public string Result { get; set; } = "";
        public long Freed { get; set; }
        /// <summary>Limpezas com hora marcada do mesmo dia ficam numa linha só; aqui, quantas foram.</summary>
        public int Times { get; set; }

        public DateTime Date => DateTime.TryParse(When, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d.ToLocalTime() : DateTime.MinValue;
        public string Icon => Kind switch { "memoria" => "memory", "temporarios" => "broom", "disco" => "hard-drives", _ => "cpu" };
    }

    public sealed class CareLog
    {
        public List<CareEvent> Items { get; set; } = new();
    }

    /// <summary>Um aviso ao lado do relógio; clicar abre a página.</summary>
    public sealed class CareNews
    {
        public string Title { get; internal set; } = "";
        public string Text { get; internal set; } = "";
        public string Page { get; internal set; } = "automatico";
    }

    /// <summary>O que a otimização automática percebe e as mãos com que ela age. Os testes trocam cada um.</summary>
    internal sealed class CareSenses
    {
        public Func<DateTime> Now = () => DateTime.Now;
        public Func<MemoryInfo> Memory = MemoryInfo.Read;
        public Func<double> Cpu = new CpuMeter().Read;
        public Func<VolumeInfo?> Disk = DiskInfo.System;
        public Func<long> Temp = () => CareCleaner.MeasureTemp(CancellationToken.None);
        public Func<List<ProcInfo>> Processes = () => ProcessService.Raw(false);
        public Func<string?> Front = ProcessService.FrontName;
        /// <summary>É o jogo em andamento, talvez atrás de outra janela, ou a proteção dele.</summary>
        public Func<int, bool> IsGame = pid => GameGuard.Covers(ProcessService.PathOf(pid));
        public Func<bool> InCall = () => CallWatch.Active(WindowsRegistry.Instance);
        public Func<bool> FullScreen = ScreenWatch.FullScreen;
        public Func<(string Title, long Bytes)?> Top = ProcessService.Heaviest;
        public Func<int, string> TitleOf = ProcessService.TitleOf;

        public Func<AppSettings, BoostResult> FreeMemory = s => BoostService.FreeMemory(s, CancellationToken.None);
        public Func<AppSettings, long> CleanTemp = s => CareCleaner.Clean(s, false, CancellationToken.None);
        public Func<AppSettings, long> CleanCaches = s => CareCleaner.Clean(s, true, CancellationToken.None);
        public Func<int, uint> GetPriority = ProcessService.GetPriority;
        public Func<int, ProcessService.Priority, bool> SetPriority = ProcessService.SetPriority;
    }

    /// <summary>
    /// Otimização automática: olha a memória, os temporários, o disco e o processador e age quando algo passa do limite.
    /// Nunca fecha programas, nunca esvazia a Lixeira e nunca apaga documentos. Quando agir não adianta, espera mais
    /// antes de tentar de novo, para não gastar o PC à toa.
    /// </summary>
    public sealed class AutoCare
    {
        /// <summary>De quanto em quanto tempo o app chama <see cref="Tick"/>.</summary>
        internal static readonly TimeSpan Beat = TimeSpan.FromSeconds(30);

        internal const double BusyCpu = .85, HeavyShare = .15;
        private static readonly TimeSpan HotFor = TimeSpan.FromMinutes(2), ShortRest = TimeSpan.FromMinutes(20), LongRest = TimeSpan.FromHours(4);

        // Chamadas e gravações: mexer na prioridade delas pode picotar o som ou a imagem.
        private static readonly HashSet<string> CallApps = new(StringComparer.OrdinalIgnoreCase)
            { "Teams", "ms-teams", "Zoom", "CptHost", "Skype", "Discord", "webexmta", "CiscoCollabHost", "atmgr", "Slack", "WhatsApp", "WhatsApp.Root", "obs64", "obs32", "Streamlabs OBS", "Streamlabs Desktop", "XSplit.Core", "vMix64", "bdcam", "CamtasiaStudio", "CamRecorder", "parsecd", "AnyDesk", "TeamViewer", "rustdesk", "mstsc" };

        internal static bool IsCallApp(string name) => CallApps.Contains(name);

        private readonly string? _file;
        private readonly CareSenses _s;
        private readonly DateTime _start;
        private readonly object _gate = new();
        private readonly List<CareEvent> _log;
        private readonly Dictionary<string, DateTime> _told = new();
        /// <summary>Uma olhada por vez.</summary>
        private readonly SemaphoreSlim _turn = new(1, 1);

        public AutoCare(string? file) : this(file, new CareSenses()) { }

        internal AutoCare(string? file, CareSenses senses)
        {
            _file = file;
            _s = senses;
            _start = senses.Now();
            _tempNext = _start + TimeSpan.FromMinutes(3); // o Windows acabou de ligar: deixa ele terminar
            _diskNext = _start + TimeSpan.FromMinutes(5);
            _log = (file == null ? null : Json.Load<CareLog>(file))?.Items ?? new List<CareEvent>();
        }

        /// <summary>Algo mudou no que ele vê ou fez. Vem de outra linha de execução.</summary>
        public event Action? Changed;
        public event Action<CareNews>? News;

        // ---------- o que ele vê agora ----------

        public MemoryInfo Memory { get; private set; } = new();
        /// <summary>Parte do processador em uso, de 0 a 1.</summary>
        public double Cpu { get; private set; }
        /// <summary>Temporários que dá para apagar; nulo antes da primeira medição.</summary>
        public long? Temp { get; private set; }
        public VolumeInfo? Disk { get; private set; }
        /// <summary>Programas com prioridade menor neste momento.</summary>
        public List<string> Slowed { get { lock (_gate) return _slow.Values.Select(x => x.Title).Distinct().ToList(); } }
        public bool AnySlowed { get { lock (_gate) return _slow.Count > 0; } }

        /// <summary>O que já fez, do mais novo para o mais antigo.</summary>
        public List<CareEvent> History { get { lock (_gate) return _log.AsEnumerable().Reverse().ToList(); } }

        // ---------- ritmo ----------

        /// <summary>Uma olhada geral, com ação se for preciso. Se a anterior ainda não acabou, espera a próxima.</summary>
        public Task Tick(AppSettings settings) => _turn.Wait(0) ? Work(() => Look(settings)) : Task.CompletedTask;

        /// <summary>Só mede, para a página mostrar os números de agora.</summary>
        public async Task Measure()
        {
            await _turn.WaitAsync();
            await Work(Sense);
            await OnDisk(() => { Disk = _s.Disk(); Temp = _s.Temp(); });
        }

        /// <summary>
        /// Medir e apagar arquivos pode levar minutos num HD. Corre à parte, uma coisa por vez, para a memória e o
        /// processador não esperarem.
        /// </summary>
        internal Task DiskWork { get; private set; } = Task.CompletedTask;

        private Task OnDisk(Action work)
        {
            lock (_gate)
            {
                if (!DiskWork.IsCompleted) return DiskWork;
                return DiskWork = Task.Run(() =>
                {
                    try { work(); }
                    catch (Exception ex) { Log.Error("Otimização automática, disco", ex); }
                    Changed?.Invoke();
                });
            }
        }

        private async Task Work(Action work)
        {
            try { await Task.Run(work); }
            catch (Exception ex) { Log.Error("Otimização automática", ex); }
            finally { _turn.Release(); }
            Changed?.Invoke();
        }

        private void Sense()
        {
            Memory = _s.Memory();
            Cpu = _s.Cpu();
        }

        private void Look(AppSettings s)
        {
            Sense();
            var now = _s.Now();
            TimedRule(s, now);
            if (!s.SmartBoost) { Release(); return; }
            if (s.CareMemory) MemoryRule(s, now); else _hot = null;
            if (s.CareCpu) CpuRule(s, now); else Release();
            if (DiskWork.IsCompleted && ((s.CareTemp && now >= _tempNext) || (s.CareDisk && now >= _diskNext)))
                OnDisk(() => { if (s.CareTemp) TempRule(s, now); if (s.CareDisk) DiskRule(s, now); });
        }

        private void Note(string kind, string reason, string result, long freed, int times = 0)
        {
            var e = new CareEvent { When = _s.Now().ToUniversalTime().ToString("o", CultureInfo.InvariantCulture), Kind = kind, Reason = reason, Result = result, Freed = freed, Times = times };
            lock (_gate)
            {
                _log.Add(e);
                if (_log.Count > 200) _log.RemoveRange(0, _log.Count - 200);
                if (_file != null) try { Json.Save(_file, new CareLog { Items = _log }); } catch (Exception ex) { Log.Error("Gravar atividade", ex); }
            }
            Log.Info($"Automático: {reason}. {result}");
        }

        /// <summary>Avisa, mas não repete o mesmo assunto antes da hora.</summary>
        private void Tell(AppSettings s, string subject, double hours, string title, string text, string page = "automatico")
        {
            var now = _s.Now();
            lock (_gate)
            {
                if (!s.CareNotify || (_told.TryGetValue(subject, out var last) && (now - last).TotalHours < hours)) return;
                _told[subject] = now;
            }
            News?.Invoke(new CareNews { Title = title, Text = text, Page = page });
        }

        // ---------- memória ----------

        private DateTime? _hot, _calm, _ran;
        private DateTime _memoryNext = DateTime.MinValue;
        private TimeSpan _rest = ShortRest;

        private void MemoryRule(AppSettings s, DateTime now)
        {
            if (Memory.Total == 0) return;
            if (Memory.UsedFraction * 100 < s.SmartBoostRamPercent)
            {
                _hot = null;
                _calm ??= now;
                if (now - _calm >= TimeSpan.FromHours(1)) _rest = ShortRest;
                return;
            }
            _calm = null;
            _hot ??= now;
            if (now - _hot < HotFor || now < _memoryNext) return;

            _hot = null;
            var before = Memory.UsedFraction;
            var r = _s.FreeMemory(s);
            Memory = r.After;
            // Só valeu a pena se devolveu uma parte que se nota.
            bool helped = r.MemoryFreed >= Math.Max(200L << 20, (long)(Memory.Total * .03));
            // Encheu de novo logo depois da outra vez: o PC precisa mesmo dessa memória, e insistir só deixa os apps lentos.
            bool refilled = _ran != null && now - _ran < _rest + TimeSpan.FromMinutes(15);
            _ran = now;
            _rest = helped && !refilled ? ShortRest : TimeSpan.FromTicks(Math.Min(_rest.Ticks * 2, LongRest.Ticks));
            _memoryNext = _s.Now() + _rest;

            var reason = "Memória em " + Fmt.Percent(before);
            if (helped)
            {
                var freed = Fmt.Bytes(r.MemoryFreed);
                Note("memoria", reason, $"Liberou {freed} de memória", r.MemoryFreed);
                Tell(s, "memoria", 3, "Memória liberada", $"Estava em {Fmt.Percent(before)} e {freed} voltaram.");
            }
            else
            {
                var top = _s.Top();
                var who = top == null ? "" : $" Quem mais usa é {top.Value.Title}, com {Fmt.Bytes(top.Value.Bytes)}.";
                Note("memoria", reason, "Quase nada para liberar." + who, r.MemoryFreed);
                Tell(s, "memoria-cheia", 6, "A memória está cheia", "Os programas abertos estão usando tudo." + who + " Clique para ver.", "processos");
            }
        }

        // ---------- memória com hora marcada ----------

        private DateTime? _timed;
        private int _timedEvery;

        /// <summary>Quando sai a próxima limpeza com hora marcada; nulo se a pessoa não pediu.</summary>
        public DateTime? NextTimed => _timed is { } t && _timedEvery > 0 ? t + TimeSpan.FromMinutes(_timedEvery) : null;

        /// <summary>A pessoa pediu para liberar a memória de tantos em tantos minutos, passe ou não do limite.</summary>
        private void TimedRule(AppSettings s, DateTime now)
        {
            if (s.MemoryEvery <= 0) { _timed = null; _timedEvery = 0; return; }
            if (_timed == null || _timedEvery != s.MemoryEvery) { _timed = now; _timedEvery = s.MemoryEvery; return; } // conta a partir da escolha
            if (now - _timed < TimeSpan.FromMinutes(s.MemoryEvery)) return;
            _timed = now;
            var r = _s.FreeMemory(s);
            Memory = r.After;
            if (r.MemoryFreed >= 50L << 20) NoteTimed(s.MemoryEvery, r.MemoryFreed);
        }

        /// <summary>Várias por dia: a de agora se junta à linha de hoje, para não esconder o resto do histórico.</summary>
        private void NoteTimed(int every, long freed)
        {
            var reason = every == 60 ? "Limpeza de hora em hora" : $"Limpeza a cada {every} minutos";
            int times = 1;
            lock (_gate)
                if (_log.FindLastIndex(e => e.Reason == reason && e.Date.Date == _s.Now().Date) is var i and >= 0)
                {
                    (times, freed) = (_log[i].Times + 1, freed + _log[i].Freed);
                    _log.RemoveAt(i);
                }
            Note("memoria", reason, $"Liberou {Fmt.Bytes(freed)} de memória" + (times > 1 ? $" em {times} vezes" : ""), freed, times);
        }

        // ---------- temporários ----------

        private DateTime _tempNext;

        private void TempRule(AppSettings s, DateTime now)
        {
            if (now < _tempNext) return;
            if (_s.FullScreen()) { _tempNext = now + TimeSpan.FromMinutes(10); return; } // jogo ou apresentação: nada de disco agora
            var size = _s.Temp();
            Temp = size;
            _tempNext = now + TimeSpan.FromHours(1);
            if (size < (long)s.CareTempMB << 20) return;

            var freed = _s.CleanTemp(s);
            Temp = Math.Max(0, size - freed);
            // O que sobrou é recente, está em uso ou é documento: não adianta insistir a cada hora.
            if (Temp >= (long)s.CareTempMB << 20) _tempNext = now + TimeSpan.FromHours(6);
            if (freed < 10L << 20) return;
            Note("temporarios", $"{Fmt.Bytes(size)} de temporários", $"Apagou {Fmt.Bytes(freed)}", freed);
            Tell(s, "temporarios", 12, "Temporários apagados", $"{Fmt.Bytes(freed)} de volta no disco.");
        }

        // ---------- disco ----------

        private DateTime _diskNext;

        private void DiskRule(AppSettings s, DateTime now)
        {
            if (now < _diskNext) return;
            if (_s.FullScreen()) { _diskNext = now + TimeSpan.FromMinutes(10); return; }
            _diskNext = now + TimeSpan.FromMinutes(15);
            var v = Disk = _s.Disk();
            if (v == null || v.Room != DiskRoom.Full) return;

            var freed = _s.CleanCaches(s);
            Temp = _s.Temp(); // os temporários foram junto
            var after = Disk = _s.Disk() ?? v;
            // Limpar cache todo dia só deixa os apps lentos: se quase não rendeu, espera três dias.
            _diskNext = now + TimeSpan.FromHours(freed < 200L << 20 ? 72 : 24);
            var name = v.Root.TrimEnd('\\', ':');
            Note("disco", $"Só {Fmt.Bytes(v.Free)} livres no disco {name}", freed < 10L << 20 ? "Não havia temporários nem caches para apagar" : $"Apagou {Fmt.Bytes(freed)} de temporários e caches", freed);
            if (after.Room == DiskRoom.Full) Tell(s, "disco-cheio", 24, $"O disco {name} está quase cheio", $"Restam {Fmt.Bytes(after.Free)}. Clique para ver o que ocupa espaço.", "armazenamento");
            else Tell(s, "disco", 24, "Espaço liberado no disco", $"{Fmt.Bytes(freed)} de temporários e caches apagados.");
        }

        // ---------- processador ----------

        private sealed class Slow
        {
            public int Pid; public long Created; public string Name = "", Title = ""; public int Calm;
        }

        private readonly Dictionary<int, Slow> _slow = new();
        private readonly Dictionary<string, DateTime> _slowNoted = new(StringComparer.OrdinalIgnoreCase);
        private Dictionary<int, (long Cpu, long Created)>? _before;
        private DateTime _beforeAt;
        private int _heavy;

        /// <summary>
        /// Processador no talo por mais de um minuto: quem pesa em segundo plano passa a ceder a vez para o programa que
        /// a pessoa está usando. A prioridade volta quando o programa sossega ou vem para a frente.
        /// </summary>
        private void CpuRule(AppSettings s, DateTime now)
        {
            _heavy = Cpu >= BusyCpu ? _heavy + 1 : 0;
            if (_heavy == 0 && !AnySlowed) { _before = null; return; }

            var list = _s.Processes();
            var old = _before;
            var span = (now - _beforeAt).TotalSeconds;
            _before = list.GroupBy(p => p.Pid).ToDictionary(g => g.Key, g => (g.First().CpuTicks, g.First().Created));
            _beforeAt = now;
            if (old == null || span < 1) return;
            double Share(ProcInfo p) => old.TryGetValue(p.Pid, out var b) && b.Created == p.Created ? (p.CpuTicks - b.Cpu) / (span * 10_000_000) / Environment.ProcessorCount : 0;

            var front = _s.Front();
            lock (_gate)
                foreach (var x in _slow.Values.ToList())
                {
                    var p = list.FirstOrDefault(i => i.Pid == x.Pid && i.Created == x.Created);
                    if (p == null) { _slow.Remove(x.Pid); continue; }
                    x.Calm = Share(p) < .05 ? x.Calm + 1 : 0;
                    if (x.Calm >= 2 || x.Name.Same(front)) Restore(x);
                }

            if (_heavy < 3) return;
            var heavy = list.Where(p => Share(p) >= HeavyShare && MaySlow(p, front, s) && !_s.IsGame(p.Pid)).ToList();
            if (heavy.Count == 0 || _s.InCall()) return;
            foreach (var p in heavy)
            {
                lock (_gate) if (_slow.ContainsKey(p.Pid)) continue;
                if (_s.GetPriority(p.Pid) != (uint)ProcessService.Priority.Normal) continue; // alguém já escolheu uma prioridade para ele
                if (!_s.SetPriority(p.Pid, ProcessService.Priority.BelowNormal)) continue;
                var title = _s.TitleOf(p.Pid);
                lock (_gate) _slow[p.Pid] = new Slow { Pid = p.Pid, Created = p.Created, Name = p.Name, Title = title };
                if (_slowNoted.TryGetValue(p.Name, out var last) && (now - last).TotalHours < 6) continue;
                _slowNoted[p.Name] = now;
                Note("processador", $"{title} usava {Fmt.Percent(Share(p))} do processador em segundo plano", "Ficou com prioridade menor, para não atrapalhar o que você está usando", 0);
            }
        }

        private static readonly int Self = System.Diagnostics.Process.GetCurrentProcess().Id;
        private static readonly int Session = System.Diagnostics.Process.GetCurrentProcess().SessionId;

        private static bool MaySlow(ProcInfo p, string? front, AppSettings s) =>
            p.Pid > 4 && p.Pid != Self && p.Session == Session && !ProcessService.IsCritical(p.Name) && !p.Name.Same(front)
            && !CallApps.Contains(p.Name) && !s.BoostIgnore.Contains(p.Name, StringComparer.OrdinalIgnoreCase);

        private void Restore(Slow x)
        {
            _slow.Remove(x.Pid);
            // Se alguém já trocou a prioridade nesse meio-tempo, vale a escolha da pessoa.
            if (_s.GetPriority(x.Pid) != (uint)ProcessService.Priority.BelowNormal) return;
            _s.SetPriority(x.Pid, ProcessService.Priority.Normal);
            Log.Info($"Automático: prioridade normal de volta para {x.Title}");
        }

        /// <summary>O programa que veio para a frente recebe a prioridade de volta na hora. Barato: pode ser chamado a cada poucos segundos.</summary>
        public void CheckFront()
        {
            var front = _s.Front();
            lock (_gate) foreach (var x in _slow.Values.Where(x => x.Name.Same(front)).ToList()) Restore(x);
        }

        /// <summary>Devolve a prioridade de todos: ao desligar a função ou fechar o app.</summary>
        public void Release()
        {
            _heavy = 0;
            lock (_gate) foreach (var x in _slow.Values.ToList()) Restore(x);
        }

        // ---------- primeira vez ----------

        /// <summary>
        /// Na primeira vez desta versão, liga a otimização automática e o que ela precisa: bandeja e início com o Windows.
        /// Rodando de um pendrive, da rede ou de dentro de um ZIP, não: o app prenderia a unidade e não estaria lá depois.
        /// </summary>
        public static void Introduce(AppSettings s, IRegistryStore registry, string exe)
        {
            if (s.Revision >= 2) return;
            s.Revision = 2;
            if (IsSettled(exe))
            {
                if (!s.SmartBoost && s.SmartBoostRamPercent == 85) s.SmartBoostRamPercent = 80;
                s.SmartBoost = s.CloseToTray = s.StartWithWindows = true;
                try { if (!AutoStart.IsOn(registry, s)) AutoStart.Set(registry, s, true); } catch (Exception ex) { Log.Warn("Início automático: " + ex.Message); }
            }
            s.Save();
        }

        internal static bool IsSettled(string exe)
        {
            try
            {
                if (SafePath.Inside(exe, Path.GetTempPath())) return false;
                return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(exe))!).DriveType == DriveType.Fixed;
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException) { return false; } // caminho de rede (\\servidor)
        }
    }

    /// <summary>O que a otimização pode apagar sem ninguém olhando.</summary>
    public static class CareCleaner
    {
        /// <summary>Parado há menos que isso, um temporário ainda pode ser de alguém.</summary>
        private static readonly TimeSpan Settle = TimeSpan.FromHours(24);

        /// <summary>As pastas de temporários, como o botão Otimizar limpa. Documentos abertos de um ZIP ou e-mail ficam.</summary>
        public static List<CleanTarget> TempTargets()
        {
            var list = CleanCatalog.Build().Where(t => t.Id is CleanCatalog.UserTemp or CleanCatalog.WindowsTemp).ToList();
            foreach (var t in list) t.KeepDocuments = true;
            return list;
        }

        /// <summary>
        /// Alvos da limpeza sozinha. Com <paramref name="caches"/>, entram os caches que os apps recriam. Fica fora o que não é
        /// padrão, o que a pessoa desmarcou na página Limpeza, a Lixeira e o que pede para parar serviços do Windows.
        /// </summary>
        public static List<CleanTarget> Targets(AppSettings s, bool caches)
        {
            var list = TempTargets();
            foreach (var t in list) t.MinAge = Settle;
            if (caches) list.AddRange(CleanCatalog.Build().Where(t => t.Default && !t.IsRecycleBin && t.Services.Length == 0 && list.All(x => x.Id != t.Id) && t.Id != "relatorios-erro-sistema"));
            return list.Where(t => !(s.CleanSelection.TryGetValue(t.Id, out var on) && !on)).ToList();
        }

        public static long MeasureTemp(CancellationToken ct) => Samples.Temp?.Invoke() ?? Quietly(() =>
        {
            long total = 0;
            foreach (var t in TempTargets()) { if (t.NeedsAdmin && !Elevation.IsAdmin) continue; Cleaner.Scan(t, ct); total += t.Bytes; }
            return total;
        });

        internal static long Clean(AppSettings s, bool caches, CancellationToken ct) => Quietly(() =>
        {
            var freed = Targets(s, caches).Sum(t => Cleaner.Clean(t, null, ct).Freed);
            s.TotalFreed += freed;
            s.Save();
            return freed;
        });

        /// <summary>Numa linha de execução que o Windows trata como segundo plano: disco e processador ficam para quem usa o PC.</summary>
        private static T Quietly<T>(Func<T> work)
        {
            T result = default!;
            Exception? error = null;
            var t = new Thread(() =>
            {
                bool on = Native.SetThreadPriority(Native.GetCurrentThread(), Native.THREAD_MODE_BACKGROUND_BEGIN);
                try { result = work(); }
                catch (Exception ex) { error = ex; }
                finally { if (on) Native.SetThreadPriority(Native.GetCurrentThread(), Native.THREAD_MODE_BACKGROUND_END); }
            }) { IsBackground = true, Name = "limpeza automática" };
            t.Start();
            t.Join();
            if (error != null) ExceptionDispatchInfo.Capture(error).Throw();
            return result;
        }
    }

    /// <summary>Uso do processador entre uma leitura e a seguinte.</summary>
    internal sealed class CpuMeter
    {
        private long _idle, _total;

        public double Read()
        {
            if (Samples.Cpu != null) return Samples.Cpu();
            if (!Native.GetSystemTimes(out var idle, out var kernel, out var user)) return 0;
            long total = kernel + user; // o tempo do núcleo já inclui o ocioso
            long di = idle - _idle, dt = total - _total;
            bool first = _total == 0;
            _idle = idle; _total = total;
            return first || dt <= 0 ? 0 : (1 - (double)di / dt).Clamp(0, 1);
        }
    }

    /// <summary>Alguém está em chamada ou gravando? O Windows 10 em diante anota quem usa o microfone e a câmera.</summary>
    internal static class CallWatch
    {
        private const string Root = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\";

        public static bool Active(IRegistryStore r)
        {
            foreach (var device in new[] { "microphone", "webcam" })
            {
                var path = Root + device;
                foreach (var app in r.SubKeys(Hive.CurrentUser, path))
                    if (app.Same("NonPackaged")) { foreach (var exe in r.SubKeys(Hive.CurrentUser, path + "\\" + app)) if (InUse(r, path + "\\" + app + "\\" + exe)) return true; }
                    else if (InUse(r, path + "\\" + app)) return true;
            }
            return false;
        }

        // Em uso: o começo está anotado e o fim está zerado.
        private static bool InUse(IRegistryStore r, string path) =>
            r.Get(Hive.CurrentUser, path, "LastUsedTimeStart")?.Data is long start && start != 0 && r.Get(Hive.CurrentUser, path, "LastUsedTimeStop")?.Data is long stop && stop == 0;
    }

    /// <summary>Jogo em tela cheia ou apresentação: hora de não incomodar.</summary>
    internal static class ScreenWatch
    {
        /// <summary>Um programa tomou a tela para si do jeito que só jogos fazem.</summary>
        public static bool Game()
        {
            try { return Native.SHQueryUserNotificationState(out var state) == 0 && state == 3; }
            catch (EntryPointNotFoundException) { return false; }
        }

        public static bool FullScreen()
        {
            try { return Native.SHQueryUserNotificationState(out var state) == 0 && state is 2 or 3 or 4; }
            catch (EntryPointNotFoundException) { return false; }
        }
    }
}
