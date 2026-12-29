using System;
using System.Diagnostics;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Threading;
using CMOptimizer.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer
{
    public partial class App : Application
    {
        private const string InstanceName = @"Local\CMOptimizer.Instancia";
        private const string ShowName = @"Local\CMOptimizer.Mostrar";
        private const string CloseName = @"Local\CMOptimizer.Fechar";
        private const string StartedName = @"Local\CMOptimizer.VersaoNovaAberta";
        private Mutex? _single;
        private Background? _background;
        private bool _leaving;
        /// <summary>O aviso de "Sempre abrir como administrador" já apareceu para esta abertura da janela.</summary>
        private bool _asked;

        public new static App Current => (App)Application.Current;
        public MainWindow? Shell { get; private set; }
        public Background Background => _background!;

        /// <summary>Mantém a bancada ligada quando o app reabre (como administrador ou na versão nova).</summary>
        internal static string BenchFlag => Views.BenchPage.Enabled ? " --bancada" : "";

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            var args = e.Args;
            string? Arg(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }

            Thread.CurrentThread.CurrentCulture = Thread.CurrentThread.CurrentUICulture = Fmt.Culture;
            System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = Fmt.Culture;
            FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(XmlLanguage.GetLanguage("pt-BR")));

            DispatcherUnhandledException += OnUiError;
            AppDomain.CurrentDomain.UnhandledException += (_, x) => Log.Error("Erro fatal", x.ExceptionObject as Exception);
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, x) => { Log.Error("Tarefa com erro", x.Exception); x.SetObserved(); };

            Web.Prepare(WindowsVersion.Current);

            // Troca de versão num programa instalado para todos: roda como administrador, sem janela.
            if (Arg(Updater.SwapSwitch) is { } folder)
            {
                Shutdown(Updater.SwapFrom(folder, AppPaths.Exe, Compuword.UpdateKey, System.Reflection.Assembly.GetExecutingAssembly().GetName().Version));
                return;
            }

            // O instalador pede para o app aberto fechar antes de trocar ou remover os arquivos.
            if (args.Contains("--fechar")) { AskToClose(); Shutdown(); return; }

            // Processo auxiliar que lê os sensores de temperatura enquanto a página está aberta.
            if (Arg(SensorProcess.Switch) is { } parts)
            {
                System.Threading.Tasks.Task.Run(() => SensorProcess.Serve(parts)).ContinueWith(_ => Dispatcher.BeginInvoke(new Action(Shutdown)));
                return;
            }

            // Processo auxiliar do suporte: trabalha sem janela e termina.
            if (Arg(SupportSession.HelperSwitch) is { } pipe)
            {
                System.Threading.Tasks.Task.Run(() => SupportSession.Helper(pipe)).ContinueWith(_ => Dispatcher.BeginInvoke(new Action(Shutdown)));
                return;
            }

            // No Windows de 64 bits, um programa de 32 enxerga só parte dos arquivos e do Registro.
            if (IntPtr.Size == 4 && Environment.Is64BitOperatingSystem)
            {
                MessageBox.Show("Este é o Compuword Optimizer x32, para Windows de 32 bits.\n\nNeste PC, use o Compuword Optimizer x64.", "Compuword Optimizer", MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }

            // Reaberto como administrador: espera a instância comum terminar de fechar.
            if (int.TryParse(Arg("--espera"), out var old))
                try { using var p = Process.GetProcessById(old); p.WaitForExit(8000); } catch (ArgumentException) { }

            var settings = AppSettings.Current;
            var quiet = args.Contains("--bandeja");
            Views.BenchPage.Enabled = args.Contains("--bancada"); // página da bancada: só os técnicos abrem assim
            // A entrada de início pode ser do instalador, igual para todos deste PC; quem desligou não quer o app aberto.
            if (quiet && !args.Contains("--atualizado") && settings.Revision >= 2 && !settings.StartWithWindows) { Shutdown(); return; }

            if (!args.Contains("--fotos") && !BecomeSingle(!quiet)) { Shutdown(); return; }

            _asked = !quiet; // na bandeja, a pergunta fica para quando a janela abrir
            if (settings.AlwaysAdmin && !Elevation.IsAdmin && !quiet && !args.Contains("--comum") && !args.Contains("--espera") && !args.Contains("--fotos"))
            {
                _single?.ReleaseMutex(); _single?.Dispose(); _single = null;
                if (Elevation.RestartAsAdmin("--pagina " + (Arg("--pagina") ?? "inicio") + BenchFlag)) { Shutdown(); return; }
                BecomeSingle(true); // a pessoa cancelou o aviso: segue no modo comum
            }

            Log.Info($"Compuword Optimizer {AppPaths.Version} {AppPaths.Arch} em {AppServices.Current.Windows.Name} ({AppServices.Current.Windows.FullBuild}), administrador: {Elevation.IsAdmin}");
            Theme.Apply(settings.Theme);
            Theme.FollowSystem();
            Layout.Apply(false);

            if (args.Contains("--fotos")) { Snapshots.Run(Arg("--fotos")!, Arg("--tema"), Arg("--so")); return; }

            AutoCare.Introduce(settings, AppServices.Current.Registry, AppPaths.Exe);
            _background = new Background();
            _background.Start();
            if (quiet) System.Threading.Tasks.Task.Delay(TimeSpan.FromMinutes(1)).ContinueWith(_ => Dispatcher.BeginInvoke(new Action(Slim)));
            else ShowShell(Views.BenchPage.Enabled ? "bancada" : Arg("--pagina") is { } page && page != "inicio" ? page : null); // no início, a apresentação pode entrar na frente
            _ = KeepUpdated(Arg("--atualizado"), args.Contains("--versao-desfeita"));
        }

        // ---------- atualização do app ----------

        /// <summary>Ao abrir: termina uma troca que acabou de acontecer ou procura uma versão nova.</summary>
        private async System.Threading.Tasks.Task KeepUpdated(string? from, bool undone)
        {
            try
            {
                // Quando a tela terminar de desenhar, avisa a versão anterior de que esta abriu bem.
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                if (from != null)
                {
                    try { using var ok = EventWaitHandle.OpenExisting(StartedName); ok.Set(); } catch (Exception ex) { Log.Warn("Avisar a versão anterior: " + ex.Message); }
                    Log.Info($"Atualizado da versão {from} para a {AppPaths.Version}");
                    if (Shell != null) Shell.Toast("Compuword Optimizer atualizado para a versão " + AppPaths.Version + ".");
                    else Notify("Compuword Optimizer atualizado", "Agora na versão " + AppPaths.Version + ".");
                }
                if (undone) Shell?.Toast("A versão nova não abriu neste PC, então o Compuword Optimizer voltou para a " + AppPaths.Version + ".", "warning.fill", "Attention");
                await System.Threading.Tasks.Task.Delay(from != null ? 4000 : 1000);
                await System.Threading.Tasks.Task.Run(TidyUp);
                if (from == null && !undone && AppSettings.Current.AutoUpdate) await CheckForUpdate();
            }
            catch (Exception ex) { Log.Error("Atualização do app", ex); }
        }

        /// <summary>Apaga o que a troca deixou e acerta o nome do programa portátil, com quem o abre: o início com o Windows e os atalhos.</summary>
        private static void TidyUp()
        {
            SelfUpdate.Clean(AppPaths.Exe, AppPaths.Updates);
            string before = AppPaths.Exe, now = SelfUpdate.TakeName(before, AppPaths.Version);
            if (now == before) return;
            AppPaths.Exe = now;
            AutoStart.FixPath(AppServices.Current.Registry);
            Shortcuts.Follow(before, now);
        }

        /// <summary>Procura, baixa e troca. Só reabre sozinho se a pessoa ainda não começou a usar a janela e nada estiver rodando.</summary>
        internal async System.Threading.Tasks.Task CheckForUpdate()
        {
            var u = AppServices.Current.Updater;
            await u.Run(AppSettings.Current.BadVersion);
            if (u.Phase != UpdatePhase.Ready || Shell is { Touched: true } || Busy) return; // a barra na janela oferece reabrir
            Shell?.Toast($"Atualizando para a versão {u.Found!.Version}. O Compuword Optimizer reabre em seguida.", "arrows-clockwise", "Accent");
            await System.Threading.Tasks.Task.Delay(Shell == null ? 0 : 1800);
            if (Shell is not { Touched: true } && !Busy) RestartUpdated();
        }

        private static bool Busy => AppServices.Current is var s && (s.SystemCheck.Busy || s.VirusTotal.Phase != VtPhase.Idle || s.Support.Busy);

        /// <summary>Fecha esta versão e abre a nova, que já está no lugar. Se a nova fechar com erro logo ao abrir, volta para esta.</summary>
        internal void RestartUpdated()
        {
            var version = AppServices.Current.Updater.Found?.Version;
            var args = (Shell == null ? "--bandeja" : "--pagina " + Shell.Address) + BenchFlag + " --comum --atualizado " + AppPaths.Version;
            AppSettings.Current.Save();
            _background?.Dispose();
            Shell?.Hide();
            _leaving = true;
            _single?.Dispose(); // deixa a nova ser a única aberta
            _single = null;
            var ok = new EventWaitHandle(false, EventResetMode.ManualReset, StartedName);
            Process p;
            try { p = Process.Start(new ProcessStartInfo(AppPaths.Exe, args) { UseShellExecute = false })!; }
            catch (Exception ex) { Log.Error("Abrir a versão nova", ex); GoBack(version); return; }
            System.Threading.Tasks.Task.Run(() =>
            {
                for (int i = 0; i < 120; i++) // até 30 segundos
                {
                    if (ok.WaitOne(0)) return true;
                    if (p.WaitForExit(250)) return ok.WaitOne(0);
                }
                return true; // PC lento: está aberta, só demorou
            }).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() => { if (t.Result) Shutdown(); else GoBack(version); })));
        }

        private void GoBack(string? version)
        {
            Log.Error($"A versão {version} fechou ao abrir. Voltando para a {AppPaths.Version}.");
            if (SelfUpdate.Undo(AppPaths.Exe))
            {
                SelfUpdate.NoteVersion(AppPaths.Exe, AppPaths.Version);
                AppSettings.Current.BadVersion = version;
                AppSettings.Current.Save();
                try { Process.Start(new ProcessStartInfo(AppPaths.Exe, "--comum --versao-desfeita") { UseShellExecute = false })?.Dispose(); } catch (Exception ex) { Log.Error("Reabrir a versão anterior", ex); }
            }
            Shutdown();
        }

        /// <summary>Só um Compuword Optimizer aberto por vez: o segundo chama a janela do primeiro, menos quando era para abrir quieto.</summary>
        private bool BecomeSingle(bool call, bool again = false)
        {
            // Aberto a todos os níveis: uma instância comum precisa enxergar a que já roda como administrador.
            var everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
            var rules = new MutexSecurity();
            rules.AddAccessRule(new MutexAccessRule(everyone, MutexRights.FullControl, AccessControlType.Allow));
            bool first;
            try { _single = new Mutex(true, InstanceName, out first, rules); }
            catch (UnauthorizedAccessException) { first = false; }
            if (!first)
            {
                if (!call) { _single?.Dispose(); _single = null; return false; }
                // Uma cópia mais velha, às vezes de outra pasta, continua ao lado do relógio: mostrar a janela dela faria
                // parecer que nada mudou. Ela fecha e esta assume.
                if (!again && OlderIsOpen()) { _single?.Dispose(); _single = null; Log.Info("Uma versão mais velha estava aberta: pedindo para fechar"); AskToClose(); return BecomeSingle(call, true); }
                AllowSetForegroundWindow(-1); // deixa a outra janela vir para a frente
                try { using var ev = EventWaitHandle.OpenExisting(ShowName, EventWaitHandleRights.Modify); ev.Set(); }
                catch (Exception ex) { Log.Warn("Outra instância: " + ex.Message); MessageBox.Show("O Compuword Optimizer já está aberto. Procure o ícone dele ao lado do relógio.", "Compuword Optimizer"); }
                _single?.Dispose();
                _single = null;
                return false;
            }
            var eventRules = new EventWaitHandleSecurity();
            eventRules.AddAccessRule(new EventWaitHandleAccessRule(everyone, EventWaitHandleRights.FullControl, AccessControlType.Allow));
            var calls = new WaitHandle[]
            {
                new EventWaitHandle(false, EventResetMode.AutoReset, ShowName, out _, eventRules),
                new EventWaitHandle(false, EventResetMode.AutoReset, CloseName, out _, eventRules)
            };
            var t = new Thread(() =>
            {
                while (true)
                {
                    bool close = WaitHandle.WaitAny(calls) == 1;
                    Dispatcher.BeginInvoke(new Action(() => { if (close) Quit(); else ShowShell(null); }));
                }
            }) { IsBackground = true, Name = "chamados" };
            t.Start();
            return true;
        }

        private static bool OlderIsOpen()
        {
            try { return ProcessService.RunningPaths().Any(p => System.IO.Path.GetFileName(p).StartsWith("CMOptimizer", StringComparison.OrdinalIgnoreCase) && AppPaths.IsOlder(p)); }
            catch (Exception ex) { Log.Warn("Versão aberta: " + ex.Message); return false; }
        }

        private static void AskToClose()
        {
            try
            {
                using (var ev = EventWaitHandle.OpenExisting(CloseName, EventWaitHandleRights.Modify)) ev.Set();
                for (int i = 0; i < 50; i++) // até 10 segundos
                {
                    Thread.Sleep(200);
                    try { using var m = Mutex.OpenExisting(InstanceName, MutexRights.Synchronize); }
                    catch (WaitHandleCannotBeOpenedException) { return; }
                }
            }
            catch (WaitHandleCannotBeOpenedException) { } // não estava aberto
            catch (UnauthorizedAccessException ex) { Log.Warn("Pedir para fechar: " + ex.Message); }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int pid);

        public void ShowShell(string? page)
        {
            if (_leaving) return; // a versão nova já está abrindo
            if (Shell == null)
            {
                // Quem abre com o Windows abre no modo comum; a escolha de ser sempre administrador vale ao mostrar a janela.
                if (AppSettings.Current.AlwaysAdmin && !Elevation.IsAdmin && !_asked && Elevation.RestartAsAdmin("--pagina " + (page ?? "inicio") + BenchFlag)) { Quit(); return; }
                Shell = new MainWindow();
                Shell.Closed += (_, _) => { Shell = null; _asked = false; Slim(); };
                Shell.Show();
            }
            if (page != null) Shell.Go(page);
            if (Shell.WindowState == WindowState.Minimized) Shell.WindowState = WindowState.Normal;
            Shell.Show();
            Shell.Activate();
            if (!AppSettings.Current.WelcomeSeen && page == null) Shell.Welcome();
            else ExplainCare();
        }

        /// <summary>Uma vez só: conta que o app passou a ficar aberto, abre com o Windows e como encerrar.</summary>
        private void ExplainCare()
        {
            var s = AppSettings.Current;
            if (s.CareIntroSeen || !s.SmartBoost || Shell == null) return;
            s.CareIntroSeen = true;
            s.Save();
            _ = Shell.Ask("O Compuword Optimizer cuida do PC sozinho",
                "Ele fica ao lado do relógio, abre com o Windows e age quando a memória, os temporários ou o disco passam do limite. Os limites ficam em Automático.\n\nFechar a janela não encerra o app: para isso, clique no ícone dele e escolha Sair.",
                "Entendi", false, null, null);
        }

        /// <summary>A janela fechou e o app continua. Na primeira vez, mostra onde ele ficou.</summary>
        public void StayInTray()
        {
            var s = AppSettings.Current;
            if (!s.TrayHintSeen)
            {
                s.TrayHintSeen = true;
                Notify("O Compuword Optimizer continua aqui", (s.SmartBoost ? "Ele segue cuidando do PC. " : "") + "Clique neste ícone para ver a memória e o processador, abrir o app ou sair.");
            }
            s.Save();
        }

        /// <summary>Na bandeja, sem janela, o app devolve a memória que a tela usava.</summary>
        private void Slim() => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (Shell != null) return;
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Native.EmptyWorkingSet(Native.GetCurrentProcess());
        }), DispatcherPriority.ApplicationIdle);

        /// <summary>Aviso do Windows, ao lado do relógio; serve também com a janela fechada.</summary>
        public void Notify(string title, string text) => _background?.Notify(title, text);

        public void Quit()
        {
            _background?.Dispose();
            AppSettings.Current.Save();
            Shutdown();
        }

        /// <summary>Qualquer caminho de saída passa por aqui: as conexões da bancada caem junto.</summary>
        protected override void OnExit(ExitEventArgs e)
        {
            Views.BenchPage.Shutdown();
            base.OnExit(e);
        }

        private void OnUiError(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            Log.Error("Erro na tela", e.Exception);
            e.Handled = true;
            if (Snapshots.Running) { Snapshots.Fail(e.Exception); return; }
            if (Shell is { IsLoaded: true } w) w.Toast("Algo deu errado: " + e.Exception.GetBaseException().Message, "warning.fill", "Attention");
            else MessageBox.Show("Algo deu errado: " + e.Exception.GetBaseException().Message, "Compuword Optimizer", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
