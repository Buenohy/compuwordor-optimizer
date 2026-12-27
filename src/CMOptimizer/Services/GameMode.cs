using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>Uma partida: quando foi, quanto durou e o que o Modo Jogo fez.</summary>
    public sealed class GameSession
    {
        public string Name { get; set; } = "";
        public string Start { get; set; } = "";
        public double Minutes { get; set; }
        public long Freed { get; set; }
        /// <summary>O mais quente que a placa de vídeo ficou; zero quando ela não informa.</summary>
        public double PeakGpu { get; set; }
        public List<string> Did { get; set; } = new();

        public DateTime Date => DateTime.TryParse(Start, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d.ToLocalTime() : DateTime.MinValue;
    }

    public sealed class GameLog { public List<GameSession> Items { get; set; } = new(); }

    /// <summary>O que foi trocado por causa do jogo, guardado em arquivo para desfazer mesmo depois de uma queda do app.</summary>
    public sealed class GameState
    {
        public string? Plan { get; set; }
        public List<SlowedProcess> Slowed { get; set; } = new();
        public List<string> Closed { get; set; } = new();
        /// <summary>O relógio preciso foi pedido pelo Modo Jogo, e não pela pessoa.</summary>
        public bool Clock { get; set; }
    }

    public sealed class SlowedProcess { public int Pid { get; set; } public long Created { get; set; } }

    /// <summary>O jogo em andamento e a proteção contra trapaça: nenhuma parte do app encosta neles, nem para liberar memória.</summary>
    internal static class GameGuard
    {
        private static volatile GameInfo? _game;
        internal static GameInfo? Game { set => _game = value; }

        public static bool Covers(string? path) => path != null && (IsAntiCheat(path) || (_game is { } g && PartOf(path, g)));

        private static bool IsAntiCheat(string path) => path.Has(@"\Riot Vanguard\") || path.Has("EasyAntiCheat") || path.Has("BattlEye") || path.Has("FACEIT");

        private static bool PartOf(string path, GameInfo g) => string.Equals(path, g.Exe, StringComparison.OrdinalIgnoreCase) || (g.Folder.Length > 3 && SafePath.Inside(path, g.Folder));
    }

    /// <summary>Os sentidos e as mãos do Modo Jogo. Os testes trocam cada um.</summary>
    internal sealed class GameHands
    {
        public Func<DateTime> Now = () => DateTime.Now;
        public Func<Guid> Plan = TweakCatalog.ActivePlan;
        public Func<Guid, Guid?> FastPlan = active => TurboPlan.FastPlan(TweakCatalog.PowerPlans(), active);
        public Action<Guid> SetPlan = id => { var code = Native.PowerSetActiveScheme(IntPtr.Zero, ref id); if (code != 0) throw new System.ComponentModel.Win32Exception((int)code); };
        public Func<bool> OnBattery = () => System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Offline;
        public Func<AppSettings, BoostResult> FreeMemory = s => BoostService.FreeMemory(s, CancellationToken.None);
        public Func<List<ProcInfo>> Processes = () => ProcessService.Raw(true);
        public Func<int, bool, bool> Slow = ProcessService.SetGentle;
        public Func<bool, bool> FastClock = TimerService.Hold;
        public Func<string, bool> Close = CloseByPath;
        public Action<string> Open = p => Runner.TryOpen(p);
        public Func<double?> GpuHeat = () => Services.GpuHeat.Read().Select(r => r.Now).Where(t => t != null).DefaultIfEmpty(null).Max();
        public Func<int, Task> Exit = async pid => { try { using var p = Process.GetProcessById(pid); await Task.Run(() => p.WaitForExit()); } catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { await Watch(pid); } };
        public TimeSpan Grace = TimeSpan.FromSeconds(8);

        /// <summary>Jogo com proteção contra trapaça pode não deixar esperar por ele: nesse caso, olha a lista de tempos em tempos.</summary>
        private static async Task Watch(int pid)
        {
            while (ProcessService.Raw(false).Any(p => p.Pid == pid)) await Task.Delay(3000);
        }

        private static bool CloseByPath(string path)
        {
            var g = ProcessService.Read().FirstOrDefault(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase));
            return g != null && ProcessService.End(g, false).Count == 0;
        }
    }

    /// <summary>
    /// Modo Jogo: quando um jogo vem para a frente, troca o plano de energia, segura os programas de fundo e libera a
    /// memória; quando ele fecha, volta tudo. Nunca mexe no jogo em si, para não esbarrar na proteção contra trapaça.
    /// </summary>
    public sealed class GameMode
    {
        private readonly string? _stateFile, _logFile;
        private readonly GameHands _h;
        private readonly GameLibrary _library;
        /// <summary>Uma preparação ou uma volta por vez; pode levar segundos. As telas só esperam pelo outro, que é rápido.</summary>
        private readonly object _work = new();
        private readonly object _gate = new();
        private readonly List<GameSession> _log;
        private GameState _state = new();
        private CancellationTokenSource? _stop;
        private int _pid;
        /// <summary>O jogo que continuou aberto depois que a pessoa encerrou o modo: não liga de novo por causa dele.</summary>
        private int _declined;

        public GameMode(GameLibrary library, string? stateFile, string? logFile) : this(library, stateFile, logFile, new GameHands()) { }

        internal GameMode(GameLibrary library, string? stateFile, string? logFile, GameHands hands)
        {
            (_library, _stateFile, _logFile, _h) = (library, stateFile, logFile, hands);
            _log = (logFile == null ? null : Json.Load<GameLog>(logFile))?.Items ?? new List<GameSession>();
        }

        public GameLibrary Library => _library;
        /// <summary>A partida de agora, ou nulo.</summary>
        public GameSession? Now { get; private set; }
        /// <summary>Quem está jogando pediu o modo à mão: ele só termina quando a pessoa desligar.</summary>
        public bool Manual { get; private set; }
        public List<GameSession> History { get { lock (_gate) return _log.AsEnumerable().Reverse().ToList(); } }

        /// <summary>Começou ou terminou uma partida. Vem de outra linha de execução.</summary>
        public event Action? Changed;
        /// <summary>O PC ficou pronto para uma partida.</summary>
        public event Action<GameSession>? Started;
        /// <summary>Terminou uma partida que durou o bastante para contar.</summary>
        public event Action<GameSession>? Finished;

        // ---------- perceber o jogo ----------

        /// <summary>Um programa veio para a frente. Barato quando não é jogo: olha uma lista na memória.</summary>
        internal async Task OnFront(int pid, string? exe, bool fullScreen, AppSettings s)
        {
            if (!s.GameMode || exe == null || pid == _pid || pid == _declined || Now != null) return;
            var g = await Task.Run(() => _library.Match(exe, s));
            if (g == null && fullScreen && MayBeGame(exe, s)) g = new GameInfo { Name = GameLibrary.NameOf(exe), Store = "Windows", Folder = Path.GetDirectoryName(exe) ?? exe, Exe = exe };
            if (g == null || Now != null) return;
            await Begin(g, pid, s);
        }

        // Vídeo, apresentação e acesso remoto também ocupam a tela toda.
        private static readonly HashSet<string> Players = new(StringComparer.OrdinalIgnoreCase)
            { "chrome", "msedge", "firefox", "opera", "brave", "vivaldi", "vlc", "mpc-hc64", "mpc-be64", "PotPlayerMini64", "wmplayer", "Microsoft.Media.Player", "POWERPNT", "mstsc", "AnyDesk", "TeamViewer", "rustdesk", "obs64", "Kodi", "Netflix", "explorer", "LockApp", "ScreenClippingHost", "SnippingTool", "vmware", "VirtualBoxVM", "vmconnect" };

        private static bool MayBeGame(string exe, AppSettings s) =>
            !Players.Contains(Path.GetFileNameWithoutExtension(exe)) && !SafePath.Inside(exe, Environment.GetFolderPath(Environment.SpecialFolder.Windows)) && !GameLibrary.IsHelper(exe)
            && !s.GameIgnored.Contains(exe, StringComparer.OrdinalIgnoreCase);

        // ---------- começo e fim ----------

        /// <summary>Prepara o PC e fica esperando o jogo fechar.</summary>
        internal async Task Begin(GameInfo g, int pid, AppSettings s)
        {
            CancellationToken ct;
            lock (_gate)
            {
                if (Now != null) return;
                Now = new GameSession { Name = g.Name, Start = _h.Now().ToUniversalTime().ToString("o", CultureInfo.InvariantCulture) };
                (_pid, Manual) = (pid, pid == 0);
                GameGuard.Game = g;
                _stop = new CancellationTokenSource();
                ct = _stop.Token;
            }
            Log.Info($"Modo Jogo: começou {g.Name}");
            Changed?.Invoke();
            await Task.Run(() => Prepare(g, s));
            Changed?.Invoke();
            if (Now is { } ready) Started?.Invoke(ready);
            _ = Task.Run(() => Heat(ct));
            if (pid != 0) _ = Task.Run(() => Follow(g, pid, ct));
        }

        /// <summary>Liga à mão, sem um jogo na lista: fica assim até a pessoa desligar.</summary>
        public Task BeginByHand(AppSettings s) => Begin(new GameInfo { Name = "Ligado por você", Folder = "?" }, 0, s);

        /// <summary>Espera o jogo fechar. Se ele só reabriu (o lançador chama o jogo), a partida continua.</summary>
        private async Task Follow(GameInfo g, int pid, CancellationToken ct)
        {
            try
            {
                while (true)
                {
                    var exit = _h.Exit(pid);
                    await Task.WhenAny(exit, Task.Delay(-1, ct));
                    ct.ThrowIfCancellationRequested();
                    await Task.Delay(_h.Grace, ct);
                    var next = _h.Processes().FirstOrDefault(p => p.Path != null && !GameLibrary.IsHelper(p.Path) && (g.Added ? string.Equals(p.Path, g.Exe, StringComparison.OrdinalIgnoreCase) : SafePath.Inside(p.Path, g.Folder)));
                    if (next == null) break;
                    pid = _pid = next.Pid;
                }
                End();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Log.Error("Modo Jogo: esperar o jogo", ex); End(); }
        }

        /// <summary>Só a placa de vídeo, que o Windows informa direto: ler os outros sensores usa um driver, e isso não combina com jogo.</summary>
        private async Task Heat(CancellationToken ct)
        {
            try
            {
                while (true)
                {
                    await Task.Delay(TimeSpan.FromSeconds(10), ct);
                    if (Now is { } n && _h.GpuHeat() is { } t && t > n.PeakGpu) n.PeakGpu = t;
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Log.Warn("Modo Jogo, temperatura: " + ex.Message); }
        }

        private void Prepare(GameInfo g, AppSettings s)
        {
            var did = new List<string>();
            void Try(string what, Action run) { try { run(); } catch (Exception ex) { Log.Error("Modo Jogo, " + what, ex); } }
            lock (_work)
            {
                if (Now == null) return;
                _state = new GameState();
                if (s.GamePower) Try("energia", () =>
                {
                    var now = _h.Plan();
                    if (_h.OnBattery() || now == Guid.Empty || _h.FastPlan(now) is not { } fast || fast == now) return;
                    _state.Plan = now.ToString();
                    SaveState(); // antes de trocar: se o app cair, o próximo sabe voltar
                    _h.SetPlan(fast);
                    did.Add("Plano de energia em Alto desempenho");
                });
                if (s.GameClose.Count > 0) Try("fechar programas", () =>
                {
                    var open = new HashSet<string>(_h.Processes().Where(p => p.Path != null).Select(p => p.Path!), StringComparer.OrdinalIgnoreCase);
                    foreach (var path in s.GameClose.Where(p => open.Contains(p) && !GameGuard.Covers(p) && !GameLibrary.IsLauncher(p)))
                    {
                        if (!_h.Close(path)) continue;
                        _state.Closed.Add(path);
                        did.Add(GameLibrary.NameOf(path) + " fechado");
                    }
                    if (!s.GameReopen) _state.Closed.Clear();
                });
                if (s.GameBackground) Try("segundo plano", () =>
                {
                    foreach (var p in _h.Processes().Where(p => MaySlow(p, s)))
                        if (_h.Slow(p.Pid, true)) _state.Slowed.Add(new SlowedProcess { Pid = p.Pid, Created = p.Created });
                    if (_state.Slowed.Count > 0) did.Add(Fmt.Count(_state.Slowed.Count, "processo de fundo segurado", "processos de fundo segurados"));
                });
                if (s.GameTimer) Try("relógio", () =>
                {
                    bool mine = !TimerService.Held;
                    if (!_h.FastClock(true)) return;
                    _state.Clock = mine;
                    did.Add("Relógio do Windows em alta precisão");
                });
                SaveState();
            }
            if (s.GameMemory) Try("memória", () =>
            {
                var r = _h.FreeMemory(s);
                lock (_gate) if (Now != null) Now.Freed = r.MemoryFreed;
                if (r.MemoryFreed > 50L << 20) did.Add(Fmt.Bytes(r.MemoryFreed) + " de memória liberados");
            });
            lock (_gate) if (Now != null) Now.Did = did;
        }

        private static readonly int Self = Process.GetCurrentProcess().Id, Session = Process.GetCurrentProcess().SessionId;

        /// <summary>Fica fora tudo que é do Windows, do jogo e da loja dele, de chamada, de gravação e o que a pessoa protegeu na otimização.</summary>
        private static bool MaySlow(ProcInfo p, AppSettings s) =>
            p.Pid > 4 && p.Pid != Self && p.Session == Session && p.Path != null && !ProcessService.IsCritical(p.Name) && !AutoCare.IsCallApp(p.Name) && !GameLibrary.IsLauncher(p.Name)
            && !SafePath.Inside(p.Path, Environment.GetFolderPath(Environment.SpecialFolder.Windows)) && !GameGuard.Covers(p.Path)
            && !s.BoostIgnore.Contains(p.Name, StringComparer.OrdinalIgnoreCase);

        /// <summary>A pessoa encerrou, talvez com o jogo ainda aberto.</summary>
        public void Stop() { _declined = _pid; End(); }

        /// <summary>A pessoa ligou o Modo Jogo de novo: vale até para o jogo que ela tinha encerrado.</summary>
        public void Allow() => _declined = 0;

        /// <summary>Termina a partida e volta o PC ao que era.</summary>
        public void End()
        {
            GameSession? done;
            lock (_gate)
            {
                if (Now == null) return;
                (done, Now, _pid, Manual) = (Now, null, 0, false);
                GameGuard.Game = null;
                _stop?.Cancel();
            }
            lock (_work) { Restore(_state); _state = new GameState(); }
            done.Minutes = Math.Max(0, (_h.Now().ToUniversalTime() - done.Date.ToUniversalTime()).TotalMinutes);
            Log.Info($"Modo Jogo: terminou {done.Name}, {done.Minutes:0} min");
            if (done.Minutes >= 1)
                lock (_gate)
                {
                    _log.Add(done);
                    if (_log.Count > 100) _log.RemoveRange(0, _log.Count - 100);
                    if (_logFile != null) try { Json.Save(_logFile, new GameLog { Items = _log }); } catch (Exception ex) { Log.Error("Gravar partidas", ex); }
                }
            Changed?.Invoke();
            if (done.Minutes >= 1) Finished?.Invoke(done);
        }

        private void Restore(GameState st)
        {
            void Try(string what, Action run) { try { run(); } catch (Exception ex) { Log.Error("Modo Jogo, voltar " + what, ex); } }
            Try("energia", () =>
            {
                // Se a pessoa escolheu outro plano durante o jogo, vale a escolha dela.
                if (Guid.TryParse(st.Plan, out var old) && _h.FastPlan(old) == _h.Plan()) _h.SetPlan(old);
            });
            Try("segundo plano", () =>
            {
                if (st.Slowed.Count == 0) return;
                var alive = _h.Processes().ToDictionary(p => p.Pid, p => p.Created);
                foreach (var x in st.Slowed) if (alive.TryGetValue(x.Pid, out var created) && created == x.Created) _h.Slow(x.Pid, false);
            });
            if (st.Clock) Try("relógio", () => _h.FastClock(false));
            Try("programas", () =>
            {
                if (st.Closed.Count == 0) return;
                var open = new HashSet<string>(_h.Processes().Where(p => p.Path != null).Select(p => p.Path!), StringComparer.OrdinalIgnoreCase);
                foreach (var path in st.Closed.Where(c => !open.Contains(c))) _h.Open(path);
            });
            if (_stateFile != null) try { File.Delete(_stateFile); } catch (Exception ex) { Log.Warn("Modo Jogo: " + ex.Message); }
        }

        /// <summary>Ao abrir: se o app caiu no meio de uma partida, volta agora o que ficou trocado.</summary>
        public void Recover()
        {
            if (_stateFile == null || !File.Exists(_stateFile)) return;
            var st = Json.Load<GameState>(_stateFile);
            if (st == null) { try { File.Delete(_stateFile); } catch (IOException) { } return; }
            st.Slowed ??= new(); st.Closed ??= new();
            Log.Warn("Modo Jogo: a última partida não terminou direito; voltando o que ficou trocado");
            st.Closed.Clear(); // quem ligou o PC de novo não quer vários programas abrindo
            lock (_work) Restore(st);
        }

        private void SaveState() { if (_stateFile != null) Json.Save(_stateFile, _state); }

        public void Forget() { lock (_gate) { _log.Clear(); if (_logFile != null) try { File.Delete(_logFile); } catch (IOException) { } } Changed?.Invoke(); }
    }

    /// <summary>
    /// O relógio interno do Windows acorda os programas em intervalos: 15,6 ms no normal, 0,5 ms no mais preciso. Do
    /// Windows 10 2004 em diante, o pedido de um programa só vale para ele mesmo, a não ser no Windows 11 com a opção global.
    /// </summary>
    public static class TimerService
    {
        private static bool _held;

        /// <summary>Em milissegundos: o de agora, o mais lento e o mais preciso. Nulo se o Windows não responder.</summary>
        public static (double Now, double Slowest, double Fastest)? Read()
        {
            try { return Native.NtQueryTimerResolution(out var slow, out var fast, out var now) == 0 ? (now / 10000d, slow / 10000d, fast / 10000d) : null; }
            catch (EntryPointNotFoundException) { return null; }
        }

        public static bool Held => _held;

        /// <summary>Pede ou devolve o relógio mais preciso.</summary>
        public static bool Hold(bool on)
        {
            if (on == _held || Read() is not { } r) return on == _held;
            var ok = Native.NtSetTimerResolution((uint)(r.Fastest * 10000), on, out _) == 0;
            if (ok) _held = on;
            return ok;
        }

        /// <summary>O pedido deste app vale para os outros programas neste Windows?</summary>
        public static bool ReachesOthers(WindowsVersion win, IRegistryStore reg) =>
            win.Build < 19041 || (win.Is11 && reg.GetInt(Hive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel", "GlobalTimerResolutionRequests") == 1);

        /// <summary>Mede de verdade: pede para dormir 1 ms várias vezes e devolve quanto demorou em média.</summary>
        public static double Sleep(int times = 40)
        {
            var t = new List<double>();
            for (int i = 0; i < times; i++) { var c = Stopwatch.StartNew(); Thread.Sleep(1); t.Add(c.Elapsed.TotalMilliseconds); }
            t.Sort();
            return t.Skip(times / 10).Take(times - times / 5).Average();
        }
    }
}
