using System.Windows;
using System.Windows.Controls;
using CMOptimizer.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views
{
    public partial class SettingsPage : PageBase
    {
        private static readonly string[] Themes = { "sistema", "claro", "escuro" };
        private bool _filling = true;

        public SettingsPage()
        {
            InitializeComponent();
            KeyBox.Items.Add("Nenhum");
            foreach (var k in Hotkey.Choices) KeyBox.Items.Add(Hotkey.Show(k));
            StandbyRow.Admin = !Elevation.IsAdmin;
            Loaded += (_, _) => { S.Updater.Changed -= Later; S.Updater.Changed += Later; ShowUpdate(); };
            Unloaded += (_, _) => S.Updater.Changed -= Later;
        }

        private void Later() => Dispatcher.BeginInvoke(new System.Action(ShowUpdate));

        private void ShowUpdate()
        {
            var u = S.Updater;
            var (text, button) = u.Phase switch
            {
                UpdatePhase.Checking => ("Procurando", "Procurar agora"),
                UpdatePhase.Downloading => ($"Baixando a versão {u.Found!.Version}" + (u.Progress is { } p ? ": " + Fmt.Percent(p) : ""), "Procurar agora"),
                UpdatePhase.NeedsAdmin => ($"A versão {u.Found!.Version} está pronta e precisa da sua autorização", "Atualizar"),
                UpdatePhase.Ready => ($"A versão {u.Found!.Version} está pronta. Reabra o app para usar", "Reabrir agora"),
                UpdatePhase.Failed => (u.Problem!.TrimEnd('.'), "Tentar de novo"),
                _ => (u.LastCheck is { } t ? "É a mais nova. Conferido " + Fmt.When(t) : "Ainda não conferido desde que o app abriu", "Procurar agora")
            };
            UpdateRow.Description = AppPaths.Version + ". " + text + ".";
            UpdateButton.Content = button;
            UpdateButton.IsEnabled = u.Phase is not (UpdatePhase.Checking or UpdatePhase.Downloading);
            Ui.SetAdmin(UpdateButton, u.Phase == UpdatePhase.NeedsAdmin && !Elevation.IsAdmin);
        }

        private async void UpdateClick(object sender, RoutedEventArgs e)
        {
            var u = S.Updater;
            if (u.Phase == UpdatePhase.Ready || (u.Phase == UpdatePhase.NeedsAdmin && await u.SwapAsAdmin())) { App.Current.RestartUpdated(); return; }
            if (u.Phase == UpdatePhase.NeedsAdmin) return; // a pessoa não autorizou
            await u.Run(); // pedido à mão tenta até uma versão que já foi desfeita
            if (u.Phase == UpdatePhase.Idle) Toast("Você já tem a versão mais nova.");
        }

        public override void OnShow(string? argument)
        {
            _filling = true;
            var s = Settings;
            CareRow.Description = s.SmartBoost ? $"Ligada. Age quando a memória passa de {s.SmartBoostRamPercent}%, os temporários de {CarePage.SizeName(s.CareTempMB)} ou o disco fica quase cheio." : "Desligada. Ligada, ela cuida do PC com a janela fechada.";
            Compact.IsChecked = Controls.Layout.IsCompact;
            BoostTemp.IsChecked = s.BoostCleansTemp;
            Standby.IsChecked = s.BoostPurgesStandby;
            ThemeBox.SelectedIndex = System.Math.Max(0, System.Array.IndexOf(Themes, s.Theme));
            GoalRow.Description = s.Goal.Length == 0 ? "Você ainda não escolheu. O Turbo usa isso para sugerir os ajustes." : TurboPlan.GoalOf(s.Goal).Title + ". O Turbo sugere os ajustes a partir disso.";
            KeyBox.SelectedIndex = System.Array.IndexOf(Hotkey.Choices, s.Hotkey) + 1;
            SoundOn.IsChecked = s.Sounds;
            NoticeOn.IsChecked = s.Notices;
            QuietOn.IsChecked = s.NoticeQuiet;
            CareNotice.IsChecked = s.CareNotify;
            GameNotice.IsChecked = s.NoticeGame;
            ShowNotices();
            AutoStart.IsChecked = Services.AutoStart.IsOn(S.Registry, s);
            Tray.IsChecked = s.CloseToTray;
            Bar.IsChecked = s.DesktopBar;
            Admin.IsChecked = s.AlwaysAdmin;
            AutoUpdate.IsChecked = s.AutoUpdate;
            WarnTemp.IsChecked = s.WarnTemp;
            WarnStartup.IsChecked = s.WarnNewStartup;
            Point.IsChecked = s.RestorePointBeforeBulk;
            About.Title = $"Compuword Optimizer {AppPaths.Version} {AppPaths.Arch}, Compuword";
            About.Description = $"{S.Windows.Name}, compilação {S.Windows.FullBuild}. Já liberou {Fmt.Bytes(s.TotalFreed)} em disco neste PC.";
            _filling = false;
        }

        private void SaveClick(object sender, RoutedEventArgs e)
        {
            var s = Settings;
            s.BoostCleansTemp = BoostTemp.IsChecked == true;
            s.BoostPurgesStandby = Standby.IsChecked == true;
            s.CloseToTray = Tray.IsChecked == true;
            s.DesktopBar = Bar.IsChecked == true;
            s.AlwaysAdmin = Admin.IsChecked == true;
            s.AutoUpdate = AutoUpdate.IsChecked == true;
            s.Notices = NoticeOn.IsChecked == true;
            s.NoticeQuiet = QuietOn.IsChecked == true;
            s.CareNotify = CareNotice.IsChecked == true;
            s.NoticeGame = GameNotice.IsChecked == true;
            ShowNotices();
            s.WarnTemp = WarnTemp.IsChecked == true;
            s.WarnNewStartup = WarnStartup.IsChecked == true;
            s.RestorePointBeforeBulk = Point.IsChecked == true;
            s.Save();
            if (sender == Tray && s.SmartBoost && !s.CloseToTray) Toast("Agora a otimização automática para quando você fecha a janela.", "info.fill", "Info");
            App.Current.Background.SyncBar();
        }

        /// <summary>Com os avisos desligados, os assuntos ficam apagados.</summary>
        private void ShowNotices() { foreach (var r in System.Linq.Enumerable.OfType<Row>(NoticeRows.Children)) if (r != NoticeRow) r.IsEnabled = Settings.Notices; }

        private void GoalClick(object sender, RoutedEventArgs e) => Shell.Go("turbo/objetivo");
        private void WelcomeClick(object sender, RoutedEventArgs e) => Shell.Welcome();

        private void SoundClick(object sender, RoutedEventArgs e)
        {
            Settings.Sounds = SoundOn.IsChecked == true;
            Settings.Save();
            Sounds.Play(Sounds.Done); // ao ligar, dá uma amostra
        }

        private void KeyChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_filling || KeyBox.SelectedIndex < 0) return;
            var combo = KeyBox.SelectedIndex == 0 ? "" : Hotkey.Choices[KeyBox.SelectedIndex - 1];
            if (!App.Current.Background.SetHotkey(combo))
            {
                Warn($"Outro programa já usa {Hotkey.Show(combo)}. Escolha outra combinação.");
                App.Current.Background.SetHotkey(Settings.Hotkey);
                _filling = true;
                KeyBox.SelectedIndex = System.Array.IndexOf(Hotkey.Choices, Settings.Hotkey) + 1;
                _filling = false;
                return;
            }
            Settings.Hotkey = combo;
            Settings.Save();
            if (combo.Length > 0) Toast($"{Hotkey.Show(combo)} abre e esconde o Compuword Optimizer.");
        }

        private void CareClick(object sender, RoutedEventArgs e) => Shell.Go("automatico");
        private void CompactClick(object sender, RoutedEventArgs e) => Shell.SetCompact(Compact.IsChecked == true);

        private void ThemeChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_filling || ThemeBox.SelectedIndex < 0) return;
            Settings.Theme = Themes[ThemeBox.SelectedIndex];
            Settings.Save();
            Theme.Apply(Settings.Theme);
        }

        private async void AutoStartClick(object sender, RoutedEventArgs e)
        {
            bool on = AutoStart.IsChecked == true;
            await Do(AutoStart, () =>
            {
                Services.AutoStart.Set(S.Registry, Settings, on);
                Settings.Save();
                Toast(on ? "O Compuword Optimizer vai abrir na bandeja quando o Windows ligar." : "O Compuword Optimizer não abre mais com o Windows.");
                return System.Threading.Tasks.Task.CompletedTask;
            });
            AutoStart.IsChecked = Services.AutoStart.IsOn(S.Registry, Settings);
        }

        private void DataClick(object sender, RoutedEventArgs e) => Runner.TryOpen("explorer.exe", "\"" + AppPaths.Data + "\"");
    }
}
