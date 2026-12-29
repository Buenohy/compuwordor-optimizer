using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using CMOptimizer.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views
{
    /// <summary>Otimização automática: o que ela vê agora, os limites e o que já fez.</summary>
    public partial class CarePage : PageBase
    {
        private static readonly int[] TempSizes = { 500, 1024, 2048, 5120 };
        /// <summary>Com a página aberta, memória e processador andam mais depressa que a ronda de 30 segundos.</summary>
        private readonly System.Windows.Threading.DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
        private readonly CpuMeter _cpu = new();
        private bool _filling = true;
        private Task _load = Task.CompletedTask;

        public CarePage()
        {
            InitializeComponent();
            foreach (var mb in TempSizes) TempLimit.Items.Add(SizeName(mb));
            _timer.Tick += (_, _) => ShowNow(MemoryInfo.Read(), _cpu.Read());
        }

        internal static string SizeName(int mb) => mb >= 1024 ? (mb / 1024d).ToString("0.#", Fmt.Culture) + " GB" : mb + " MB";

        /// <summary>Uma linha com a situação, para as telas iniciais.</summary>
        internal static string Line()
        {
            if (!Settings.SmartBoost) return "Otimização automática desligada";
            return "Automático ligado. " + (S.Care.History.FirstOrDefault() is { } e ? "Última ação: " + Fmt.When(e.Date) : "Nada passou do limite");
        }

        public override void OnShow(string? argument)
        {
            _filling = true;
            var s = Settings;
            Main.IsChecked = s.SmartBoost;
            MemoryOn.IsChecked = s.CareMemory;
            TempOn.IsChecked = s.CareTemp;
            DiskOn.IsChecked = s.CareDisk;
            CpuOn.IsChecked = s.CareCpu;
            NotifyOn.IsChecked = s.CareNotify;
            MemoryLimit.Value = s.SmartBoostRamPercent;
            TempLimit.SelectedIndex = Math.Max(0, Array.FindLastIndex(TempSizes, x => x <= s.CareTempMB));
            _filling = false;
            S.Care.Changed -= Later;
            S.Care.Changed += Later;
            Render();
            _cpu.Read();
            _timer.Start();
            _load = S.Care.Measure();
        }

        public override void OnHide() { _timer.Stop(); S.Care.Changed -= Later; }
        internal override Task Ready() => _load;

        private void Later() => Dispatcher.BeginInvoke(new Action(Render));

        private void Render()
        {
            var (s, care) = (Settings, S.Care);
            MainText.Text = s.SmartBoost ? "Ligada" : "Desligada";
            foreach (var r in Rules.Children.OfType<Row>()) r.IsEnabled = s.SmartBoost;

            ShowNow(care.Memory.Total > 0 ? care.Memory : MemoryInfo.Read(), care.Cpu);
            MemoryLimitText.Text = s.SmartBoostRamPercent + "%";

            var limit = (long)s.CareTempMB << 20;
            TempRow.Description = (care.Temp is { } t ? t == 0 ? "Limpo agora. " : Fmt.Bytes(t) + " agora. " : "Medindo. ") + "Apaga os que estão parados há mais de um dia. Documentos ficam.";
            TempBar.Show((care.Temp ?? 0) / (limit / .75), .75); // o limite fica a três quartos da barra

            if (care.Disk is { } d)
            {
                DiskRow.Title = "Espaço no disco " + d.Root.TrimEnd('\\');
                DiskBar.Show(d.UsedFraction, 1 - Math.Max(10d * (1L << 30), Math.Min(.05 * d.Total, 50d * (1L << 30))) / Math.Max(1, d.Total));
            }
            DiskRow.Description = (care.Disk is { } v ? $"{Fmt.Bytes(v.Free)} livres agora. " : "") + "Quando está quase cheio, limpa também os caches dos apps e navegadores que estiverem fechados.";

            var slow = care.Slowed;
            CpuRow.Note = slow.Count == 0 ? null : "Com prioridade menor agora: " + string.Join(", ", slow) + ".";

            bool tray = s.CloseToTray, start = AutoStart.IsOn(S.Registry, s);
            GapBox.Visibility = s.SmartBoost && !(tray && start) ? Visibility.Visible : Visibility.Collapsed;
            GapText.Text = !tray && !start ? "Fechar a janela encerra o app, e ele não abre com o Windows. Assim, só funciona com a janela aberta."
                : !tray ? "Fechar a janela encerra o app, e a otimização automática para junto." : "O app não abre com o Windows: depois de reiniciar o PC, ela só volta quando você abrir o Compuword Optimizer.";

            Done.Children.Clear();
            var list = care.History.Take(30).ToList();
            for (int i = 0; i < list.Count; i++)
                Done.Children.Add(new Row { Icon = list[i].Icon, Title = list[i].Result.TrimEnd('.') + ".", Description = $"{list[i].Reason} ({Fmt.When(list[i].Date)})", Last = i == list.Count - 1 });
            DoneEmpty.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowNow(MemoryInfo m, double cpu)
        {
            MemoryRow.Description = $"{Fmt.Percent(m.UsedFraction)} em uso agora. Devolve ao Windows a memória parada dos apps em segundo plano, sem fechar nada.";
            MemoryBar.Show(m.UsedFraction, Settings.SmartBoostRamPercent / 100d);
            CpuRow.Description = $"Processador em {Fmt.Percent(cpu)} agora. Acima de {Fmt.Percent(AutoCare.BusyCpu)}, quem pesa em segundo plano cede a vez para o que você está usando. Em chamadas, não mexe.";
            CpuBar.Show(cpu, AutoCare.BusyCpu);
        }

        private void MainClick(object sender, RoutedEventArgs e)
        {
            Settings.SmartBoost = Main.IsChecked == true;
            if (Settings.SmartBoost) StayAlive();
            else S.Care.Release();
            Settings.Save();
            App.Current.Background.Sync();
            Render();
            Toast(Settings.SmartBoost ? "Otimização automática ligada." : "Otimização automática desligada.");
        }

        /// <summary>O que a otimização precisa para funcionar o tempo todo: bandeja e início com o Windows.</summary>
        private static void StayAlive()
        {
            Settings.CloseToTray = true;
            try { AutoStart.Set(S.Registry, Settings, true); } catch (Exception ex) { Log.Error("Início automático", ex); }
        }

        private void GapClick(object sender, RoutedEventArgs e)
        {
            StayAlive();
            Settings.Save();
            Render();
            Toast("Pronto: o Compuword Optimizer fica ao lado do relógio e abre com o Windows.");
        }

        private void SaveClick(object sender, RoutedEventArgs e)
        {
            var s = Settings;
            s.CareMemory = MemoryOn.IsChecked == true;
            s.CareTemp = TempOn.IsChecked == true;
            s.CareDisk = DiskOn.IsChecked == true;
            s.CareCpu = CpuOn.IsChecked == true;
            s.CareNotify = NotifyOn.IsChecked == true;
            if (!s.CareCpu) S.Care.Release();
            s.Save();
        }

        private void LimitChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_filling) return;
            Settings.SmartBoostRamPercent = (int)MemoryLimit.Value;
            Settings.Save();
            Render();
        }

        private void TempLimitChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_filling || TempLimit.SelectedIndex < 0) return;
            Settings.CareTempMB = TempSizes[TempLimit.SelectedIndex];
            Settings.Save();
            Render();
        }
    }
}
