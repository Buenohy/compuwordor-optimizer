using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using CMOptimizer.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views
{
    /// <summary>Backups: pontos de restauração do Windows e o que o app guardou.</summary>
    public partial class BackupPage : PageBase
    {
        private Task _load = Task.CompletedTask;

        public BackupPage()
        {
            InitializeComponent();
            ShortHeader(Head);
            Ui.SetAdmin(CreateButton, !Elevation.IsAdmin);
            Ui.SetAdmin(OnButton, !Elevation.IsAdmin);
        }

        public override void OnShow(string? argument)
        {
            var changes = S.History.Records.Count;
            ChangesRow.Description = changes == 0 ? "Nenhuma mudança em vigor." : Fmt.Count(changes, "mudança em vigor", "mudanças em vigor") + ". O valor anterior de cada uma está guardado.";
            _load = Load();
        }

        internal override Task Ready() => _load;

        private async Task Load()
        {
            var (points, on, drivers) = await Task.Run(() => (Safe(), RestorePoints.IsOn(S.Registry), new RemovedStore(AppPaths.RemovedDrivers).List().Count));
            DriversRow.Description = drivers == 0 ? "Nenhuma cópia guardada. Ao remover um driver, o Compuword Optimizer guarda uma cópia dele antes." : Fmt.Count(drivers, "cópia guardada", "cópias guardadas") + ". Dá para devolver na página Drivers.";
            OffBox.Visibility = on == false && points.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            PointsTitle.Text = points.Count == 0 ? "Pontos de restauração" : $"Pontos de restauração ({points.Count})";
            NoPoints.Visibility = points.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            // Sem administrador, o Windows não conta quais pontos existem.
            bool blind = points.Count == 0 && !Elevation.IsAdmin && on != false;
            NoPoints.Title = blind ? "O Windows só mostra os pontos para administradores" : "Nenhum ponto ainda";
            NoPoints.Description = blind ? "Abra o Compuword Optimizer como administrador para ver, criar e voltar a um ponto." : "Um ponto guarda os arquivos do Windows, os programas e os drivers. Se algo der errado, o PC volta para como estava. Seus documentos não mudam.";
            if (blind && NoPoints.Content == null)
            {
                var b = new Button { Content = "Abrir como administrador" };
                Ui.SetAdmin(b, true);
                b.Click += (_, _) => Shell.Elevate("backups");
                NoPoints.Content = b;
            }
            Points.Children.Clear();
            for (int i = 0; i < points.Count; i++) Points.Children.Add(Line(points[i], i == points.Count - 1));
        }

        private static List<RestorePoint> Safe()
        {
            try { return RestorePoints.List(); } catch (Exception ex) { Log.Warn("Pontos de restauração: " + ex.Message); return new List<RestorePoint>(); }
        }

        private Row Line(RestorePoint p, bool last)
        {
            var row = new Row { Icon = "clock-counter-clockwise", Title = p.Name.Or("Ponto " + p.Number), Description = p.Date == DateTime.MinValue ? p.Reason : $"{p.Date.ToString("dddd, d 'de' MMMM, HH:mm", Fmt.Culture)}. {p.Reason}", Last = last };
            var go = new Button { Content = "Voltar para aqui" };
            Ui.SetAdmin(go, !Elevation.IsAdmin);
            go.Click += async (_, _) => await Restore(go, p);
            var delete = new Button { Style = (Style)FindResource("IconButton"), Margin = new Thickness(6, 0, -8, 0) };
            Ui.SetIcon(delete, "trash");
            System.Windows.Automation.AutomationProperties.SetName(delete, "Apagar este ponto");
            delete.Click += async (_, _) => await Delete(delete, p);
            row.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { go, delete } };
            return row;
        }

        private async void CreateClick(object sender, RoutedEventArgs e)
        {
            if (!await NeedAdmin("Criar um ponto de restauração", "backups")) return;
            await Do(CreateButton, async () =>
            {
                CreateButton.Content = "Criando...";
                Working.Visibility = Visibility.Visible;
                try
                {
                    var error = await RestorePoints.Create("Compuword Optimizer: criado por você");
                    if (error != null) { Warn(error); return; }
                    FirstSteps.Done("ponto");
                    Sounds.Play(Sounds.Done);
                    Toast("Ponto de restauração criado.");
                }
                finally { CreateButton.Content = "Criar ponto agora"; Working.Visibility = Visibility.Collapsed; }
            });
            await Load();
        }

        private async Task Restore(Button b, RestorePoint p)
        {
            if (!await NeedAdmin("Voltar a um ponto de restauração", "backups")) return;
            if (!await Shell.Ask("Voltar o Windows para este ponto?",
                $"\"{p.Name}\", de {p.Date.ToString("g", Fmt.Culture)}.\n\nProgramas, drivers e atualizações instalados depois dele saem. Seus documentos não mudam. O PC reinicia em seguida e pode levar meia hora: salve o que estiver aberto e, em notebook, ligue na tomada.",
                "Voltar e reiniciar", true)) return;
            await Do(b, async () =>
            {
                Working.Visibility = Visibility.Visible;
                try
                {
                    var error = await RestorePoints.Restore(p.Number);
                    if (error != null) { Warn(error); return; }
                    Runner.TryOpen("shutdown.exe", "/r /t 5");
                    Toast("O PC reinicia em 5 segundos para voltar ao ponto.", "clock-counter-clockwise", "Info");
                }
                finally { Working.Visibility = Visibility.Collapsed; }
            });
        }

        private async Task Delete(Button b, RestorePoint p)
        {
            if (!await NeedAdmin("Apagar um ponto de restauração", "backups")) return;
            if (!await Shell.Ask("Apagar este ponto?", $"\"{p.Name}\", de {p.Date.ToString("g", Fmt.Culture)}. Não dá para recuperar depois.", "Apagar", true)) return;
            await Do(b, async () => { var error = await RestorePoints.Delete(p.Number); if (error != null) Warn(error); else Toast("Ponto apagado."); });
            await Load();
        }

        private async void TurnOnClick(object sender, RoutedEventArgs e)
        {
            if (!await NeedAdmin("Ligar a Proteção do Sistema", "backups")) return;
            await Do(OnButton, async () => { var error = await RestorePoints.TurnOn(); if (error != null) Warn(error); else Toast("Proteção do Sistema ligada. O Windows usa até 5% do disco para os pontos."); });
            await Load();
        }

        private void ChangesClick(object sender, RoutedEventArgs e) => Shell.Go("reparo/mudancas");
        private void DriversClick(object sender, RoutedEventArgs e) => Shell.Go("drivers");

        private async void ExportClick(object sender, RoutedEventArgs e) => await Do(ExportButton, async () =>
        {
            var file = await Task.Run(() => RecordExport.Save(RecordExport.Build(S), "Registro do Compuword Optimizer"));
            Toast("Salvo: " + System.IO.Path.GetFileName(file));
            Runner.Reveal(file);
        });
    }
}
