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
    public partial class TweaksPage : PageBase
    {
        private static TweakGroup[] Groups => S.Tweaks.Groups;

        public TweaksPage()
        {
            InitializeComponent();
            TabBar.Items = string.Join("|", Groups.Select(g => g.Title));
            TabBar.Changed += _ => { Search.Text = ""; Build(); Scroll.ScrollToTop(); };
            TitleFromTabs(Head, TabBar);
        }

        public override void OnShow(string? argument)
        {
            var i = argument == null ? Math.Max(0, TabBar.Selected) : Math.Max(0, Array.FindIndex(Groups, g => g.Id == argument));
            TabBar.Select(i);
        }

        private string Group => Groups[Math.Max(0, TabBar.Selected)].Id;

        private void SearchChanged(object sender, TextChangedEventArgs e) { if (IsLoaded) Build(); }

        private void Build()
        {
            var text = Search.Text.Trim();
            var list = (text.Length == 0 ? S.Tweaks.All.Where(t => t.Group == Group) : S.Tweaks.All.Where(t => t.Title.Has(text) || t.Description.Has(text))).Where(S.Tweaks.Here).ToList();
            Rows.Children.Clear();
            for (int i = 0; i < list.Count; i++) Rows.Children.Add(Make(list[i], i == list.Count - 1));
            Empty.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            var advice = text.Length == 0 ? S.Tweaks.Suggestions(Group) : new List<ToggleTweak>();
            AdviceBox.Visibility = advice.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            AdviceText.Text = advice.Count == 0 ? "" : (advice.Count == 1 ? "1 ajuste está diferente do sugerido: " : $"{advice.Count} ajustes estão diferentes do sugerido: ") + Join(advice.Select(Verb).ToList()) + ".";
            Ui.SetAdmin(AdviceButton, advice.Any(a => a.NeedsAdmin) && !Elevation.IsAdmin);
        }

        private static string Verb(ToggleTweak t) => t.Advice ?? (t.Recommended == true ? "ligar " : "desligar ") + Lower(t.Title);

        /// <summary>Minúscula no começo, menos em nomes próprios e siglas.</summary>
        private static string Lower(string s)
        {
            if (s.Length < 2 || char.IsUpper(s[1]) || s.StartsWith("Modo de Jogo", StringComparison.Ordinal) || s.StartsWith("Edge", StringComparison.Ordinal) || s.StartsWith("Recall", StringComparison.Ordinal) || s.StartsWith("Cortana", StringComparison.Ordinal)) return s;
            return char.ToLower(s[0], Fmt.Culture) + s.Substring(1);
        }

        private static string Join(List<string> parts)
        {
            if (parts.Count > 3) return string.Join(", ", parts.Take(3)) + $" e mais {parts.Count - 3}";
            return parts.Count == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Count - 1)) + " e " + parts[parts.Count - 1];
        }

        private Row Make(Tweak t, bool last)
        {
            var row = new Row { Title = t.Title, Description = t.Description, Last = last, Admin = t.NeedsAdmin && !Elevation.IsAdmin };
            var side = new StackPanel { Orientation = Orientation.Horizontal };
            if (t.SettingsUri != null)
            {
                var open = new Button { Style = (Style)FindResource("IconButton"), Width = 30, Height = 30, Margin = new Thickness(0, 0, 10, 0) };
                Ui.SetIcon(open, "arrow-square-out");
                System.Windows.Automation.AutomationProperties.SetName(open, "Abrir nas Configurações do Windows");
                open.Click += (_, _) => Runner.TryOpen(t.SettingsUri);
                side.Children.Add(open);
            }
            switch (t)
            {
                case ToggleTweak toggle: side.Children.Add(Toggle(toggle, row)); break;
                case ChoiceTweak choice: side.Children.Add(Pick(choice, row)); break;
            }
            row.Content = side;
            return row;
        }

        private FrameworkElement Toggle(ToggleTweak t, Row row)
        {
            var box = new CheckBox { Style = (Style)FindResource("Switch"), IsThreeState = false };
            System.Windows.Automation.AutomationProperties.SetName(box, t.Title);
            void Refresh()
            {
                var st = t.Read(S.Registry);
                box.IsChecked = st == TweakState.On ? true : st == TweakState.Off ? false : null;
                var parts = new List<string>();
                if (t.Extra) parts.Add("Avançado: ganha pouco e pode piorar outra coisa");
                if (st == TweakState.Mixed) parts.Add("Ligado em parte");
                if (!t.Extra && st != TweakState.Mixed && t.Recommended is { } r && r != (st == TweakState.On)) parts.Add("Sugestão: " + (r ? "ligar" : "desligar"));
                if (t.When >= ApplyWhen.Explorer) parts.Add(Tweak.WhenText(t.When));
                row.Note = parts.Count == 0 ? null : string.Join(". ", parts) + ".";
            }
            Refresh();
            box.Click += async (_, _) =>
            {
                // "Em parte" vira o sugerido; se não houver sugestão, desliga.
                var now = t.Read(S.Registry);
                bool on = now == TweakState.Mixed ? t.Recommended ?? false : now == TweakState.Off;
                Refresh();
                if (t.NeedsAdmin && !await NeedAdmin("Mudar \"" + t.Title + "\"", "ajustes/" + t.Group)) return;
                await Do(box, async () => { await Task.Run(() => S.Tweaks.Set(t, on)); Toast(t.Title + (on ? ": ligado." : ": desligado.") + (t.When == ApplyWhen.NextOpen ? " " + Tweak.WhenText(t.When) + "." : "")); });
                Build();
            };
            return box;
        }

        private FrameworkElement Pick(ChoiceTweak t, Row row)
        {
            var box = new ComboBox { MinWidth = 190 };
            System.Windows.Automation.AutomationProperties.SetName(box, t.Title);
            foreach (var o in t.Options()) box.Items.Add(o);
            box.SelectedIndex = t.Read(S.Registry);
            row.Note = Tweak.WhenText(t.When) is { Length: > 0 } w ? w + "." : null;
            box.SelectionChanged += async (_, _) =>
            {
                var i = box.SelectedIndex;
                if (i < 0 || i == t.Read(S.Registry)) return;
                await Do(box, async () => { await Task.Run(() => S.Tweaks.Set(t, i)); Toast($"{t.Title}: {box.Items[i]}."); });
                box.SelectedIndex = t.Read(S.Registry);
            };
            if (t.Id != "plano-energia" || box.Items.Count == 0) return box;
            // Atalho para criar o plano que o Windows esconde.
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            if (S.Windows.Is10 && box.Items.Cast<string>().All(n => !n.Has("máximo") && !n.Has("ultimate")))
            {
                var add = new Button { Content = "Criar Desempenho máximo", Style = (Style)FindResource("Quiet"), Margin = new Thickness(0, 0, 10, 0) };
                add.Click += async (_, _) => await Do(add, async () =>
                {
                    if (await TweakCatalog.AddUltimatePlan()) { Toast("Plano criado. Escolha na lista para usar."); Build(); }
                    else Warn("Este PC não aceita o plano Desempenho máximo.");
                });
                panel.Children.Add(add);
            }
            panel.Children.Add(box);
            return panel;
        }

        private async void AdviceClick(object sender, RoutedEventArgs e)
        {
            var advice = S.Tweaks.Suggestions(Group);
            if (advice.Any(a => a.NeedsAdmin) && !await NeedAdmin("Aplicar estas sugestões", "ajustes/" + Group)) return;
            var body = new StackPanel();
            var picks = new List<(CheckBox Box, ToggleTweak Tweak)>();
            foreach (var a in advice)
            {
                var c = new CheckBox { Content = char.ToUpper(Verb(a)[0], Fmt.Culture) + Verb(a).Substring(1), IsChecked = true, Margin = new Thickness(0, 5, 0, 5) };
                picks.Add((c, a));
                body.Children.Add(c);
            }
            bool point = Elevation.IsAdmin && Settings.RestorePointBeforeBulk;
            if (!await Shell.Ask("Aplicar sugestões", "Desmarque o que você não quer mudar. Dá para desfazer cada um depois, em Reparo." + (point ? " Antes de começar, o Windows cria um ponto de restauração." : ""), "Aplicar", false, body)) return;
            var chosen = picks.Where(p => p.Box.IsChecked == true).Select(p => p.Tweak).ToList();
            if (chosen.Count == 0) return;
            await Do(AdviceButton, async () =>
            {
                if (point)
                {
                    Toast("Criando um ponto de restauração. Pode levar um minuto.", "clock-counter-clockwise", "Info");
                    var error = await RestorePoints.Create("Compuword Optimizer: antes dos ajustes");
                    if (error != null && !await Shell.Ask("Seguir sem ponto de restauração?", error + " O Compuword Optimizer guarda os valores anteriores do mesmo jeito.", "Seguir")) return;
                }
                var failed = new List<string>();
                await Task.Run(() =>
                {
                    foreach (var t in chosen)
                        try { S.Tweaks.Set(t, t.Recommended == true); }
                        catch (Exception ex) { Log.Error(t.Title, ex); failed.Add(t.Title); }
                });
                if (failed.Count > 0) Warn("O Windows recusou: " + string.Join(", ", failed) + ".");
                else Toast(Fmt.Count(chosen.Count, "ajuste aplicado.", "ajustes aplicados."));
            });
            Build();
        }
    }
}
