using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views.Bench
{
    /// <summary>
    /// O checklist físico do notebook (seção 13), item a item no modelo do Conta Azul: cada linha tem
    /// estado + observação do técnico (uma tela pode estar OK "porém com riscos", e isso precisa caber),
    /// e os testes guiados preenchem o que dá. A aba só existe em notebook. Privacidade: câmera é só
    /// preview (nada salvo), VU não grava áudio, senha do Wi-Fi nunca é gravada e o perfil temporário
    /// é apagado ao final, mesmo em falha.
    /// </summary>
    internal sealed class NotebookTab
    {
        private sealed class ItemRow
        {
            public string Name = "";
            public ComboBox State = new ComboBox { Width = 110 };
            public TextBox Notes = new TextBox { Width = 260 };
            public string Value => State.SelectedIndex switch
            {
                1 => NotebookChecklist.Verdict("OK", Notes.Text),
                2 => NotebookChecklist.Verdict("com defeito", Notes.Text),
                3 => NotebookChecklist.Verdict("não tem", Notes.Text),
                _ => Notes.Text.Trim().Length > 0 ? NotebookChecklist.Verdict("não testado", Notes.Text) : ""
            };
        }

        private static readonly string[] States = { "—", "OK", "com defeito", "não tem" };

        private readonly BenchContext _ctx;
        private readonly TextBlock _status = BenchUi.Status();
        private readonly Dictionary<string, ItemRow> _rows = new Dictionary<string, ItemRow>();

        // Câmera
        private readonly ComboBox _cameras = new ComboBox { MinWidth = 220 };
        private readonly ToggleButton _cameraOn = new ToggleButton { Content = "Preview", Margin = new Thickness(8, 0, 0, 0) };
        private readonly Image _cameraView = new Image { MaxHeight = 240, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
        private CameraSession? _camera;
        private List<CameraDevice> _found = new List<CameraDevice>();

        // Microfone (VU)
        private readonly ToggleButton _vu = new ToggleButton { Content = "VU do microfone", Margin = new Thickness(8, 0, 0, 0) };
        private readonly ProgressBar _vuBar = new ProgressBar { Width = 140, Height = 10, Maximum = 100, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        private readonly DispatcherTimer _vuTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        private MicMeter? _mic;

        // Wi-Fi
        private readonly Button _wifiScan = new Button { Content = "Procurar redes" };
        private readonly ComboBox _wifiList = new ComboBox { MinWidth = 260, Margin = new Thickness(8, 0, 0, 0) };
        private readonly PasswordBox _wifiPass = new PasswordBox { Width = 160, Margin = new Thickness(8, 0, 0, 0) };
        private readonly Button _wifiConnect = new Button { Content = "Conectar e esquecer", Margin = new Thickness(8, 0, 0, 0) };
        private List<WifiNetwork> _networks = new List<WifiNetwork>();

        private readonly Button _save = new Button { Content = "Gravar o checklist no atendimento", Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };

        public FrameworkElement Root { get; }

        public NotebookTab(BenchContext ctx)
        {
            _ctx = ctx;
            var root = new StackPanel();

            Row("Tela", root, Action("Ciclo de cores", () =>
            {
                EnsureStarted();
                new ScreenTestWindow { Owner = Application.Current.MainWindow }.ShowDialog();
            }));
            var cameraRow = Row("Câmera", root);
            var camLine = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 2, 0, 0) };
            camLine.Children.Add(_cameras);
            camLine.Children.Add(_cameraOn);
            root.Children.Add(camLine);
            root.Children.Add(_cameraView);

            Row("Som Alto-falante", root, Action("Tom E", () => SpeakerTone.Play(left: true, right: false)),
                Action("Tom D", () => SpeakerTone.Play(left: false, right: true)));
            Row("Som Fone de ouvido P2", root, Action("Tom E", () => SpeakerTone.Play(left: true, right: false)),
                Action("Tom D", () => SpeakerTone.Play(left: false, right: true)));
            var micRow = Row("Som Microfone P2", root);
            var micLine = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 2, 0, 0) };
            micLine.Children.Add(_vu);
            micLine.Children.Add(_vuBar);
            root.Children.Add(micLine);

            Row("USB", root, Hint("valide na aba Portas, com o pendrive"));
            Row("Saída de Vídeo VGA", root, Hint("valide na aba Portas, com o monitor"));
            Row("Saída de Vídeo HDMI", root, Hint("valide na aba Portas, com o monitor"));

            var keyboard = Row("Teclado", root);
            root.Children.Add(Line(Action("Abrir a grade ABNT2", () =>
            {
                EnsureStarted();
                var w = new KeyboardTestWindow { Owner = Application.Current.MainWindow };
                w.ShowDialog();
                keyboard.Notes.Text = w.Result;
            })));
            var touchpad = Row("Touchpad", root);
            root.Children.Add(Line(Action("Abrir a área de teste", () =>
            {
                EnsureStarted();
                var w = new TouchpadTestWindow { Owner = Application.Current.MainWindow };
                w.ShowDialog();
                touchpad.Notes.Text = w.Result;
            })));

            var lan = Row("Saída de Cabo de Rede", root);
            root.Children.Add(Line(Action("Testar com o cabo da bancada", async () =>
            {
                EnsureStarted();
                lan.Notes.Text = LanLink.Line(await Task.Run(() => LanLink.Read()));
            })));

            var wifi = Row("Wi-Fi", root);
            var wifiLine = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 2, 0, 0) };
            wifiLine.Children.Add(_wifiScan);
            wifiLine.Children.Add(_wifiList);
            wifiLine.Children.Add(_wifiPass);
            wifiLine.Children.Add(_wifiConnect);
            root.Children.Add(wifiLine);
            root.Children.Add(Line(Hint("a senha vale só para este teste: nada é salvo e o perfil é apagado no fim")));

            var bt = Row("Bluetooth", root);
            root.Children.Add(Line(Action("Procurar aparelhos por perto", async () =>
            {
                EnsureStarted();
                bt.Notes.Text = "procurando (~8 s)...";
                bt.Notes.Text = await Task.Run(() =>
                {
                    var on = BluetoothProbe.RadioOn();
                    if (on == null) return "sem rádio Bluetooth";
                    var near = BluetoothProbe.Discover(CancellationToken.None);
                    return near.Count == 0 ? "rádio presente, nada visível por perto" : "achou: " + string.Join(", ", near.Take(4));
                });
            })));

            Row("Bateria estufada?", root);

            root.Children.Add(_save);
            root.Children.Add(_status);
            Root = root;

            _cameraOn.Checked += async (_, _) => await CameraStart();
            _cameraOn.Unchecked += (_, _) => CameraStop();
            _vu.Checked += (_, _) => VuStart();
            _vu.Unchecked += (_, _) => VuStop();
            _vuTimer.Tick += (_, _) => _vuBar.Value = (_mic?.Level ?? 0) * 100;
            _wifiScan.Click += async (_, _) => await BenchUi.Guard(WifiScan, _wifiScan, _wifiConnect);
            _wifiConnect.Click += async (_, _) => await BenchUi.Guard(() => WifiConnect(wifi), _wifiConnect, _wifiScan);
            _save.Click += (_, _) => Save();
            _ = FillCameras();
        }

        public void Retry() => _status.Text = "Teste item a item, anote as observações e grave o checklist.";

        private ItemRow Row(string name, StackPanel root, params FrameworkElement[] actions)
        {
            var row = new ItemRow { Name = name };
            foreach (var s in States) row.State.Items.Add(s);
            row.State.SelectedIndex = 0;
            var line = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            var label = BenchUi.Text("Body", name);
            label.Width = 170;
            label.FontWeight = FontWeights.SemiBold;
            label.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(label);
            line.Children.Add(row.State);
            var obs = BenchUi.Text("Muted", " obs: ");
            obs.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(obs);
            line.Children.Add(row.Notes);
            foreach (var a in actions) line.Children.Add(a);
            root.Children.Add(line);
            _rows[name] = row;
            return row;
        }

        private static StackPanel Line(params FrameworkElement[] children)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 2, 0, 0) };
            foreach (var c in children) line.Children.Add(c);
            return line;
        }

        private Button Action(string title, System.Action work)
        {
            var b = new Button { Content = title, Margin = new Thickness(8, 0, 0, 0) };
            b.Click += (_, _) => work();
            return b;
        }

        private Button Action(string title, Func<Task> work)
        {
            var b = new Button { Content = title, Margin = new Thickness(8, 0, 0, 0) };
            b.Click += async (_, _) => await BenchUi.Guard(work, b);
            return b;
        }

        private static TextBlock Hint(string text)
        {
            var t = BenchUi.Text("Muted", text);
            t.VerticalAlignment = VerticalAlignment.Center;
            t.Margin = new Thickness(8, 0, 0, 0);
            return t;
        }

        private void EnsureStarted()
        {
            if (_ctx.Flow[BenchFlow.Notebook].State == BenchState.Pending) _ctx.Flow.Start(BenchFlow.Notebook);
        }

        // ---------------- câmera ----------------

        private async Task FillCameras()
        {
            _found = await Task.Run(CameraPreview.List);
            _cameras.Items.Clear();
            foreach (var c in _found) _cameras.Items.Add(c.Name);
            if (_found.Count > 0) _cameras.SelectedIndex = 0;
            else _cameras.Items.Add("(nenhuma câmera)");
        }

        private async Task CameraStart()
        {
            EnsureStarted();
            var pick = _cameras.SelectedIndex;
            if (pick < 0 || pick >= _found.Count) { _cameraOn.IsChecked = false; return; }
            var ui = _cameraView.Dispatcher;
            var sessao = await Task.Run(() => CameraPreview.Open(_found[pick].Id, ui));
            if (sessao == null)
            {
                _cameraOn.IsChecked = false;
                _status.Text = "A câmera não abriu (em uso por outro programa?).";
                return;
            }
            // Desmarcou enquanto a câmera abria (ela demora): esta sessão já nasceu indesejada.
            if (_cameraOn.IsChecked != true) { sessao.Dispose(); return; }
            _camera?.Dispose(); // liga-desliga-liga rápido: a abertura antiga não pode vazar
            _camera = sessao;
            _cameraView.Source = _camera.Surface;
            _cameraView.Visibility = Visibility.Visible;
        }

        private void CameraStop()
        {
            _camera?.Dispose();
            _camera = null;
            _cameraView.Visibility = Visibility.Collapsed;
            _cameraView.Source = null;
        }

        // ---------------- microfone ----------------

        private void VuStart()
        {
            EnsureStarted();
            _mic = MicMeter.Start();
            if (_mic == null)
            {
                _vu.IsChecked = false;
                _status.Text = "Não deu para abrir o microfone padrão para o VU.";
                return;
            }
            _vuTimer.Start();
        }

        private void VuStop()
        {
            _vuTimer.Stop();
            _vuBar.Value = 0;
            _mic?.Dispose();
            _mic = null;
        }

        // ---------------- Wi-Fi ----------------

        private async Task WifiScan()
        {
            EnsureStarted();
            _status.Text = "Procurando redes (~6 s)...";
            using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var ct = wait.Token;
            _networks = await Task.Run(() => WifiProbe.RadioPresent() ? WifiProbe.Scan(ct) : new List<WifiNetwork>());
            _wifiList.Items.Clear();
            foreach (var n in _networks.OrderByDescending(n => n.SignalPct))
            {
                var extra = new[] { n.Band, n.Standard }.Where(x => x.Length > 0).ToList();
                _wifiList.Items.Add($"{n.Ssid} — {n.SignalPct}%" + (extra.Count > 0 ? $" ({string.Join(", ", extra)})" : "") + (n.Secured ? "" : " · aberta"));
            }
            if (_wifiList.Items.Count > 0) _wifiList.SelectedIndex = 0;
            _status.Text = _networks.Count == 0
                ? "Nenhuma rede (sem rádio Wi-Fi, ou desligado)."
                : $"{_networks.Count} rede(s). O scan já prova o rádio; conectar é opcional e usa a rede da bancada.";
            if (_networks.Count > 0 && _rows["Wi-Fi"].Notes.Text.Trim().Length == 0)
                _rows["Wi-Fi"].Notes.Text = $"scan OK: {_networks.Count} rede(s), melhor sinal {_networks.Max(n => n.SignalPct)}%";
        }

        private async Task WifiConnect(ItemRow wifi)
        {
            var pick = _wifiList.SelectedIndex;
            var ordered = _networks.OrderByDescending(n => n.SignalPct).ToList();
            if (pick < 0 || pick >= ordered.Count) return;
            var chosen = ordered[pick];
            var password = _wifiPass.Password;
            if (chosen.Secured && password.Length == 0)
            {
                _status.Text = "Essa rede pede senha: digite ao lado (ela não fica salva).";
                return;
            }
            EnsureStarted();
            _status.Text = $"Conectando em {chosen.Ssid}...";
            using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            var ct = wait.Token;
            try
            {
                var why = await WifiProbe.Connect(chosen.Ssid, password, chosen.Secured, ct);
                if (why == null)
                {
                    wifi.Notes.Text = $"conectou em {chosen.Ssid} ({chosen.SignalPct}%" +
                        (chosen.Band.Length > 0 ? ", " + chosen.Band : "") + ")";
                    _status.Text = "Conectado. Desconectando e apagando o perfil temporário...";
                }
                else _status.Text = why;
            }
            finally
            {
                _wifiPass.Clear();
                // Só afirma "nada ficou salvo" quando o perfil (que carrega a senha) sumiu de verdade.
                var limpo = await Task.Run(() => WifiProbe.Forget(chosen.Ssid));
                if (!limpo)
                    _status.Text = "Atenção: o perfil temporário NÃO foi apagado. Apague em Configurações > " +
                        "Wi-Fi > Gerenciar redes conhecidas (nome começando com \"CMOptimizer temporario\").";
                else if (_status.Text.StartsWith("Conectado", StringComparison.Ordinal))
                    _status.Text = "Teste feito: perfil temporário apagado, nada ficou salvo.";
            }
        }

        // ---------------- gravar ----------------

        private void Save()
        {
            VuStop();
            _vu.IsChecked = false;
            CameraStop();
            _cameraOn.IsChecked = false;
            EnsureStarted();

            var items = _rows.Select(r => (r.Key, r.Value.Value)).ToList();
            if (items.All(i => i.Item2.Length == 0))
            {
                _status.Text = "Nada preenchido ainda: marque o estado (e a observação) de pelo menos um item.";
                return;
            }
            var battery = BatteryInfo.Read();
            var text = _ctx.Extras.NotebookText is { Length: > 0 } current
                ? current
                : SpecSheet.NotebookText(new SpecData { BatteryLine = battery != null ? BatteryInfo.Line(battery) : "" });
            if (battery != null) items.Add(("Bateria", BatteryInfo.Line(battery)));
            text = NotebookChecklist.ApplyAll(text, items);
            _ctx.Extras.NotebookText = text;
            _ctx.KeepExtras();
            _ctx.Flow.Finish(BenchFlow.Notebook);
            _status.Text = "Checklist gravado: vai no campo do GLPI, no anexo e no Copiar da Ficha.";
        }
    }
}
