using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using CMOptimizer.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;
using CMOptimizer.Views;

namespace CMOptimizer
{
    public partial class MainWindow : Window
    {
        private readonly Dictionary<string, PageBase> _pages = new();
        private readonly DispatcherTimer _toast = new();
        private TaskCompletionSource<bool>? _dialog;
        private IInputElement? _focusBefore;

        public string Page { get; private set; } = "";
        /// <summary>A pessoa já clicou ou digitou algo desde que a janela abriu.</summary>
        internal bool Touched { get; private set; }

        public MainWindow()
        {
            InitializeComponent();
            Shape(WantsCompact(AppSettings.Current, SystemParameters.WorkArea.Size));
            StartSize();
            StartPlace();
            SiteLink.Content = Compuword.SiteName;
            RailSite.ToolTip = Compuword.SiteName;
            AdminButton.Visibility = RailAdmin.Visibility = Elevation.IsAdmin ? Visibility.Collapsed : Visibility.Visible;
            // A Bancada é dos técnicos: sem --bancada, o item sai dos menus e o endereço fica desconhecido.
            if (!BenchPage.Enabled) { Nav.Children.Remove(NavBench); RailTop.Children.Remove(RailBench); }
            _toast.Tick += (_, _) => { _toast.Stop(); ToastBox.Visibility = Visibility.Collapsed; };
            SourceInitialized += (_, _) =>
            {
                Theme.StyleWindow(this);
                HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(Hook);
                AllowMaximize(!Layout.IsCompact);
            };
            Theme.Changed += OnTheme;
            AppServices.Current.Tweaks.PendingChanged += ShowPending;
            AppServices.Current.Updater.Changed += ShowUpdate;
            PreviewMouseDown += (_, e) =>
            {
                Touched = true;
                if (e.ChangedButton == System.Windows.Input.MouseButton.XButton1) e.Handled = Back();
                // Clique em área que não toma foco (fundo da página) não dispara o LostKeyboardFocus
                // da caixa de pesquisa: recolhe a lista aqui. Cliques no popup também passam por este
                // handler, e fechar já no MouseDown engoliria o clique no resultado (que abre no MouseUp).
                if (SearchPop.IsOpen && !SearchBox.IsMouseOver && SearchPop.Child?.IsMouseOver != true) CloseSearch();
            };
            PreviewKeyDown += (_, e) =>
            {
                Touched = true;
                if (e.Key == System.Windows.Input.Key.System && e.SystemKey == System.Windows.Input.Key.Left && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Alt) e.Handled = Back();
                if (e.Key == System.Windows.Input.Key.F && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control && !Layout.IsCompact && !Dialog.IsVisible && !WelcomeBox.IsVisible)
                {
                    SearchBox.Focus();
                    SearchBox.SelectAll();
                    SearchReopen(); // a caixa já podia estar focada: o foco sozinho não reabriria
                    e.Handled = true;
                }
            };
            // O popup da pesquisa não acompanha a janela: fecha ao mover, minimizar ou trocar de app.
            Deactivated += (_, _) => CloseSearch();
            LocationChanged += (_, _) => CloseSearch();
            Closed += (_, _) => { AppServices.Current.Live.WindowAsleep = false; Theme.Changed -= OnTheme; AppServices.Current.Tweaks.PendingChanged -= ShowPending; AppServices.Current.Updater.Changed -= ShowUpdate; CurrentPage?.OnHide(); };
            StateChanged += (_, _) => { FitMaximized(); AppServices.Current.Live.WindowAsleep = WindowState == WindowState.Minimized; };
            Loaded += (_, _) => { if (_here.Length == 0) Open("inicio"); ShowPending(); ShowUpdate(); };
        }

        private void OnTheme() => Theme.StyleWindow(this);

        // ---------- páginas ----------

        private IEnumerable<RadioButton> NavItems => Nav.Children.OfType<RadioButton>().Concat(NavBottom.Children.OfType<RadioButton>());
        private IEnumerable<RadioButton> RailItems => RailTop.Children.OfType<RadioButton>().Concat(RailBottom.Children.OfType<RadioButton>());

        /// <summary>Endereço aberto, com a aba: "armazenamento/duplicados".</summary>
        private string _here = "";
        /// <summary>De onde a pessoa veio, para a seta de voltar da janela compacta.</summary>
        private readonly Stack<string> _back = new();
        private bool _syncing;

        internal PageBase? CurrentPage { get; private set; }

        /// <summary>Endereço para reabrir o app na mesma página.</summary>
        internal string Address => _here.Length > 0 ? _here : "inicio";

        /// <summary>Abre uma página: "limpeza" ou "armazenamento/duplicados".</summary>
        public void Go(string address)
        {
            if (Layout.IsCompact && _here.Length > 0 && _here != address) _back.Push(_here);
            HideWelcome(); // quem veio do painel ou de um aviso quer ver a página; a apresentação volta na próxima abertura
            Open(address);
        }

        private void NavChecked(object sender, RoutedEventArgs e)
        {
            if (_syncing) return;
            var item = (RadioButton)sender;
            item.BringIntoView(); // em janela baixa, o menu rola
            Open((string)item.CommandParameter);
        }

        /// <summary>No menu compacto, clicar de novo no mesmo ícone volta para o começo do grupo.</summary>
        private void RailClick(object sender, RoutedEventArgs e)
        {
            _back.Clear();
            var home = PageGroups.HomeOf((string)((RadioButton)sender).CommandParameter);
            if (home != _here) Open(home);
        }

        private void BackExecuted(object sender, System.Windows.Input.ExecutedRoutedEventArgs e) => Back();

        private bool Back()
        {
            if (!Layout.IsCompact || !Ui.GetCanBack(Host) || Dialog.IsVisible || WelcomeBox.IsVisible) return false;
            Open(_back.Count > 0 ? _back.Pop() : PageGroups.HomeOf(PageGroups.RailOf(_here)));
            return true;
        }

        private void Open(string address)
        {
            CloseSearch();
            if (address == "ferramentas/virustotal") address = "virustotal"; // onde a conferência ficava até a versão 1.2
            if (!Layout.IsCompact) address = PageGroups.ForFull(address);
            var parts = address.Split('/');
            var id = parts[0];
            var known = id == "grupo" ? PageGroups.Find(parts.Last()) != null : NavItems.Any(i => (string)i.CommandParameter == id);
            if (!known) { Log.Warn("Página desconhecida: " + address); if (_here.Length > 0) return; address = id = "inicio"; parts = new[] { id }; }

            // A tela inicial é a única página com um desenho para cada janela.
            var key = id == "inicio" && Layout.IsCompact ? "inicio-compacto" : id;
            if (!_pages.TryGetValue(key, out var page)) _pages[key] = page = Create(key);
            if (page != CurrentPage) CurrentPage?.OnHide();
            CurrentPage = page;
            Page = id;
            _here = address;

            _syncing = true;
            var rail = PageGroups.RailOf(address);
            foreach (var i in NavItems) if ((string)i.CommandParameter == id) i.IsChecked = true;
            foreach (var i in RailItems) if ((string)i.CommandParameter == rail) i.IsChecked = true;
            _syncing = false;

            Ui.SetCanBack(Host, Layout.IsCompact && (_back.Count > 0 || PageGroups.HomeOf(rail) != address));
            Host.Content = page;
            page.OnShow(parts.Length > 1 ? parts[1] : null);
        }

        private static PageBase Create(string id) => id switch
        {
            "inicio" => new HomePage(),
            "inicio-compacto" => new CompactHomePage(),
            "grupo" => new GroupPage(),
            "saude" => new HealthPage(),
            "temperatura" => new HeatPage(),
            "automatico" => new CarePage(),
            "processos" => new ProcessesPage(),
            "inicializacao" => new StartupPage(),
            "ajustes" => new TweaksPage(),
            "limpeza" => new CleanupPage(),
            "armazenamento" => new StoragePage(),
            "aplicativos" => new AppsPage(),
            "atualizacoes" => new UpdatePage(),
            "drivers" => new DriversPage(),
            "seguranca" => new SecurityPage(),
            "virustotal" => new VirusTotalPage(),
            "turbo" => new TurboPage(),
            "jogo" => new GamePage(),
            "apps" => new TunerPage(),
            "memoria" => new MemoryPage(),
            "backups" => new BackupPage(),
            "pc" => new PcPage(),
            "rede" => new NetworkPage(),
            "reparo" => new RepairPage(),
            "ferramentas" => new ToolsPage(),
            "suporte" => new SupportPage(),
            "bancada" => new BenchPage(),
            _ => new SettingsPage()
        };

        // ---------- pesquisa no app ----------

        private List<SearchHit>? _searchIndex;

        /// <summary>A cada tecla: filtra o índice e mostra na hora, sem esperar Enter.</summary>
        private void SearchChanged(object sender, TextChangedEventArgs e) => SearchRefresh();

        /// <summary>
        /// A lista é o reflexo de "caixa em uso com algo digitado": volta quando o foco retorna à
        /// caixa (inclusive ao voltar para o app) e no clique ou Ctrl+F com ela já focada. Aberta,
        /// nada a fazer — reabrir zeraria a seleção feita com as setas.
        /// </summary>
        private void SearchReopen(object sender, RoutedEventArgs e) => SearchReopen();

        private void SearchReopen()
        {
            if (SearchPop.IsOpen) return;
            // Ajustes que dependem do PC (a placa de rede ativa, por exemplo) podem ter mudado
            // desde a última lista: a volta do foco refaz o índice, que é barato.
            _searchIndex = null;
            SearchRefresh();
        }

        /// <summary>Refaz a busca com o texto atual e abre a lista; sem texto, fecha.</summary>
        private void SearchRefresh()
        {
            var text = SearchBox.Text;
            if (text.Trim().Length == 0) { CloseSearch(); return; }
            var index = _searchIndex;
            if (index == null)
            {
                index = AppSearch.Index(out var settled);
                // Peças ainda sendo lidas (modo bancada): sem cache, a próxima tecla tenta de novo.
                if (settled) _searchIndex = index;
            }
            var hits = AppSearch.Find(index, text);
            SearchList.ItemsSource = hits;
            SearchList.SelectedIndex = hits.Count > 0 ? 0 : -1;
            SearchEmpty.Visibility = hits.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            SearchPop.IsOpen = true;
        }

        /// <summary>Setas escolhem na lista sem sair da caixa; Enter abre; Esc fecha e limpa.</summary>
        private void SearchKey(object sender, System.Windows.Input.KeyEventArgs e)
        {
            int n = SearchList.Items.Count;
            switch (e.Key)
            {
                // Enter na caixa é sempre da pesquisa: solto, ele acionaria o botão padrão
                // da página de trás (em Suporte, "Pedir suporte" abriria o WhatsApp).
                case System.Windows.Input.Key.Enter:
                    if (SearchPop.IsOpen && SearchList.SelectedItem is SearchHit hit) OpenHit(hit);
                    e.Handled = true;
                    break;
                case System.Windows.Input.Key.Escape when SearchBox.Text.Length > 0:
                    SearchBox.Clear(); // o TextChanged do texto vazio fecha o popup
                    e.Handled = true;
                    break;
                // A lista fechou (janela movida, clique fora) mas o texto ficou: as setas reabrem.
                case System.Windows.Input.Key.Down or System.Windows.Input.Key.Up when !SearchPop.IsOpen:
                    SearchReopen();
                    e.Handled = true;
                    break;
                case System.Windows.Input.Key.Down when n > 0:
                    SearchList.SelectedIndex = (SearchList.SelectedIndex + 1) % n;
                    e.Handled = true;
                    break;
                case System.Windows.Input.Key.Up when n > 0:
                    SearchList.SelectedIndex = (SearchList.SelectedIndex - 1 + n) % n;
                    e.Handled = true;
                    break;
            }
        }

        private void SearchListClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (ItemsControl.ContainerFromElement(SearchList, (DependencyObject)e.OriginalSource) is ListBoxItem { Content: SearchHit hit })
                OpenHit(hit);
        }

        /// <summary>O foco foi para outro lugar (os itens da lista não tomam foco): a pesquisa recolhe.</summary>
        private void SearchLost(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e) => CloseSearch();

        private void OpenHit(SearchHit hit)
        {
            SearchBox.Clear(); // o TextChanged do texto vazio fecha o popup
            Go(hit.Address);
        }

        private void CloseSearch() => SearchPop.IsOpen = false;

        // ---------- primeira abertura ----------

        /// <summary>Objetivo, análise do PC e o combinado. Cobre a janela até a pessoa terminar ou pular.</summary>
        public void Welcome()
        {
            if (WelcomeBox.Child != null) return; // já está aberta, talvez no segundo passo
            var w = new WelcomeView();
            w.Finished += page =>
            {
                HideWelcome();
                Open(page ?? _here); // a página de trás pode ter mudado com o objetivo
            };
            WelcomeBox.Child = w;
            WelcomeBox.Visibility = Visibility.Visible;
            w.Start();
        }

        private void HideWelcome() { WelcomeBox.Visibility = Visibility.Collapsed; WelcomeBox.Child = null; }

        // ---------- janela completa ou compacta ----------

        /// <summary>A escolha da pessoa ou, antes dela, o tamanho da tela: a janela completa não cabe em telas pequenas.</summary>
        internal static bool WantsCompact(AppSettings s, Size workArea) => s.Compact ?? (workArea.Width < 980 || workArea.Height < 640);

        /// <summary>Troca menus, medidas e limites da janela; o tamanho dela é acertado à parte.</summary>
        private void Shape(bool compact)
        {
            Layout.Apply(compact);
            Ui.SetCompact(this, compact);
            Visibility On(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
            CompactBar.Visibility = Rail.Visibility = ExpandButton.Visibility = On(compact);
            FullMenu.Visibility = CompactButton.Visibility = MaxButton.Visibility = On(!compact);
            NavColumn.Width = new GridLength(compact ? 78 : 222);
            TopGap.Height = new GridLength(compact ? 10 : 34);
            if (System.Windows.Shell.WindowChrome.GetWindowChrome(this) is { } chrome) chrome.CaptionHeight = compact ? 42 : 34;
            MinWidth = compact ? 420 : 980;
            MinHeight = compact ? 480 : 640;
            MaxWidth = compact ? 620 : double.PositiveInfinity;
            AllowMaximize(!compact);
        }

        private void StartSize()
        {
            var s = AppSettings.Current;
            var area = SystemParameters.WorkArea;
            double w = Layout.IsCompact ? s.CompactWidth : s.WindowWidth, h = Layout.IsCompact ? s.CompactHeight : s.WindowHeight;
            Width = Math.Max(MinWidth, Math.Min(w, Math.Min(MaxWidth, area.Width)));
            Height = Math.Max(MinHeight, Math.Min(h, area.Height - (Layout.IsCompact ? 16 : 0)));
        }

        /// <summary>Ao abrir, a janela compacta volta para onde estava, se esse pedaço da tela ainda existir.</summary>
        private void StartPlace()
        {
            var s = AppSettings.Current;
            if (!Layout.IsCompact || s.CompactLeft is not { } x || s.CompactTop is not { } y) return;
            var all = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            if (!all.Contains(new Rect(x + 40, y, Width - 80, 60))) return; // o monitor onde ela ficava foi desligado
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = x;
            Top = y;
        }

        private void KeepSize()
        {
            if (WindowState != WindowState.Normal || !IsLoaded) return;
            var s = AppSettings.Current;
            if (Layout.IsCompact) (s.CompactWidth, s.CompactHeight, s.CompactLeft, s.CompactTop) = (ActualWidth, ActualHeight, Left, Top);
            else { s.WindowWidth = ActualWidth; s.WindowHeight = ActualHeight; }
        }

        private void CompactClick(object sender, RoutedEventArgs e) => SetCompact(!Layout.IsCompact);

        private int _shapedAt = Environment.TickCount - 1000;
        /// <summary>A janela acabou de mudar de forma: o segundo clique de um clique duplo cairia em outro botão.</summary>
        private bool JustShaped => unchecked(Environment.TickCount - _shapedAt) < 500;

        /// <summary>Encolhe ou abre a janela pelo canto de cima à direita, para o botão continuar perto do mouse.</summary>
        public void SetCompact(bool compact)
        {
            if (compact == Layout.IsCompact) return;
            KeepSize();
            if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
            double right = Left + ActualWidth, top = Top;
            var area = ScreenArea();
            AppSettings.Current.Compact = compact;
            AppSettings.Current.Save();
            Shape(compact);
            StartSize();
            // O tamanho tem de valer antes da posição: ele muda junto com os limites da janela.
            Left = Math.Max(area.Left, Math.Min(right - Width, area.Right - Width));
            Top = Math.Max(area.Top, Math.Min(top, area.Bottom - Height));
            _back.Clear();
            Open(_here);
            _shapedAt = Environment.TickCount;
        }

        /// <summary>Área livre do monitor em que a janela está, nas unidades do WPF.</summary>
        private Rect ScreenArea()
        {
            var h = new WindowInteropHelper(this).Handle;
            var source = PresentationSource.FromVisual(this)?.CompositionTarget;
            if (h == IntPtr.Zero || source == null) return SystemParameters.WorkArea;
            var a = System.Windows.Forms.Screen.FromHandle(h).WorkingArea;
            var m = source.TransformFromDevice;
            return new Rect(m.Transform(new Point(a.Left, a.Top)), m.Transform(new Point(a.Right, a.Bottom)));
        }

        /// <summary>A janela compacta não maximiza nem encaixa na metade da tela.</summary>
        private void AllowMaximize(bool on)
        {
            const int style = -16, maximizeBox = 0x10000;
            var h = new WindowInteropHelper(this).Handle;
            if (h == IntPtr.Zero) return;
            var now = Native.GetWindowLong(h, style);
            Native.SetWindowLong(h, style, on ? now | maximizeBox : now & ~maximizeBox);
        }

        // ---------- avisos e confirmação ----------

        public void Toast(string text, string icon = "check-circle.fill", string brush = "Ok")
        {
            if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(() => Toast(text, icon, brush))); return; }
            ToastText.Text = text;
            ToastIcon.Kind = icon;
            ToastIcon.SetResourceReference(Controls.Icon.ForegroundProperty, brush);
            ToastBox.Visibility = Visibility.Visible;
            _toast.Stop();
            _toast.Interval = TimeSpan.FromSeconds(Math.Max(4, Math.Min(10, text.Length / 14d)));
            _toast.Start();
        }

        public Task<bool> Ask(string title, string text, string ok, bool danger = false, object? body = null, string? cancel = "Cancelar")
        {
            _dialog?.TrySetResult(false);
            _dialog = new TaskCompletionSource<bool>();
            Controls.BusyCursor.Asking(true);
            _focusBefore = System.Windows.Input.Keyboard.FocusedElement;
            DialogTitle.Text = title;
            DialogText.Text = text;
            DialogText.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            DialogBody.Content = body;
            DialogBody.Visibility = body == null ? Visibility.Collapsed : Visibility.Visible;
            DialogOk.Content = ok;
            DialogOk.Style = (Style)FindResource(danger ? "Danger" : "Primary");
            DialogCancel.Content = cancel ?? "";
            DialogCancel.Visibility = cancel == null ? Visibility.Collapsed : Visibility.Visible;
            Dialog.Visibility = Visibility.Visible;
            // Em ação perigosa, Enter não confirma sem querer: o foco começa em Cancelar.
            DialogOk.IsDefault = !danger;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                var field = (body as Panel)?.Children.OfType<TextBox>().FirstOrDefault();
                ((IInputElement?)field ?? (danger && cancel != null ? DialogCancel : DialogOk)).Focus();
            }), DispatcherPriority.Input);
            return _dialog.Task;
        }

        internal void CloseDialog(bool result)
        {
            Controls.BusyCursor.Asking(false);
            Dialog.Visibility = Visibility.Collapsed;
            DialogBody.Content = null;
            _focusBefore?.Focus();
            var d = _dialog;
            _dialog = null;
            d?.TrySetResult(result);
        }

        private void DialogOkClick(object s, RoutedEventArgs e) => CloseDialog(true);
        private void DialogCancelClick(object s, RoutedEventArgs e) => CloseDialog(false);

        public async Task<bool> NeedAdmin(string action, string page)
        {
            if (Elevation.IsAdmin) return true;
            if (await Ask("Precisa de administrador", action + " mexe em partes do sistema que o Windows protege. O Compuword Optimizer vai reabrir como administrador e voltar para esta página.", "Reabrir como administrador"))
                Elevate(page);
            return false;
        }

        /// <summary>Reabre como administrador nesta página. A pessoa ainda confirma no aviso do Windows.</summary>
        internal void Elevate(string page)
        {
            KeepSize();
            AppSettings.Current.Save();
            if (Elevation.RestartAsAdmin("--pagina " + page + App.BenchFlag)) App.Current.Quit();
            else Toast("O Compuword Optimizer continua no modo comum.", "info.fill", "Info");
        }

        private void AdminClick(object s, RoutedEventArgs e) => Elevate(Address);

        private void SiteClick(object s, RoutedEventArgs e)
        {
            if (!Runner.TryOpen(Compuword.Site)) Toast("Nenhum navegador abriu. O endereço é " + Compuword.SiteName + ".", "warning.fill", "Attention");
        }

        // ---------- mudanças pendentes ----------

        private bool _dismissed;

        private void ShowPending()
        {
            if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(ShowPending)); return; }
            _dismissed = false;
            var w = AppServices.Current.Tweaks.Pending;
            PendingBar.Visibility = w >= ApplyWhen.Explorer && !_dismissed ? Visibility.Visible : Visibility.Collapsed;
            PendingText.Text = w switch
            {
                ApplyWhen.Explorer => "Reinicie o Explorador para ver a mudança. A tela pisca e as pastas abertas voltam sozinhas.",
                ApplyWhen.SignOut => "A mudança aparece quando você sair da conta e entrar de novo.",
                ApplyWhen.Restart => "A mudança aparece depois de reiniciar o PC.",
                _ => ""
            };
            PendingButton.Content = w == ApplyWhen.Explorer ? "Reiniciar Explorador" : w == ApplyWhen.Restart ? "Reiniciar PC" : "Sair da conta";
        }

        private void PendingDismissClick(object s, RoutedEventArgs e) { _dismissed = true; PendingBar.Visibility = Visibility.Collapsed; }

        private async void PendingClick(object s, RoutedEventArgs e)
        {
            var w = AppServices.Current.Tweaks.Pending;
            if (w == ApplyWhen.Explorer)
            {
                PendingButton.IsEnabled = false;
                try { await TaskbarRepair.RestartExplorer(); AppServices.Current.Tweaks.ClearPending(ApplyWhen.Explorer); Toast("Explorador reiniciado."); }
                catch (Exception ex) { Log.Error("Reiniciar Explorador", ex); Toast(ex.Message, "warning.fill", "Attention"); }
                finally { PendingButton.IsEnabled = true; }
                return;
            }
            bool restart = w == ApplyWhen.Restart;
            if (!await Ask(restart ? "Reiniciar o PC agora?" : "Sair da conta agora?", "Salve o que estiver aberto antes de continuar.", restart ? "Reiniciar" : "Sair")) return;
            Runner.TryOpen("shutdown.exe", restart ? "/r /t 3" : "/l");
        }

        // ---------- versão nova do app ----------

        private string? _laterVersion;

        private void ShowUpdate()
        {
            if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(ShowUpdate)); return; }
            var u = AppServices.Current.Updater;
            bool admin = u.Phase == UpdatePhase.NeedsAdmin;
            UpdateBar.Visibility = (admin || u.Phase == UpdatePhase.Ready) && u.Found!.Version != _laterVersion ? Visibility.Visible : Visibility.Collapsed;
            UpdateText.Text = $"A versão {u.Found?.Version} do Compuword Optimizer está pronta." + (u.Phase == UpdatePhase.Ready ? " Ela vale a partir da próxima vez que o app abrir." : "");
            UpdateButton.Content = admin ? "Atualizar" : "Reabrir agora";
            Ui.SetAdmin(UpdateButton, admin && !Elevation.IsAdmin);
        }

        private void UpdateDismissClick(object s, RoutedEventArgs e) { _laterVersion = AppServices.Current.Updater.Found?.Version; ShowUpdate(); }

        private async void UpdateClick(object s, RoutedEventArgs e)
        {
            var u = AppServices.Current.Updater;
            UpdateButton.IsEnabled = false;
            try { if (u.Phase == UpdatePhase.Ready || await u.SwapAsAdmin()) App.Current.RestartUpdated(); }
            finally { UpdateButton.IsEnabled = true; }
        }

        // ---------- janela ----------

        private void MinimizeClick(object s, RoutedEventArgs e) { if (!JustShaped) WindowState = WindowState.Minimized; }
        private void MaximizeClick(object s, RoutedEventArgs e) { if (!JustShaped) WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; }
        private void CloseClick(object s, RoutedEventArgs e) { if (!JustShaped) Close(); }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (!Snapshots.Running) KeepSize();
            base.OnClosing(e);
            if (Snapshots.Running) return;
            if (AppSettings.Current.CloseToTray || AppSettings.Current.DesktopBar) { App.Current.StayInTray(); return; }
            Dispatcher.BeginInvoke(new Action(App.Current.Quit));
        }

        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);

        /// <summary>Maximizada, a janela passa um pouco da tela; a margem compensa.</summary>
        private void FitMaximized()
        {
            bool max = WindowState == WindowState.Maximized;
            var dpi = VisualTreeHelper.GetDpi(this);
            double x = (GetSystemMetrics(32) + GetSystemMetrics(92)) / dpi.DpiScaleX, y = (GetSystemMetrics(33) + GetSystemMetrics(92)) / dpi.DpiScaleY;
            Root.Margin = max ? new Thickness(x, y, x, y) : new Thickness(0);
            Ui.SetIcon(MaxButton, max ? "copy-simple" : "square");
            System.Windows.Automation.AutomationProperties.SetName(MaxButton, max ? "Restaurar" : "Maximizar");
        }

        /// <summary>Faz o botão Maximizar mostrar os layouts de encaixe do Windows 11.</summary>
        private IntPtr Hook(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            const int ncHitTest = 0x84, ncMouseMove = 0xA0, ncMouseLeave = 0x2A2, ncDown = 0xA1, ncUp = 0xA2, maxButton = 9;
            if (!AppServices.Current.Windows.Is11) return IntPtr.Zero;
            switch (msg)
            {
                case ncHitTest:
                    if (!OverMax(l)) { Hover(false); return IntPtr.Zero; }
                    Hover(true);
                    handled = true;
                    return new IntPtr(maxButton);
                case ncDown when w.ToInt32() == maxButton:
                    handled = true;
                    break;
                case ncUp when w.ToInt32() == maxButton:
                    handled = true;
                    MaximizeClick(this, new RoutedEventArgs());
                    break;
                case ncMouseLeave:
                    Hover(false);
                    break;
                case ncMouseMove when w.ToInt32() != maxButton:
                    Hover(false);
                    break;
            }
            return IntPtr.Zero;
        }

        private void Hover(bool on)
        {
            if (on) MaxButton.SetResourceReference(BackgroundProperty, "Raised");
            else MaxButton.ClearValue(BackgroundProperty);
        }

        private bool OverMax(IntPtr l)
        {
            if (!MaxButton.IsVisible || PresentationSource.FromVisual(MaxButton) == null) return false;
            var v = l.ToInt64();
            var p = MaxButton.PointFromScreen(new Point((short)(v & 0xFFFF), (short)((v >> 16) & 0xFFFF)));
            return p.X >= 0 && p.Y >= 0 && p.X < MaxButton.ActualWidth && p.Y < MaxButton.ActualHeight;
        }
    }
}
