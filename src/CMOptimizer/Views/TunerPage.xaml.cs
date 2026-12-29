using System;
using System.Collections.Generic;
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
    /// <summary>Ajustes por app: o cache de cada programa e as opções dele que pesam no PC.</summary>
    public partial class TunerPage : PageBase
    {
        private List<TunedApp> _apps = new();
        private readonly HashSet<string> _open = new();
        private bool _first = true;
        private Task _load = Task.CompletedTask;
        private CancellationTokenSource? _cts;

        public TunerPage() { InitializeComponent(); ShortHeader(Head); }

        public override void OnShow(string? argument)
        {
            if (argument != null) _open.Add(argument);
            _load = Load(true);
        }

        public override void OnHide() => _cts?.Cancel();
        internal override Task Ready() => _load;

        private async Task Load(bool measure)
        {
            var ct = Tasks.Restart(ref _cts);
            if (_apps.Count == 0) Reading.Visibility = Visibility.Visible;
            try
            {
                // Primeiro a lista, na hora; o tamanho dos caches pode demorar.
                var apps = Samples.Tuned?.Invoke();
                if (apps == null && _apps.Count == 0) { _apps = await Task.Run(() => S.Tuner.Read(false, ct), ct); Show(); }
                _apps = apps ?? await Task.Run(() => S.Tuner.Read(measure, ct), ct);
                if (_first) { _first = false; if (_open.Count == 0 && _apps.FirstOrDefault(a => a.ToDo.Count > 0) is { } a) _open.Add(a.Id); }
                Show();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Log.Error("Ajustes por app", ex); Warn("Não deu para ler os programas: " + ex.GetBaseException().Message); }
            finally { if (!ct.IsCancellationRequested) Reading.Visibility = Visibility.Collapsed; }
        }

        private List<TunedApp> Cleanable => _apps.Where(a => a.Cache is { CanClean: true }).ToList();

        private void Show()
        {
            var scanned = _apps.Where(a => a.Cache is { Scanned: true }).ToList();
            long total = scanned.Sum(a => a.Cache!.Bytes), ready = Cleanable.Sum(a => a.Cache!.Bytes);
            var open = scanned.Where(a => a.Cache!.InUse && a.Cache.Bytes > 0).ToList();
            if (scanned.Count > 0 || !Reading.IsVisible)
            {
                CacheNumber.Text = total == 0 ? "Limpo" : Fmt.Bytes(total);
                CacheText.Text = total == 0 ? "Nada para apagar agora." : (open.Count == 0 ? "" : $"{Fmt.Count(open.Count, "app aberto fica", "apps abertos ficam")} de fora: {string.Join(", ", open.Take(3).Select(a => a.Name))}{(open.Count > 3 ? "..." : "")}. ") + "Senhas, conversas, jogos e saves não são tocados.";
                CleanButton.Content = ready == 0 ? "Limpar tudo" : "Limpar " + Fmt.Bytes(ready);
            }
            CleanButton.IsEnabled = ready > 0;
            Apps.Children.Clear();
            foreach (var a in _apps) Apps.Children.Add(Section(a));
            EmptyBox.Visibility = _apps.Count == 0 && !Reading.IsVisible ? Visibility.Visible : Visibility.Collapsed;
        }

        private Fold Section(TunedApp a)
        {
            var todo = a.ToDo.Count;
            var body = new StackPanel();
            if (a.Cache is { Scanned: true, Bytes: > 0 } c)
            {
                var row = new Row { Icon = "broom", Title = "Cache: " + Fmt.Bytes(c.Bytes), Description = c.InUse ? "O programa está aberto. Feche para limpar." : c.Note, Last = a.Tunes.Count == 0 && a.Note == null };
                var b = new Button { Content = "Limpar", IsEnabled = c.CanClean };
                b.Click += async (_, _) => await Clean(b, new List<TunedApp> { a });
                row.Content = b;
                body.Children.Add(row);
            }
            for (int i = 0; i < a.Tunes.Count; i++) body.Children.Add(Option(a, a.Tunes[i], i == a.Tunes.Count - 1 && a.Note == null));
            if (a.Note != null) body.Children.Add(new TextBlock { Style = (Style)FindResource("Muted"), Text = a.Note, Margin = new Thickness(18, 12, 18, 14), MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left });
            if (body.Children.Count == 0) body.Children.Add(new TextBlock { Style = (Style)FindResource("Muted"), Text = "O cache está limpo, e este programa não tem opções para ajustar por aqui.", Margin = new Thickness(18, 13, 18, 14) });

            var f = new Fold { Icon = a.Glyph, Title = a.Name, IsOpen = _open.Contains(a.Id), Content = body };
            var parts = new List<string>();
            if (a.Cache is { Scanned: true, Bytes: > 0 } cache) parts.Add(Fmt.Bytes(cache.Bytes) + " de cache");
            if (a.Processes.Any(ProcessNames.IsRunning)) parts.Add("aberto agora");
            if (a.Tunes.Count > 0) parts.Add(Fmt.Count(a.Tunes.Count, "opção", "opções"));
            f.Text = string.Join(", ", parts) is { Length: > 0 } t ? char.ToUpper(t[0], Fmt.Culture) + t.Substring(1) : "Cache limpo";
            if (todo > 0) { f.Side = Fmt.Count(todo, "sugestão", "sugestões"); f.SetResourceReference(Fold.SideBrushProperty, "Accent"); }
            f.Toggled += open => { if (open) _open.Add(a.Id); else _open.Remove(a.Id); };
            LoadIcon(a, f);
            return f;
        }

        private static async void LoadIcon(TunedApp a, Fold f) { if (a.Exe != null && await Task.Run(() => AppIcons.Get(a.Exe)) is { } image) f.Image = image; }

        private Row Option(TunedApp a, AppTune t, bool last)
        {
            var on = t.On;
            var row = new Row { Icon = t.Icon, Title = t.Title, Description = t.Text, Last = last, Admin = t.NeedsAdmin && !Elevation.IsAdmin };
            row.Note = t.Recommended is { } r && on is { } now && now != r ? "Sugestão: " + (r ? "ligar" : "desligar") + "." : null;
            var box = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = on };
            System.Windows.Automation.AutomationProperties.SetName(box, a.Name + ": " + t.Title);
            box.Click += async (_, _) =>
            {
                bool want = on == null ? t.Recommended ?? true : !on.Value;
                box.IsChecked = on; // só muda na tela depois de mudar de verdade
                if (t.NeedsAdmin && !await NeedAdmin("Mudar esta opção", "apps/" + a.Id)) return;
                if (t.CloseFirst && a.Open && !await CloseApp(a)) return;
                await Do(box, async () =>
                {
                    await Task.Run(() => S.Tuner.Set(t, want));
                    Toast($"{a.Name}, {t.Title.ToLower(Fmt.Culture)}: {(want ? "ligado" : "desligado")}." + (t.NeedsAdmin && a.Open ? " Vale quando você abrir o programa de novo." : ""));
                });
                Show();
            };
            row.Content = box;
            return row;
        }

        /// <summary>O programa grava as próprias opções ao sair e passaria por cima da mudança: precisa estar fechado.</summary>
        private async Task<bool> CloseApp(TunedApp a)
        {
            if (!await Shell.Ask($"Fechar {a.Name}?", $"O {a.Name} está aberto e grava as opções dele ao sair, por cima desta mudança. O Compuword Optimizer fecha o programa, muda a opção, e você abre de novo quando quiser.", "Fechar e mudar")) return false;
            var errors = await Task.Run(() =>
            {
                bool Game(ProcGroup g) => g.Path?.Has(@"\steamapps\") == true; // os jogos moram dentro da pasta da Steam
                var open = ProcessService.Read();
                if (a.Id == "steam" && open.FirstOrDefault(g => Game(g) && S.Game.Library.Match(g.Path!, Settings) != null) is { } game) return new List<string> { $"{game.Title} está aberto pela Steam e fecharia junto. Feche o jogo antes." };
                if (a.Leave != null)
                {
                    a.Leave();
                    for (int i = 0; i < 60 && a.Open; i++) Thread.Sleep(250);
                    if (!a.Open) return new List<string>();
                }
                var groups = ProcessService.Read().Where(g => !Game(g) && (g.Items.Any(i => a.Processes.Any(p => p.Same(i.Name))) || (g.Path != null && a.Exe != null && SafePath.Inside(g.Path, System.IO.Path.GetDirectoryName(a.Exe)!)))).ToList();
                var list = groups.SelectMany(g => ProcessService.End(g, true)).ToList();
                for (int i = 0; i < 20 && a.Open; i++) Thread.Sleep(250);
                return list;
            });
            if (!a.Open) return true;
            Warn(errors.FirstOrDefault() ?? $"O {a.Name} continua aberto. Feche e tente de novo.");
            return false;
        }

        private async void CleanClick(object sender, RoutedEventArgs e) => await Clean(CleanButton, Cleanable);

        private async Task Clean(Button button, List<TunedApp> apps)
        {
            await Do(button, async () =>
            {
                var text = button.Content;
                button.Content = "Limpando...";
                try
                {
                    var freed = await Task.Run(() => apps.Sum(a => Cleaner.Clean(a.Cache!, null, CancellationToken.None).Freed));
                    Settings.TotalFreed += freed;
                    Settings.Save();
                    Sounds.Play(Sounds.Done);
                    Toast(Fmt.Bytes(freed) + " de cache apagados.");
                }
                finally { button.Content = text; }
            });
            await Load(true);
        }
    }
}
