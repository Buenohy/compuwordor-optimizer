using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using CMOptimizer.Core;
using CMOptimizer.Services;
using CMOptimizer.Views;
using Forms = System.Windows.Forms;

namespace CMOptimizer
{
    /// <summary>
    /// O que roda com a janela fechada: ícone ao lado do relógio, otimização automática, avisos e a barra da área de trabalho.
    /// </summary>
    public sealed class Background : IDisposable
    {
        private readonly DispatcherTimer _timer = new() { Interval = AutoCare.Beat };
        /// <summary>Só anda enquanto algum programa está com prioridade menor, para devolver assim que ele vem para a frente.</summary>
        private readonly DispatcherTimer _front = new() { Interval = TimeSpan.FromSeconds(3) };
        private static AutoCare Care => AppServices.Current.Care;
        private Forms.NotifyIcon? _tray;
        private TrayPanel? _panel;
        private int _panelClosed = Environment.TickCount - 10_000;
        private DesktopBar? _bar;
        private readonly Hotkey _hotkey = new();
        private Native.WinEventProc? _frontProc;
        private IntPtr _frontHook;
        private int _frontTurn;
        private DateTime _startupNext, _tempNext, _updateNext;
        private Action? _onBalloon;

        public void Start()
        {
            using (var s = Application.GetResourceStream(new Uri("/CMOptimizer;component/Assets/cmoptimizer.ico", UriKind.Relative))!.Stream)
                _tray = new Forms.NotifyIcon { Icon = new System.Drawing.Icon(s, Forms.SystemInformation.SmallIconSize), Text = "Compuword Optimizer", Visible = true };
            // Um clique, com qualquer botão, abre o painel; dois abrem o app.
            _tray.MouseClick += (_, e) => TogglePanel(Forms.Control.MousePosition);
            _tray.MouseDoubleClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) { _panel?.Close(); App.Current.ShowShell(null); } };
            _tray.BalloonTipClicked += (_, _) => _onBalloon?.Invoke();

            try { AutoStart.FixPath(AppServices.Current.Registry); } catch (Exception ex) { Log.Warn("Início automático: " + ex.Message); }
            var scan = AppServices.Current.VirusTotal;
            scan.ProgramChanged += p => { if (p.State == VtState.Done && p.Report?.Hits > 3) Later(() => Notify("VirusTotal acusou um programa", $"{p.Title}: {p.Report!.Hits} de {p.Report.Engines} antivírus. Clique para ver.", () => App.Current.ShowShell("virustotal"))); };
            scan.StateChanged += () => { if (scan.Phase == VtPhase.Idle && scan.Finished != null && App.Current.Shell?.IsActive != true) Later(() => Notify("Conferência dos processos terminada", scan.Summary() + ".", () => App.Current.ShowShell("virustotal"))); };
            Care.News += n => Later(() => Notify(n.Title, n.Text, () => App.Current.ShowShell(n.Page)));
            var game = AppServices.Current.Game;
            _ = Task.Run(game.Recover);
            game.Changed += () => Later(ShowStatus);
            game.Started += g => Later(() =>
            {
                Sounds.Play(Sounds.GameOn);
                if (AppSettings.Current.NoticeGame) Notify("Modo Jogo ligado", (game.Manual ? "PC preparado. Ele volta ao normal quando você desligar." : g.Name + ": PC preparado. Ele volta ao normal quando o jogo fechar."), () => App.Current.ShowShell("jogo/jogos"));
            });
            game.Finished += g => Later(() =>
            {
                Sounds.Play(Sounds.GameOff);
                if (AppSettings.Current.NoticeGame) Notify("Fim de jogo", $"{g.Name}: {Fmt.Duration(TimeSpan.FromMinutes(g.Minutes))}." + (g.PeakGpu > 0 ? $" A placa de vídeo chegou a {HeatReading.Text(g.PeakGpu)}." : "") + " O PC voltou ao normal.", () => App.Current.ShowShell("jogo/jogos"));
            });
            Care.Changed += () => Later(ShowStatus);
            _front.Tick += (_, _) => { Care.CheckFront(); if (!Care.AnySlowed) _front.Stop(); };
            Sync();
            WatchGames();
            SetHotkey(AppSettings.Current.Hotkey);
            var now = DateTime.Now;
            (_startupNext, _tempNext, _updateNext) = (now.AddMinutes(10), now.AddMinutes(5), now.AddHours(6));
            _timer.Tick += async (_, _) => { try { await Beat(); } catch (Exception ex) { Log.Error("Tarefa de fundo", ex); } };
            _timer.Start();
            _ = Task.Delay(5000).ContinueWith(_ => CheckStartup(), TaskScheduler.Default);
        }

        private static void Later(Action run) => Application.Current?.Dispatcher.BeginInvoke(run);

        // ---------- painel ao lado do relógio ----------

        /// <summary>Clicar de novo no ícone fecha o painel. O próprio clique já tira o foco dele, então a conta é pelo tempo.</summary>
        private void TogglePanel(System.Drawing.Point at)
        {
            if (_panel != null) { _panel.Close(); return; }
            if (unchecked(Environment.TickCount - _panelClosed) < 350) return;
            try
            {
                _panel = new TrayPanel();
                _panel.Closed += (_, _) => { _panel = null; _panelClosed = Environment.TickCount; };
                _panel.ShowAt(at);
            }
            catch (Exception ex) { _panel = null; Log.Error("Painel ao lado do relógio", ex); App.Current.ShowShell(null); }
        }

        /// <summary>Abre o painel sem clique, no canto onde fica o relógio.</summary>
        internal void ShowPanel()
        {
            var a = Forms.Screen.PrimaryScreen.WorkingArea;
            TogglePanel(new System.Drawing.Point(a.Right - 60, a.Bottom));
        }

        public void SetCare(bool on)
        {
            var s = AppSettings.Current;
            s.SmartBoost = on;
            s.Save();
            if (!on) Care.Release();
            Sync();
            App.Current.Shell?.CurrentPage?.OnShow(null);
        }

        // ---------- atalho global ----------

        /// <summary>Troca o atalho que mostra ou esconde a janela. Falso quando outro programa já usa a combinação.</summary>
        public bool SetHotkey(string combo) => _hotkey.Set(combo, () =>
        {
            if (App.Current.Shell is { IsActive: true } w) w.Close();
            else App.Current.ShowShell(null);
        });

        // ---------- Modo Jogo ----------

        public void SetGameMode(bool on)
        {
            var s = AppSettings.Current;
            s.GameMode = on;
            s.Save();
            var game = AppServices.Current.Game;
            if (on) { FirstSteps.Done("jogo"); game.Allow(); }
            if (!on && game.Now != null && !game.Manual) Task.Run(game.Stop);
            WatchGames();
            App.Current.Shell?.CurrentPage?.OnShow(null);
        }

        /// <summary>O Windows avisa a cada troca de janela, e só então o app olha se é um jogo. Desligado, nem isso.</summary>
        private void WatchGames()
        {
            bool on = AppSettings.Current.GameMode;
            if (on && _frontHook == IntPtr.Zero)
            {
                _frontProc = (_, _, _, _, _, _, _) => LookAtFront();
                _frontHook = Native.SetWinEventHook(3, 3, IntPtr.Zero, _frontProc, 0, 0, 2 /* menos este app */);
                var s = AppSettings.Current;
                Task.Run(() => AppServices.Current.Game.Library.Read(s));
                LookAtFront();
            }
            else if (!on && _frontHook != IntPtr.Zero) { Native.UnhookWinEvent(_frontHook); _frontHook = IntPtr.Zero; _frontProc = null; }
        }

        /// <summary>Alguns jogos só ocupam a tela segundos depois de abrir: olha na hora e mais duas vezes.</summary>
        private async void LookAtFront()
        {
            int turn = ++_frontTurn;
            try
            {
                foreach (var wait in new[] { 600, 5000, 15000 })
                {
                    await Task.Delay(wait);
                    var s = AppSettings.Current;
                    if (turn != _frontTurn || !s.GameMode || AppServices.Current.Game.Now != null) return;
                    var (pid, path) = ProcessService.Front();
                    await AppServices.Current.Game.OnFront(pid, path, ScreenWatch.Game(), s);
                }
            }
            catch (Exception ex) { Log.Error("Procurar jogo", ex); }
        }

        /// <summary>Acerta o ícone e a barra com as configurações.</summary>
        public void Sync()
        {
            ShowStatus();
            SyncBar();
        }

        /// <summary>Texto que aparece com o mouse em cima do ícone (o Windows aceita até 63 letras).</summary>
        private void ShowStatus()
        {
            if (_tray == null) return;
            var m = Care.Memory.Total > 0 ? Care.Memory : MemoryInfo.Read();
            _tray.Text = $"Compuword Optimizer: memória em {Fmt.Percent(m.UsedFraction)}" + (AppServices.Current.Game.Now != null ? ", Modo Jogo ligado" : AppSettings.Current.SmartBoost ? "" : ", automático desligado");
            if (Care.AnySlowed && !_front.IsEnabled) _front.Start();
        }

        /// <summary>Mostra ou esconde a barra da área de trabalho conforme a configuração.</summary>
        public void SyncBar()
        {
            bool on = AppSettings.Current.DesktopBar;
            if (on && _bar == null) { _bar = new DesktopBar(); _bar.Closed += (_, _) => _bar = null; _bar.Show(); }
            else if (!on && _bar != null) _bar.Close();
        }

        public void Notify(string title, string text, Action? click = null)
        {
            var s = AppSettings.Current;
            if (!s.Notices || (s.NoticeQuiet && ScreenWatch.FullScreen())) return;
            _onBalloon = click;
            _tray?.ShowBalloonTip(6000, title, text.Length > 250 ? text.Substring(0, 250) : text, Forms.ToolTipIcon.None);
        }

        private async Task Beat()
        {
            var s = AppSettings.Current;
            var now = DateTime.Now;
            await Care.Tick(s);

            // Sem a limpeza automática, pelo menos avisa.
            if (s.WarnTemp && !(s.SmartBoost && s.CareTemp) && now >= _tempNext)
            {
                _tempNext = now.AddHours(1);
                var size = await Task.Run(() => CareCleaner.MeasureTemp(CancellationToken.None));
                if (size > 1L << 30) { _tempNext = now.AddHours(24); Notify("Hora de uma limpeza", $"Há {Fmt.Bytes(size)} de arquivos temporários.", () => App.Current.ShowShell("limpeza")); }
            }

            if (now >= _startupNext) { _startupNext = now.AddMinutes(10); await Task.Run(CheckStartup); }

            // Na bandeja o app fica dias aberto: procura versão nova a cada 6 horas.
            if (now >= _updateNext) { _updateNext = now.AddHours(6); if (s.AutoUpdate) await App.Current.CheckForUpdate(); }
        }

        /// <summary>Compara a inicialização com a última lista conhecida e avisa se alguém entrou.</summary>
        private void CheckStartup()
        {
            try
            {
                var now = AppServices.Current.Startup.Apps().Where(a => a.Enabled && !a.Command.Has("CMOptimizer")).ToList();
                var known = Json.Load<List<string>>(AppPaths.StartupSnapshotFile);
                Json.Save(AppPaths.StartupSnapshotFile, now.Select(a => a.Id).ToList());
                if (known == null || !AppSettings.Current.WarnNewStartup) return; // primeira vez: só memoriza
                var fresh = now.Where(a => !known.Contains(a.Id)).ToList();
                if (fresh.Count == 0) return;
                var text = fresh.Count == 1 ? $"{fresh[0].Name} vai abrir junto com o Windows." : $"{fresh.Count} programas novos vão abrir junto com o Windows: {string.Join(", ", fresh.Take(3).Select(f => f.Name))}.";
                Application.Current?.Dispatcher.BeginInvoke(new Action(() => Notify("Novo programa na inicialização", text + " Clique para ver.", () => App.Current.ShowShell("inicializacao"))));
            }
            catch (Exception ex) { Log.Error("Vigiar inicialização", ex); }
        }

        public void Dispose()
        {
            _timer.Stop();
            _front.Stop();
            _panel?.Close();
            _hotkey.Dispose();
            if (_frontHook != IntPtr.Zero) { Native.UnhookWinEvent(_frontHook); _frontHook = IntPtr.Zero; }
            AppServices.Current.Game.End();
            Care.Release();
            AppServices.Current.SystemCheck.Stop();
            AppServices.Current.VirusTotal.Stop();
            AppServices.Current.Drivers.Stop();
            AppServices.Current.Heat.Close();
            _bar?.Close();
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); _tray = null; }
        }
    }
}
