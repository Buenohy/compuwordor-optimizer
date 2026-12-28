using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views.Bench
{
    /// <summary>
    /// A ficha técnica da ordem de serviço, no formato que a Compuword cola no Conta Azul: hardware
    /// coletado na hora (CPU, placas, memória pente a pente, discos com saúde via smartctl, bateria),
    /// mais os dois campos que só o técnico sabe (bateria 3V no multímetro e a fonte na etiqueta).
    /// O texto sai editável: o técnico ajusta e copia; o que ficou vai junto no envio ao GLPI.
    /// </summary>
    internal sealed class SpecTab
    {
        private readonly BenchContext _ctx;
        private readonly TextBox _cmos = new TextBox { Width = 130 };
        private readonly TextBox _psuMaker = new TextBox { Width = 120 };
        private readonly TextBox _psuModel = new TextBox { Width = 150 };
        private readonly TextBox _psuWatts = new TextBox { Width = 70 };
        private readonly Button _build = new Button { Content = "Montar a ficha" };
        private readonly Button _copy = new Button { Content = "Copiar ficha", Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
        private readonly Button _copyList = new Button { Content = "Copiar checklist", Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };
        private readonly TextBlock _status = BenchUi.Status();
        private readonly TextBox _sheet = Box();
        private readonly TextBox _checklist = Box();

        public FrameworkElement Root { get; }

        public SpecTab(BenchContext ctx)
        {
            _ctx = ctx;
            _cmos.Text = ctx.Extras.CmosBattery ?? "";
            _psuMaker.Text = ctx.Extras.PsuMaker ?? "";
            _psuModel.Text = ctx.Extras.PsuModel ?? "";
            _psuWatts.Text = ctx.Extras.PsuWatts ?? "";
            if (ctx.Extras.SpecText is { } kept)
            {
                _sheet.Text = kept;
                _sheet.Visibility = Visibility.Visible;
                _copy.IsEnabled = true;
                _status.Text = "Ficha montada neste atendimento. Monte de novo se trocou peça.";
            }
            if (ctx.Extras.NotebookText is { } list)
            {
                _checklist.Text = list;
                _checklist.Visibility = _copyList.Visibility = Visibility.Visible;
            }

            _build.Click += async (_, _) => await BenchUi.Guard(Build, _build, _copy, _copyList);
            _copy.Click += (_, _) => CopySheet();
            _copyList.Click += (_, _) => CopyChecklist();

            var manual = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            manual.Children.Add(BenchUi.Field("Bateria 3V (multímetro)", _cmos));
            manual.Children.Add(BenchUi.Field("Fonte — marca", _psuMaker));
            manual.Children.Add(BenchUi.Field("Fonte — modelo", _psuModel));
            manual.Children.Add(BenchUi.Field("Fonte — watts", _psuWatts));

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            buttons.Children.Add(_build);
            buttons.Children.Add(_copy);
            buttons.Children.Add(_copyList);

            var root = new StackPanel();
            root.Children.Add(manual);
            root.Children.Add(buttons);
            root.Children.Add(_status);
            root.Children.Add(_sheet);
            root.Children.Add(_checklist);
            Root = root;
        }

        /// <summary>O "Tentar de novo" da página cai aqui.</summary>
        public async void Retry() => await BenchUi.Guard(Build, _build, _copy, _copyList);

        private static TextBox Box() => new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new FontFamily("Consolas"),
            MinHeight = 200,
            MaxHeight = 380,
            Margin = new Thickness(0, 10, 0, 0),
            Visibility = Visibility.Collapsed
        };

        private async Task Build()
        {
            _ctx.Flow.Start(BenchFlow.Spec);
            _status.Text = "Lendo o hardware (uns segundos)...";
            // Grava os campos manuais já: se a coleta falhar no meio, o que foi digitado não se perde.
            KeepManual();
            var x = _ctx.Extras;
            try
            {
                var (data, battery) = await Task.Run(async () =>
                {
                    var d = SpecSheet.Collect(AppServices.Current);
                    d.CmosBattery = x.CmosBattery ?? "";
                    d.PsuMaker = x.PsuMaker ?? "";
                    d.PsuModel = x.PsuModel ?? "";
                    d.PsuWatts = x.PsuWatts ?? "";
                    d.BitLockerLine = x.BitLocker ?? "";
                    var b = BatteryInfo.Read();
                    if (b != null) d.BatteryLine = BatteryInfo.Line(b);
                    await FillDisks(d).ConfigureAwait(false);
                    return (d, b);
                });

                _sheet.Text = SpecSheet.Text(data);
                _sheet.Visibility = Visibility.Visible;
                _copy.IsEnabled = true;
                if (data.IsLaptop)
                {
                    // O checklist preenchido pelo técnico não é descartado por remontar a ficha.
                    if (_checklist.Text.Length == 0) _checklist.Text = SpecSheet.NotebookText(data);
                    _checklist.Visibility = _copyList.Visibility = Visibility.Visible;
                }
                _ctx.Extras.SpecText = _sheet.Text;
                _ctx.Extras.BatteryWearPct = battery?.WearPct;
                _ctx.Extras.BatteryCycles = battery?.CycleCount;
                _ctx.KeepExtras();
                _status.Text = $"Ficha pronta: {data.Disks.Count} disco(s), {data.Ram.Count} pente(s). Confira, ajuste e copie.";
                _ctx.Flow.Finish(BenchFlow.Spec);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ctx.Flow.Fail(BenchFlow.Spec, ex.GetBaseException().Message);
                _status.Text = ex.GetBaseException().Message;
            }
        }

        /// <summary>Os discos com saúde: enumeração da corrida (sem o pendrive do kit) + smartctl + volumes.</summary>
        private async Task FillDisks(SpecData d)
        {
            var smart = SmartCtl.Locate(_ctx.ToolsFolder);
            foreach (var drive in BenchProbe.RealDrives(BenchProbe.KitDisk(_ctx.Folder)).OrderBy(x => x.Number))
            {
                SmartData? sd = null;
                if (smart != null)
                {
                    try { sd = await smart.Read(drive.Number).ConfigureAwait(false); }
                    catch (Exception ex) when (ex is not OperationCanceledException) { Log.Warn($"Ficha: SMART do disco {drive.Number} falhou: {ex.Message}"); }
                }
                var (used, free) = VolumeSpace(drive.Number);
                var model = sd?.Model is { Length: > 0 } m ? m : drive.Model;
                d.Disks.Add(new SpecDisk
                {
                    Model = model,
                    Maker = SpecSheet.DiskMaker(model),
                    Kind = sd?.Kind is { Length: > 0 } and not "Disco" ? sd.Kind : drive.Kind,
                    SizeBytes = drive.Size,
                    HealthPct = sd?.Smart.LifeUsedPct is { } life ? 100 - life : null,
                    HealthWord = Health(sd),
                    TempC = sd?.Temp,
                    UsedBytes = used,
                    FreeBytes = free,
                    Hours = sd?.Hours,
                    WrittenBytes = sd?.WrittenBytes,
                    WrittenApprox = sd?.WrittenApprox ?? false
                });
            }
        }

        /// <summary>A mesma régua do campo "Disco estado" do GLPI: ficha e bloco nunca discordam do mesmo disco.</summary>
        private static string Health(SmartData? sd) => sd == null ? "" :
            BenchFields.Health(new BenchDisk { Smart = sd.Smart, SelfTest = sd.SelfTest ?? "", MaxTemp = sd.Temp }, new BenchLimits()) switch
            {
                "Falhando" => "falhando",
                "Atenção" => "atenção",
                _ => "saudável"
            };

        /// <summary>Usado e livre somando os volumes com letra do disco. Sem MSFT_Partition (Win7), fica em branco.</summary>
        private static (long? Used, long? Free) VolumeSpace(int disk)
        {
            var volumes = BenchProbe.DiskVolumes(disk);
            if (volumes.Count == 0) return (null, null);
            return (volumes.Sum(v => v.TotalSize - v.TotalFreeSpace), volumes.Sum(v => v.TotalFreeSpace));
        }

        private void CopySheet()
        {
            _ctx.Extras.SpecText = _sheet.Text;
            KeepManual();
            BenchUi.Copy(_sheet.Text, "Ficha copiada. Cole na OS do Conta Azul.");
        }

        private void CopyChecklist()
        {
            _ctx.Extras.NotebookText = _checklist.Text;
            KeepManual();
            BenchUi.Copy(_checklist.Text, "Checklist copiado.");
        }

        /// <summary>Os campos manuais valem o atendimento inteiro: ninguém digita a fonte duas vezes.</summary>
        private void KeepManual()
        {
            static string? OrNull(string s) { var t = s.Trim(); return t.Length == 0 ? null : t; }
            _ctx.Extras.CmosBattery = OrNull(_cmos.Text);
            _ctx.Extras.PsuMaker = OrNull(_psuMaker.Text);
            _ctx.Extras.PsuModel = OrNull(_psuModel.Text);
            _ctx.Extras.PsuWatts = OrNull(_psuWatts.Text);
            _ctx.KeepExtras();
        }
    }
}
