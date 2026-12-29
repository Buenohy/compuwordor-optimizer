using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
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
        private readonly TextBox _psuSeal = new TextBox { Width = 120, ToolTip = "80 Plus, 80 Plus Bronze, Gold..." };
        private readonly WrapPanel _ramRow = new WrapPanel { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed };
        private readonly List<(string Slot, ComboBox Box)> _ramBoxes = new List<(string, ComboBox)>();
        private readonly Button _build = new Button { Content = "Montar a ficha" };
        private readonly Button _copy = new Button { Content = "Copiar ficha", Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
        private readonly Button _copyList = new Button { Content = "Copiar checklist", Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };
        private readonly Button _copySmart = new Button { Content = "Copiar SMART completo", Margin = new Thickness(8, 0, 0, 0), IsEnabled = false, ToolTip = "Todos os atributos com valor, pior, limite e bruto (estilo Victoria/HD Sentinel); vai também no anexo HTML." };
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
            _psuSeal.Text = ctx.Extras.PsuSeal ?? "";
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
            _copySmart.IsEnabled = ctx.Extras.SmartFull is { Length: > 0 };
            _copySmart.Click += (_, _) =>
            {
                if (_ctx.Extras.SmartFull is { Length: > 0 } full) BenchUi.Copy(full, "SMART completo copiado.");
            };

            // A bateria numa linha e a fonte inteira na de baixo, como o Gabriel pediu (28/12).
            var cmosRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            cmosRow.Children.Add(BenchUi.Field("Bateria 3V (multímetro)", _cmos));
            var psuRow = new WrapPanel { Orientation = Orientation.Horizontal };
            psuRow.Children.Add(BenchUi.Field("Fonte — marca", _psuMaker));
            psuRow.Children.Add(BenchUi.Field("Fonte — modelo", _psuModel));
            psuRow.Children.Add(BenchUi.Field("Fonte — watts", _psuWatts));
            psuRow.Children.Add(BenchUi.Field("Fonte — selo (80 Plus...)", _psuSeal));

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            buttons.Children.Add(_build);
            buttons.Children.Add(_copy);
            buttons.Children.Add(_copySmart);
            buttons.Children.Add(_copyList);

            var root = new StackPanel();
            root.Children.Add(cmosRow);
            root.Children.Add(psuRow);
            root.Children.Add(_ramRow);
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
                var (data, battery, smartFull) = await Task.Run(async () =>
                {
                    var d = SpecSheet.Collect(AppServices.Current);
                    d.CmosBattery = x.CmosBattery ?? "";
                    d.PsuMaker = x.PsuMaker ?? "";
                    d.PsuModel = x.PsuModel ?? "";
                    d.PsuWatts = x.PsuWatts ?? "";
                    d.PsuSeal = x.PsuSeal ?? "";
                    d.BitLockerLine = x.BitLocker ?? "";
                    ApplyRamMakers(d, x.RamMakers);
                    var b = BatteryInfo.Read();
                    if (b != null) d.BatteryLine = BatteryInfo.Line(b);
                    var tables = await FillDisks(d).ConfigureAwait(false);
                    return (d, b, tables);
                });

                // "Novo atendimento" no meio da coleta troca os Extras: esta ficha é do PC anterior
                // e gravá-la contaminaria o atendimento novo.
                if (!ReferenceEquals(x, _ctx.Extras))
                {
                    _status.Text = "O atendimento mudou durante a coleta: esta ficha foi descartada. Monte de novo.";
                    return;
                }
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
                _ctx.Extras.SmartFull = smartFull;
                _copySmart.IsEnabled = smartFull is { Length: > 0 };
                _ctx.KeepExtras();
                // A ficha já está na tela; a busca de marcas no GLPI (rede) não atrasa quem só quer ler.
                await RefreshRamBoxes(data);
                _status.Text = $"Ficha pronta: {data.Disks.Count} disco(s), {data.Ram.Count} pente(s). Confira, ajuste e copie." +
                    (data.Ram.Any(r => r.Maker.Length == 0) ? "\nPente sem marca? Escolha nos campos acima e monte de novo." : "");
                _ctx.Flow.Finish(BenchFlow.Spec);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ctx.Flow.Fail(BenchFlow.Spec, ex.GetBaseException().Message);
                _status.Text = ex.GetBaseException().Message;
            }
        }

        /// <summary>Os discos com saúde: enumeração da corrida (sem o pendrive do kit) + smartctl + volumes.</summary>
        private async Task<string?> FillDisks(SpecData d)
        {
            var full = new StringBuilder();
            var smart = SmartCtl.Locate(_ctx.ToolsFolder);
            // Sem smartctl (ou disco que ele não alcança), a temperatura ainda sai: o Windows responde
            // direto (STORAGE_TEMPERATURE / NVMe). A leitura abre handle em todo disco físico, então só
            // roda se algum disco ficar sem temperatura — com smartctl no kit, nunca.
            Dictionary<string, HeatReading>? fallback = null;
            double? Fallback(int disk) =>
                (fallback ??= DiskHeat.Read().ToDictionary(h => h.Key)).TryGetValue(DiskHeat.Key(disk), out var r) ? r.Now : null;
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
                    TempC = sd?.Temp ?? Fallback(drive.Number),
                    UsedBytes = used,
                    FreeBytes = free,
                    Hours = sd?.Hours,
                    StartStop = sd?.StartStop,
                    WrittenBytes = sd?.WrittenBytes,
                    WrittenApprox = sd?.WrittenApprox ?? false
                });
                // A tabela SMART completa (estilo Victoria): todos os atributos, com o limite que o valor deve superar.
                if (sd != null && SmartCtl.FullTable(sd) is { Length: > 0 } table)
                {
                    if (full.Length > 0) full.AppendLine();
                    full.AppendLine($"=== Disco {drive.Number}: {model.Or("sem modelo")} ===");
                    full.Append(table); // toda tabela não vazia já termina em quebra de linha
                }
            }
            return full.Length > 0 ? full.ToString() : null;
        }

        /// <summary>
        /// A marca que o técnico escolheu para cada pente vence a do SMBIOS (que muitas vezes vem vazia).
        /// Formato novo "slot=marca|...": casa pelo slot, então tirar um pente não passa a marca dele
        /// para o vizinho. Sem "=", é o formato antigo posicional (extras de versões anteriores).
        /// </summary>
        internal static void ApplyRamMakers(SpecData d, string? kept)
        {
            if (kept == null) return;
            var parts = kept.Split('|');
            if (kept.IndexOf('=') < 0)
            {
                for (int i = 0; i < d.Ram.Count && i < parts.Length; i++)
                    if (parts[i].Trim() is { Length: > 0 } m) d.Ram[i].Maker = m;
                return;
            }
            foreach (var part in parts)
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                var slot = part.Substring(0, eq).Trim();
                var maker = part.Substring(eq + 1).Trim();
                if (maker.Length == 0) continue;
                for (int i = 0; i < d.Ram.Count; i++)
                    if (SlotKey(d.Ram[i].Slot, i).Same(slot)) { d.Ram[i].Maker = maker; break; }
            }
        }

        /// <summary>A chave de um pente: o slot do SMBIOS; placa que não nomeia slots cai na posição.</summary>
        internal static string SlotKey(string slot, int index) =>
            slot.Trim() is { Length: > 0 } s ? s : "#" + (index + 1);

        /// <summary>Um campo de marca por pente, com as marcas que o GLPI já conhece na lista (sessão aberta).</summary>
        private async Task RefreshRamBoxes(SpecData d)
        {
            if (_ctx.MakerCatalog == null && _ctx.GlpiOpen is { } glpi)
            {
                try { _ctx.MakerCatalog = await glpi.MemoryMakers(); }
                catch (Exception ex) when (ex is not OperationCanceledException) { Log.Warn("Ficha: marcas de memória do GLPI indisponíveis: " + ex.Message); }
            }
            _ramRow.Children.Clear();
            _ramBoxes.Clear();
            for (int i = 0; i < d.Ram.Count; i++)
            {
                var box = new ComboBox { IsEditable = true, Width = 140, Text = d.Ram[i].Maker };
                if (_ctx.MakerCatalog is { Count: > 0 } makers) box.ItemsSource = makers;
                _ramBoxes.Add((SlotKey(d.Ram[i].Slot, i), box));
                _ramRow.Children.Add(BenchUi.Field($"Pente {i + 1} ({d.Ram[i].Slot.Or("slot ?")}) — marca", box));
            }
            _ramRow.Visibility = d.Ram.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>A mesma régua do campo "Disco estado" do GLPI: ficha e bloco nunca discordam do mesmo disco.</summary>
        private static string Health(SmartData? sd) =>
            // Sem leitura de verdade (smartctl não alcançou o disco: RAID, ponte USB) não dá para
            // chamar de "saudável" — contadores zerados ali são ausência de dado, não saúde.
            sd == null || (sd.Smart.Verdict == "desconhecido" && sd.Attrs == null && sd.NvmeLog == null) ? "" :
            BenchFields.Health(new BenchDisk { Smart = sd.Smart, SelfTest = sd.SelfTest ?? "", MaxTemp = sd.Temp }, new BenchLimits()) switch
            {
                "Falhando" => "falhando",
                "Atenção" => "atenção",
                _ => "saudável"
            };

        /// <summary>Usado e livre somando os volumes com letra do disco. Sem MSFT_Partition (Win7), fica em branco.</summary>
        private static (long? Used, long? Free) VolumeSpace(int disk)
        {
            try
            {
                var volumes = BenchProbe.DiskVolumes(disk);
                if (volumes.Count == 0) return (null, null);
                return (volumes.Sum(v => v.TotalSize - v.TotalFreeSpace), volumes.Sum(v => v.TotalFreeSpace));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Volume que sumiu entre enumerar e medir (pendrive tirado) não pode derrubar a ficha inteira.
                Log.Warn($"Ficha: espaço do disco {disk} não medido: {ex.Message}");
                return (null, null);
            }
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
            _ctx.Extras.PsuSeal = OrNull(_psuSeal.Text);
            // O checklist digitado persiste mesmo sem clicar em Copiar (religar o PC não o perde).
            if (_checklist.Text.Trim().Length > 0) _ctx.Extras.NotebookText = _checklist.Text;
            if (_ramBoxes.Count > 0)
                _ctx.Extras.RamMakers = OrNull(string.Join("|", _ramBoxes
                    .Where(p => p.Box.Text.Trim().Length > 0).Select(p => p.Slot + "=" + p.Box.Text.Trim())));
            _ctx.KeepExtras();
        }
    }
}
