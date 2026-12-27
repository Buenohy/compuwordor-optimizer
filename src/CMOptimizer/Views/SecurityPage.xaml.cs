using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using CMOptimizer.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views
{
    public partial class SecurityPage : PageBase
    {
        private CancellationTokenSource? _cts;
        private Task _load = Task.CompletedTask;

        public SecurityPage()
        {
            InitializeComponent();
            if (!S.Windows.Is10) { CenterButton.Content = "Central de Ações"; ScanText.Text = "Usa a proteção da Microsoft instalada neste PC."; }
        }

        public override void OnShow(string? argument)
        {
            ProcessText.Text = S.VirusTotal.Finished is { } f ? $"{S.VirusTotal.Summary()}, conferidos {Fmt.When(f)}." : "Procura processos estranhos pela assinatura, pela pasta e pelo hash no VirusTotal.";
            _load = Load();
        }
        internal override Task Ready() => _load;

        private async Task Load()
        {
            var items = await Task.Run(() => SecurityService.Read(S.Registry));
            Items.Children.Clear();
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                var b = new Button { Content = it.Action, Style = (Style)FindResource(it.Action == "Ligar" ? typeof(Button) : "Quiet") };
                if (it.Id == "firewall" && it.Action == "Ligar") { Ui.SetAdmin(b, !Elevation.IsAdmin); b.Click += async (_, _) => await TurnOnFirewall(b); }
                else b.Click += (_, _) => { if (it.Uri != null) Runner.TryOpen(it.Uri); };
                var row = new Row { Title = it.Title, Description = it.Detail, Icon = CheckStrip.IconOf(it.Level), Content = b, Last = i == items.Count - 1 };
                row.SetResourceReference(Row.IconBrushProperty, CheckStrip.BrushOf(it.Level));
                Items.Children.Add(row);
            }
        }

        private async Task TurnOnFirewall(Button b)
        {
            if (!await NeedAdmin("Ligar o firewall", "seguranca")) return;
            await Do(b, async () => { await SecurityService.TurnOnFirewall(); Toast("Firewall ligado em todos os tipos de rede."); await Load(); });
        }

        private async void QuickClick(object sender, RoutedEventArgs e) => await Scan(1, "Verificação rápida");
        private async void FullClick(object sender, RoutedEventArgs e) => await Scan(2, "Verificação completa");
        private void StopClick(object sender, RoutedEventArgs e) => _cts?.Cancel();

        private async Task Scan(int type, string name)
        {
            var ct = Tasks.Restart(ref _cts);
            var clock = Stopwatch.StartNew();
            Work(true);
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += (_, _) => ScanText.Text = $"{name} em andamento há {Fmt.Duration(clock.Elapsed)}. Dá para usar o PC enquanto isso.";
            timer.Start();
            try
            {
                var r = await SecurityService.Scan(type, ct);
                ScanText.Text = r.ExitCode switch
                {
                    0 => $"{name} concluída em {Fmt.Duration(clock.Elapsed)}: nada encontrado.",
                    2 => "O Defender encontrou algo. Abra a Segurança do Windows para ver e resolver.",
                    _ => "O Defender não terminou a verificação (código " + r.ExitCode + ")."
                };
                if (r.ExitCode == 2) { Warn("O Defender encontrou uma ameaça."); Runner.TryOpen("windowsdefender://threat"); }
            }
            catch (OperationCanceledException) { ScanText.Text = "Verificação interrompida."; }
            catch (Exception ex) { Log.Error(name, ex); ScanText.Text = ex.Message; }
            finally { timer.Stop(); Work(false); }
            await Load();
        }

        private void Work(bool on)
        {
            Busy.Visibility = StopButton.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            QuickButton.Visibility = FullButton.Visibility = UpdateButton.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        }

        private async void UpdateClick(object sender, RoutedEventArgs e) => await Do(UpdateButton, async () =>
        {
            Busy.Visibility = Visibility.Visible;
            ScanText.Text = "Baixando as definições de vírus mais novas.";
            try
            {
                var r = await SecurityService.UpdateSignatures(CancellationToken.None);
                ScanText.Text = r.Ok ? "Definições de vírus atualizadas." : "Não deu para atualizar. Confira a internet e tente de novo.";
            }
            catch (System.IO.FileNotFoundException ex) { ScanText.Text = ex.Message; }
            finally { Busy.Visibility = Visibility.Collapsed; }
            await Load();
        });

        private void ProcessClick(object sender, RoutedEventArgs e) => Shell.Go("virustotal/conferir");
        private void OpenClick(object sender, RoutedEventArgs e) => Runner.TryOpen("windowsdefender:");
    }
}
