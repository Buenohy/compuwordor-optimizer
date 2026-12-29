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
    /// <summary>Turbo: um objetivo, a lista de ajustes para este PC e um botão que aplica os marcados.</summary>
    public partial class TurboPage : PageBase
    {
        private TurboPlan? _plan;
        private PcInfo? _pc;
        /// <summary>O que a pessoa marcou ou desmarcou; o resto segue a sugestão.</summary>
        private readonly Dictionary<string, bool> _picked = new();
        private readonly HashSet<string> _open = new();
        private bool _busy, _first = true;
        private Task _load = Task.CompletedTask;

        public TurboPage()
        {
            InitializeComponent();
            ShortHeader(Head);
            Picker.Picked += goal =>
            {
                Settings.Goal = goal;
                Settings.Save();
                _picked.Clear();
                GoalBox.Visibility = Visibility.Collapsed;
                _load = Load();
            };
        }

        public override void OnShow(string? argument)
        {
            GoalBox.Visibility = Settings.Goal.Length == 0 || argument == "objetivo" ? Visibility.Visible : Visibility.Collapsed;
            Picker.Select(Settings.Goal);
            if (!_busy) _load = Load();
        }

        internal override Task Ready() => _load;

        private async Task Load()
        {
            if (_pc == null)
            {
                SumTitle.Text = "Analisando as peças deste PC";
                SumText.Text = "Leva alguns segundos e não muda nada.";
                Strip.Visibility = Visibility.Collapsed;
                Reading.Visibility = Visibility.Visible;
            }
            var goal = Settings.Goal;
            var (pc, plan, drift) = await Task.Run(() => { var p = PcInfo.Read(S); return (p, new TurboPlan(S, p, goal), Drifted()); });
            if (goal != Settings.Goal) return; // trocou de objetivo enquanto lia
            (_pc, _plan) = (pc, plan);
            Reading.Visibility = Visibility.Collapsed;
            Strip.Visibility = Visibility.Visible;
            if (_first) { _first = false; foreach (var g in plan.Groups.Where(g => g.ToDo > 0).Take(2)) _open.Add(g.Title); }
            Show(drift);
        }

        /// <summary>Só os ajustes do Windows: a inicialização e os apps mudam por vontade da pessoa, em outros lugares.</summary>
        private static List<ChangeRecord> Drifted() => S.History.Drifted().Where(r => r.Source.StartsWith("ajuste:", StringComparison.Ordinal) && !Settings.DriftKept.Contains(r.Id)).ToList();

        private bool IsPicked(TurboItem i) => !i.Done && (_picked.TryGetValue(i.Id, out var on) ? on : i.Weight == TurboWeight.Suggested);
        private List<TurboItem> Chosen => _plan!.Items.Where(IsPicked).ToList();

        // ---------- desenho ----------

        private void Show(List<ChangeRecord>? drift = null)
        {
            var plan = _plan!;
            int todo = plan.ToDo.Count;
            SumTitle.Text = todo == 0 ? "Este PC já está no Turbo" : Fmt.Count(todo, "ajuste para fazer", "ajustes para fazer");
            var parts = new[] { _pc!.CpuName, _pc.GpuName.Replace("NVIDIA ", "").Replace("AMD ", ""), _pc.Ram > 0 ? Fmt.Whole(_pc.Ram) + " de memória" : "" }.Where(x => x.Length > 0);
            SumText.Text = $"Objetivo: {plan.Goal.Title.ToLower(Fmt.Culture)}. {Fmt.Count(plan.Done, "já está aplicado", "já estão aplicados")}. Calculado para {string.Join(", ", parts)}.";
            var items = plan.Items.Where(i => i.Weight != TurboWeight.Extra || i.Done).ToList();
            Strip.Show(items.Select(i => i.Done ? Level.Ok : i.Weight == TurboWeight.Suggested ? Level.Info : (Level?)null).ToList(), items.Select(i => i.Title + (i.Done ? ": aplicado" : i.Weight == TurboWeight.Suggested ? ": para fazer" : ": opcional")).ToList());

            if (drift != null)
            {
                DriftBox.Visibility = drift.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                DriftBox.Tag = drift;
                DriftText.Text = drift.Count == 0 ? "" : (drift.Count == 1 ? "1 ajuste mudou depois que você aplicou: " : $"{drift.Count} ajustes mudaram depois que você aplicou: ") + Names(drift) + ". Atualizações do Windows costumam fazer isso.";
                Ui.SetAdmin(DriftButton, drift.Any(d => d.NeedsAdmin) && !Elevation.IsAdmin);
            }

            Groups.Children.Clear();
            foreach (var g in plan.Groups) Groups.Children.Add(Section(g));

            var tips = _pc.Tips();
            TipBox.Visibility = tips.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            Tips.Children.Clear();
            for (int i = 0; i < tips.Count; i++) Tips.Children.Add(TipRow(tips[i], i == tips.Count - 1, this));
            ShowBar();
        }

        private static string Names(List<ChangeRecord> list)
        {
            var names = list.Take(3).Select(d => d.Title.Split(':')[0]).ToList();
            return string.Join(", ", names) + (list.Count > 3 ? $" e mais {list.Count - 3}" : "");
        }

        /// <summary>Uma dica de peça ou de BIOS; também aparece em Este PC.</summary>
        internal static Row TipRow(HardwareTip t, bool last, FrameworkElement owner)
        {
            var row = new Row { Icon = t.Icon, Title = t.Title, Description = t.Text, Last = last };
            if (t.Action != null && t.Uri != null)
            {
                var b = new Button { Content = t.Action };
                b.Click += (_, _) => Runner.TryOpen(t.Uri);
                row.Content = b;
            }
            return row;
        }

        private Fold Section(TurboGroup g)
        {
            var normal = g.Items.Where(i => i.Weight != TurboWeight.Extra).ToList();
            var extras = g.Items.Where(i => i.Weight == TurboWeight.Extra).ToList();
            var body = new StackPanel();
            foreach (var i in normal) body.Children.Add(Line(i, i == g.Items[g.Items.Count - 1]));
            if (extras.Count > 0)
            {
                // Separados e nunca marcados sozinhos: ganham pouco e cobram em outra coisa.
                body.Children.Add(new TextBlock { Style = (Style)FindResource("Muted"), Text = "Avançados: ganham pouco e gastam mais energia, processador ou bateria. Só marque se souber o motivo.", Margin = new Thickness(18, 12, 18, 6) });
                foreach (var i in extras) body.Children.Add(Line(i, i == extras[extras.Count - 1]));
            }
            var f = new Fold { Icon = g.Icon, Title = g.Title, IsOpen = _open.Contains(g.Title), Content = body };
            f.Side = g.ToDo > 0 ? g.ToDo + " para fazer" : normal.Count == 0 ? "Só avançados" : normal.All(i => i.Done) ? "Tudo aplicado" : "Só opcionais";
            if (g.ToDo > 0) f.SetResourceReference(Fold.SideBrushProperty, "Accent");
            else if (normal.Count > 0 && normal.All(i => i.Done)) f.SetResourceReference(Fold.SideBrushProperty, "Ok");
            f.Toggled += open => { if (open) _open.Add(g.Title); else _open.Remove(g.Title); };
            return f;
        }

        private FrameworkElement Line(TurboItem i, bool last)
        {
            var row = new Row { Title = i.Title, Description = i.Text, Last = last, Admin = i.NeedsAdmin && !i.Done && !Elevation.IsAdmin };
            var notes = new List<string>();
            if (i.Weight == TurboWeight.Optional && !i.Done) notes.Add("Opcional");
            if (!i.Done && i.When >= ApplyWhen.Explorer) notes.Add(Tweak.WhenText(i.When));
            row.Note = notes.Count == 0 ? null : string.Join(". ", notes) + ".";
            if (i.Done)
            {
                row.Icon = "check-circle.fill";
                row.SetResourceReference(Row.IconBrushProperty, "Ok");
                if (i.CanUndo)
                {
                    var undo = new Button { Content = "Desfazer", Style = (Style)FindResource("Quiet"), Height = 30 };
                    undo.Click += async (_, _) =>
                    {
                        if (i.NeedsAdmin && !await NeedAdmin("Desfazer \"" + i.Title + "\"", "turbo")) return;
                        await Do(undo, async () => { await Task.Run(() => _plan!.Undo(i)); _picked[i.Id] = false; Toast(i.Title + ": desfeito."); Show(); });
                    };
                    row.Content = undo;
                }
                else row.Note = "Já estava assim neste PC.";
                return row;
            }
            var box = new CheckBox { IsChecked = IsPicked(i) };
            System.Windows.Automation.AutomationProperties.SetName(box, i.Title);
            box.Click += (_, _) => { _picked[i.Id] = box.IsChecked == true; ShowBar(); };
            row.Lead = box;
            // Clicar em qualquer ponto da linha também marca.
            row.Cursor = System.Windows.Input.Cursors.Hand;
            row.Background = System.Windows.Media.Brushes.Transparent;
            row.MouseLeftButtonUp += (_, e) => { if (e.OriginalSource is DependencyObject o && !Within(o, box)) { box.IsChecked = box.IsChecked != true; _picked[i.Id] = box.IsChecked == true; ShowBar(); } };
            return row;
        }

        private static bool Within(DependencyObject? o, DependencyObject parent)
        {
            for (; o != null; o = System.Windows.Media.VisualTreeHelper.GetParent(o)) if (o == parent) return true;
            return false;
        }

        private void ShowBar()
        {
            if (_busy || _plan == null) return;
            var chosen = Chosen;
            Bar.Visibility = chosen.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            bool restart = chosen.Any(i => i.When == ApplyWhen.Restart);
            BarText.Text = (chosen.Count == 1 ? "1 ajuste marcado" : chosen.Count + " ajustes marcados") + (restart ? ". Alguns só valem depois de reiniciar o PC." : ".") + " Dá para desfazer cada um.";
            ApplyButton.Content = chosen.Count == 1 ? "Aplicar 1 ajuste" : $"Aplicar {chosen.Count} ajustes";
            Ui.SetAdmin(ApplyButton, chosen.Any(i => i.NeedsAdmin) && !Elevation.IsAdmin);
        }

        // ---------- ações ----------

        private void GoalClick(object sender, RoutedEventArgs e)
        {
            GoalBox.Visibility = GoalBox.IsVisible ? Visibility.Collapsed : Visibility.Visible;
            Picker.Select(Settings.Goal);
            if (GoalBox.IsVisible) Scroll.ScrollToTop();
        }

        private async void ApplyClick(object sender, RoutedEventArgs e)
        {
            var chosen = Chosen;
            if (chosen.Count == 0) return;
            if (chosen.Any(i => i.NeedsAdmin) && !await NeedAdmin("Aplicar estes ajustes", "turbo")) return;
            bool point = Elevation.IsAdmin && Settings.RestorePointBeforeBulk;
            var extras = chosen.Count(i => i.Weight == TurboWeight.Extra);
            var text = (point ? "Antes de começar, o Windows cria um ponto de restauração. " : "") + "Os valores de agora ficam guardados, e cada ajuste tem o seu Desfazer." + (extras > 0 ? $"\n\n{Fmt.Count(extras, "é avançado e pode", "são avançados e podem")} gastar mais energia ou processador." : "");
            if (!await Shell.Ask(chosen.Count == 1 ? "Aplicar 1 ajuste?" : $"Aplicar {chosen.Count} ajustes?", text, "Aplicar")) return;
            await Do(ApplyButton, async () =>
            {
                _busy = true;
                BarProgress.Visibility = Visibility.Visible;
                BarProgress.Value = null;
                try
                {
                    if (point)
                    {
                        BarText.Text = "Criando um ponto de restauração. Pode levar um minuto.";
                        var error = await RestorePoints.Create("Compuword Optimizer: antes do Turbo");
                        if (error != null && !await Shell.Ask("Seguir sem ponto de restauração?", error + " O Compuword Optimizer guarda os valores anteriores do mesmo jeito.", "Seguir")) return;
                    }
                    int done = 0;
                    BarProgress.Value = 0;
                    var failed = await Task.Run(() => _plan!.Apply(chosen, i => Dispatcher.BeginInvoke(new Action(() => { done++; BarText.Text = i.Title; BarProgress.Value = (double)done / chosen.Count; }))));
                    FirstSteps.Done("turbo");
                    Sounds.Play(failed.Count == 0 ? Sounds.Done : Sounds.Alert);
                    if (failed.Count == 0) Toast(chosen.Count == 1 ? "1 ajuste aplicado." : chosen.Count + " ajustes aplicados.");
                    else await Shell.Ask(failed.Count == chosen.Count ? "O Windows recusou os ajustes" : $"{chosen.Count - failed.Count} de {chosen.Count} ajustes aplicados", string.Join("\n", failed.Take(8).Select(f => f.Item.Title + ": " + f.Error.TrimEnd('.') + ".")), "Entendi", false, null, null);
                }
                finally { _busy = false; BarProgress.Visibility = Visibility.Collapsed; }
            });
            _load = Load();
            await _load;
        }

        private void KeepClick(object sender, RoutedEventArgs e)
        {
            if (DriftBox.Tag is not List<ChangeRecord> list) return;
            Settings.DriftKept.RemoveAll(id => S.History.Records.All(r => r.Id != id)); // os que já não existem
            Settings.DriftKept.AddRange(list.Select(r => r.Id));
            Settings.Save();
            DriftBox.Visibility = Visibility.Collapsed;
        }

        private async void DriftClick(object sender, RoutedEventArgs e)
        {
            if (DriftBox.Tag is not List<ChangeRecord> list) return;
            if (list.Any(d => d.NeedsAdmin) && !await NeedAdmin("Aplicar de novo", "turbo")) return;
            await Do(DriftButton, async () =>
            {
                var failed = await Task.Run(() => list.Where(d => { try { S.History.Reapply(d.Id); return false; } catch (Exception ex) { Log.Error("Aplicar de novo: " + d.Title, ex); return true; } }).ToList());
                if (failed.Count > 0) Warn("O Windows recusou: " + Names(failed) + ".");
                else Toast(list.Count == 1 ? "1 ajuste aplicado de novo." : list.Count + " ajustes aplicados de novo.");
            });
            await Load();
        }
    }
}
