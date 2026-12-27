using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views
{
    /// <summary>Primeira abertura: o objetivo, a análise das peças e o combinado. Pode ser pulada e revista nas Configurações.</summary>
    public partial class WelcomeView : UserControl
    {
        private static AppServices S => AppServices.Current;
        private int _step;
        private Task _read = Task.CompletedTask;

        /// <summary>Terminou ou pulou; com a página para onde ir, ou nulo.</summary>
        public event Action<string?>? Finished;

        public WelcomeView()
        {
            InitializeComponent();
            Goals.Picked += goal => { AppSettings.Current.Goal = goal; NextButton.IsEnabled = true; };
        }

        public void Start()
        {
            Goals.Select(AppSettings.Current.Goal);
            Go(0);
            _read = ReadPc(); // enquanto a pessoa escolhe, as peças já vão sendo lidas
        }

        private void Go(int step)
        {
            _step = step;
            Step1.Visibility = step == 0 ? Visibility.Visible : Visibility.Collapsed;
            Step2.Visibility = step == 1 ? Visibility.Visible : Visibility.Collapsed;
            Step3.Visibility = step == 2 ? Visibility.Visible : Visibility.Collapsed;
            Progress.Show(Enumerable.Range(0, 3).Select(i => i <= step ? (Level?)Level.Info : null).ToList(), new[] { "Objetivo", "Este PC", "O combinado" });
            NextButton.Content = step == 2 ? "Abrir o Turbo" : "Continuar";
            NextButton.IsEnabled = step != 0 || Goals.Selected.Length > 0;
            HomeButton.Visibility = step == 2 ? Visibility.Visible : Visibility.Collapsed;
            SkipButton.Visibility = step == 2 ? Visibility.Collapsed : Visibility.Visible;
            if (step == 1) ShowFound();
            if (step == 2) CareOn.IsChecked = AppSettings.Current.SmartBoost;
            Scroll.ScrollToTop();
            NextButton.Focus();
        }

        // ---------- análise ----------

        private async Task ReadPc()
        {
            try
            {
                int at = 0;
                var pc = await Task.Run(() => PcInfo.Read(S, false, what => Dispatcher.BeginInvoke(new Action(() => { PcText.Text = $"Lendo: {what.ToLower(Fmt.Culture)}. Nada é mudado nem enviado."; PcBar.Value = Math.Min(1, ++at / 9d); }))));
                Parts.Children.Clear();
                void Part(string icon, string kind, string name, string detail) { if (name.Length > 0) Parts.Children.Add(PcPage.PartCard(this, icon, kind, name, detail)); }
                Part("desktop-tower", pc.IsLaptop ? "Notebook" : "Computador de mesa", pc.Board, S.Windows.Name);
                Part("cpu", "Processador", pc.CpuName, pc.Cores > 0 ? $"{pc.Cores} núcleos, {pc.Threads} linhas de execução" : "");
                Part("graphics-card", "Placa de vídeo", pc.GpuName, pc.HasOwnGpu && pc.GpuMemory > 0 ? Fmt.Whole(pc.GpuMemory) + " de memória própria" : "");
                Part("memory", "Memória", (Fmt.Whole(pc.Ram) + " " + pc.RamType).Trim(), pc.RamSpeed > 0 ? Fmt.Number(pc.RamSpeed) + " MHz" : "");
                Part("hard-drives", "Disco", pc.DiskName, pc.DiskSize > 0 ? Fmt.Whole(pc.DiskSize) : "");
                Part("wifi-high", "Rede", pc.NetworkName, "");
                PcText.Text = "Nada foi mudado nem enviado.";
            }
            catch (Exception ex) { Log.Error("Análise da primeira abertura", ex); PcText.Text = "Não deu para ler todas as peças. O app funciona do mesmo jeito."; }
            finally { PcBar.Visibility = Visibility.Collapsed; }
        }

        private async void ShowFound()
        {
            await _read;
            if (PcInfo.Known is not { } pc || _step != 1) return;
            var goal = AppSettings.Current.Goal;
            PcTitle.Text = "Este é o seu PC";
            var plan = await Task.Run(() => new TurboPlan(S, pc, goal));
            if (_step != 1) return;
            int todo = plan.ToDo.Count, tips = pc.Tips().Count;
            FoundText.Text = todo == 0 ? "O Windows daqui já está ajustado para o seu objetivo." : $"Para o seu objetivo, há {Fmt.Count(todo, "ajuste para fazer", "ajustes para fazer")} e {plan.Done} que já estão certos." + (tips > 0 ? $" Também há {Fmt.Count(tips, "dica", "dicas")} sobre as peças." : "");
            FoundText.Visibility = Visibility.Visible;
        }

        // ---------- botões ----------

        private void NextClick(object sender, RoutedEventArgs e) { if (_step < 2) Go(_step + 1); else Finish("turbo"); }
        private void HomeClick(object sender, RoutedEventArgs e) => Finish("inicio");
        private void SkipClick(object sender, RoutedEventArgs e) => Finish(null);

        private void Finish(string? page)
        {
            var s = AppSettings.Current;
            s.WelcomeSeen = true;
            if (_step == 2)
            {
                s.CareIntroSeen = true; // o combinado já explicou
                bool on = CareOn.IsChecked == true;
                if (on != s.SmartBoost)
                {
                    if (on) { s.CloseToTray = true; try { AutoStart.Set(S.Registry, s, true); } catch (Exception ex) { Log.Warn("Início automático: " + ex.Message); } }
                    s.Save();
                    App.Current.Background.SetCare(on);
                }
            }
            s.Save();
            Finished?.Invoke(page);
        }
    }
}
