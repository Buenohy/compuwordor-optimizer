using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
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
    /// Valida conector por conector (seção 12), no modelo teste guiado: o app enumera e observa os
    /// eventos; a posição física, quando o Windows não diz, quem informa é o técnico. USB por fotos
    /// comparadas (plugou → apareceu), áudio com presença do codec e tom por canal, saídas de vídeo
    /// pelo monitor da bancada, RJ45 pela velocidade negociada. Etapa opcional; o resumo vai ao campo
    /// "Bancada portas" e os detalhes saem pelo Copiar.
    /// </summary>
    internal sealed class PortsTab
    {
        private readonly BenchContext _ctx;
        private readonly TextBlock _status = BenchUi.Status();

        // --- USB (guiado) ---
        private readonly Button _usbStart = new Button { Content = "Mapear portas USB" };
        private readonly Button _usbDead = new Button { Content = "Marcar porta morta", Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
        private readonly Button _usbStop = new Button { Content = "Concluir USB", Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
        private readonly TextBlock _usbStatus = BenchUi.Status();
        private readonly StackPanel _usbRows = new StackPanel();
        private readonly DispatcherTimer _usbTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        private Dictionary<(string Hub, int Port), UsbPort> _usbBase = new Dictionary<(string, int), UsbPort>();
        private readonly HashSet<(string Hub, int Port)> _usbSeen = new HashSet<(string, int)>();
        private int _usbFree, _usbBusy;

        // --- Áudio ---
        private readonly Button _jacksRead = new Button { Content = "Ler os jacks" };
        private readonly Button _toneLeft = new Button { Content = "Tom no E", Margin = new Thickness(8, 0, 0, 0) };
        private readonly Button _toneRight = new Button { Content = "Tom no D", Margin = new Thickness(8, 0, 0, 0) };
        private readonly ToggleButton _vu = new ToggleButton { Content = "VU do microfone", Margin = new Thickness(8, 0, 0, 0) };
        private readonly ProgressBar _vuBar = new ProgressBar { Width = 140, Height = 10, Maximum = 100, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        private readonly StackPanel _jackRows = new StackPanel();
        private readonly TextBox _audioNotes = Notes();
        private readonly DispatcherTimer _vuTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        private MicMeter? _mic;
        private List<AudioJack> _jacks = new List<AudioJack>();

        // --- Vídeo ---
        private readonly Button _videoStart = new Button { Content = "Mapear saídas de vídeo" };
        private readonly Button _videoStop = new Button { Content = "Concluir vídeo", Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
        private readonly TextBlock _videoStatus = BenchUi.Status();
        private readonly StackPanel _videoRows = new StackPanel();
        private readonly DispatcherTimer _videoTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        private readonly Dictionary<(long Adapter, uint Target), (VideoOutput Output, TextBlock Row, bool Proven)> _videoMap = new Dictionary<(long, uint), (VideoOutput, TextBlock, bool)>();

        // --- RJ45 ---
        private readonly Button _lanTest = new Button { Content = "Testar o cabo de rede" };
        private readonly TextBlock _lanStatus = BenchUi.Status();
        private LanState? _lan;

        private readonly Button _save = new Button { Content = "Gravar o resumo no atendimento", Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        private readonly Button _copy = new Button { Content = "Copiar os detalhes", Margin = new Thickness(8, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };

        public FrameworkElement Root { get; }

        public PortsTab(BenchContext ctx)
        {
            _ctx = ctx;
            _usbStart.Click += async (_, _) => await BenchUi.Guard(UsbStart, _usbStart);
            _usbDead.Click += (_, _) => UsbAddRow(null, dead: true);
            _usbStop.Click += (_, _) => UsbStop();
            _usbTimer.Tick += async (_, _) => await UsbPoll();

            _jacksRead.Click += async (_, _) => await BenchUi.Guard(JacksRead, _jacksRead);
            _toneLeft.Click += (_, _) => SpeakerTone.Play(left: true, right: false);
            _toneRight.Click += (_, _) => SpeakerTone.Play(left: false, right: true);
            _vu.Checked += (_, _) => VuStart();
            _vu.Unchecked += (_, _) => VuStop();
            _vuTimer.Tick += (_, _) => _vuBar.Value = (_mic?.Level ?? 0) * 100;

            _videoStart.Click += async (_, _) => await BenchUi.Guard(VideoStart, _videoStart);
            _videoStop.Click += (_, _) => VideoStop();
            _videoTimer.Tick += (_, _) => VideoRefresh();

            _lanTest.Click += async (_, _) => await BenchUi.Guard(LanTest, _lanTest);
            _save.Click += (_, _) => Save();
            _copy.Click += (_, _) => BenchUi.Copy(Details(), "Detalhes das portas copiados.");

            var root = new StackPanel();
            root.Children.Add(Title("USB (guiado com o pendrive do kit)"));
            root.Children.Add(Row(_usbStart, _usbDead, _usbStop));
            root.Children.Add(_usbStatus);
            root.Children.Add(_usbRows);

            root.Children.Add(Title("Áudio (placa-mãe × painel frontal)"));
            root.Children.Add(Row(_jacksRead, _toneLeft, _toneRight, _vu, _vuBar));
            root.Children.Add(_jackRows);
            root.Children.Add(BenchUi.Field("Observações do áudio", _audioNotes));

            root.Children.Add(Title("Saídas de vídeo"));
            root.Children.Add(Row(_videoStart, _videoStop));
            root.Children.Add(_videoStatus);
            root.Children.Add(_videoRows);

            root.Children.Add(Title("Cabo de rede (RJ45)"));
            root.Children.Add(Row(_lanTest));
            root.Children.Add(_lanStatus);

            root.Children.Add(Row(_save, _copy));
            root.Children.Add(_status);
            Root = root;
        }

        /// <summary>O "Tentar de novo" da página: aqui não há uma corrida única; só realinha o aviso.</summary>
        public void Retry() => _status.Text = "Rode as seções que fazem sentido para este PC e grave o resumo.";

        private static TextBlock Title(string text)
        {
            var t = BenchUi.Text("Body", text);
            t.FontWeight = FontWeights.SemiBold;
            t.Margin = new Thickness(0, 14, 0, 2);
            return t;
        }

        private static StackPanel Row(params UIElement[] children)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            foreach (var c in children) row.Children.Add(c);
            return row;
        }

        private static TextBox Notes() => new TextBox { MinWidth = 420, MaxWidth = 560 };

        private void EnsureStarted()
        {
            if (_ctx.Flow[BenchFlow.Ports].State == BenchState.Pending) _ctx.Flow.Start(BenchFlow.Ports);
        }

        // ---------------- USB ----------------

        private async Task UsbStart()
        {
            EnsureStarted();
            _usbStatus.Text = "Fotografando as portas...";
            var snap = await Task.Run(UsbTree.Snapshot);
            _usbBase = snap.ToDictionary(p => (p.HubPath, p.Port), p => p);
            _usbSeen.Clear();
            _usbRows.Children.Clear();
            _usbFree = snap.Count(p => !p.Occupied && p.UserConnectable);
            _usbBusy = snap.Count(p => p.Occupied);
            _usbDead.IsEnabled = _usbStop.IsEnabled = true;
            _usbTimer.Start();
            _usbStatus.Text = $"{_usbFree} tomada(s) livre(s) para testar e {_usbBusy} ocupada(s) (internas contam aqui). " +
                "Plugue o pendrive 3.x porta a porta — frontais primeiro — e diga a posição em cada linha.";
        }

        private async Task UsbPoll()
        {
            if (_usbBase.Count == 0) return;
            List<UsbPort> snap;
            try { snap = await Task.Run(UsbTree.Snapshot); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.Warn("Portas USB: " + ex.Message); return; }
            foreach (var p in snap)
            {
                var key = (p.HubPath, p.Port);
                bool wasFree = !_usbBase.TryGetValue(key, out var before) || !before.Occupied;
                if (p.Occupied && wasFree && _usbSeen.Add(key))
                {
                    System.Media.SystemSounds.Asterisk.Play();
                    UsbAddRow(p, dead: false);
                }
            }
        }

        private void UsbAddRow(UsbPort? port, bool dead)
        {
            EnsureStarted();
            var row = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 3), Tag = port };
            var what = dead
                ? "porta morta (nada chegou em 15 s)"
                : $"{UsbTree.SpeedWord(port!.SpeedMbps)}" + (port.TypeC ? " · Type-C" : "");
            var head = BenchUi.Text("Body", $"{_usbRows.Children.Count + 1}. {what} — posição:");
            head.VerticalAlignment = VerticalAlignment.Center;
            head.Margin = new Thickness(0, 0, 6, 0);
            if (dead) head.SetResourceReference(TextBlock.ForegroundProperty, "Critical");
            var place = new TextBox { Width = 130, Tag = "pos" };
            var obs = new TextBox { Width = 220, Tag = "obs" };
            var obsLabel = BenchUi.Text("Muted", " obs:");
            obsLabel.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(head);
            row.Children.Add(place);
            row.Children.Add(obsLabel);
            row.Children.Add(obs);
            _usbRows.Children.Add(row);
        }

        private void UsbStop()
        {
            _usbTimer.Stop();
            _usbDead.IsEnabled = _usbStop.IsEnabled = false;
            var tested = _usbRows.Children.Count;
            _usbStatus.Text = tested == 0
                ? "Nenhuma porta registrada. Rode de novo quando o pendrive estiver na mão."
                : $"{tested} porta(s) registrada(s). O que não foi plugado segue como não testado.";
        }

        // ---------------- Áudio ----------------

        private async Task JacksRead()
        {
            EnsureStarted();
            _jacks = await Task.Run(AudioJacks.Read);
            _jackRows.Children.Clear();
            foreach (var j in _jacks)
            {
                var presence = j.Connected == true ? "plugado" : j.Connected == false ? "livre" : "presença não detectável";
                var place = new[] { j.Location, j.Color }.Where(x => x.Length > 0).ToList();
                var line = (j.Render ? "saída" : "entrada") + ": " + j.Device +
                    (place.Count > 0 ? $" ({string.Join(", ", place)})" : "") + " — " + presence;
                var t = BenchUi.Text("Body", line);
                if (j.Connected == true) t.SetResourceReference(TextBlock.ForegroundProperty, "Ok");
                _jackRows.Children.Add(t);
            }
            if (_jacks.Count == 0) _jackRows.Children.Add(BenchUi.Text("Muted", "Nenhum endpoint de áudio ativo apareceu."));
            else if (_jacks.All(j => !j.PresenceSupported))
                _jackRows.Children.Add(BenchUi.Text("Muted", "Este codec não detecta inserção: confirme no ouvido e anote."));
        }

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

        // ---------------- Vídeo ----------------

        private async Task VideoStart()
        {
            EnsureStarted();
            var outputs = await Task.Run(VideoOutputs.Snapshot);
            _videoRows.Children.Clear();
            _videoMap.Clear();
            foreach (var o in outputs.Where(o => o.Available || o.Active))
            {
                var row = BenchUi.Text("Body", VideoLine(o, o.Active, o.Monitor));
                _videoRows.Children.Add(row);
                _videoMap[(o.AdapterId, o.TargetId)] = (o, row, o.Active);
            }
            // Dois cliques em Iniciar não podem assinar duas vezes (o evento é estático: vazaria o handler).
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
            _videoTimer.Start();
            _videoStop.IsEnabled = true;
            _videoStatus.Text = _videoMap.Count == 0
                ? "O driver não contou as saídas. Teste no olho e anote nas observações do áudio/portas."
                : "Plugue o monitor da bancada em cada saída; a linha acende quando a imagem subir. Driver às vezes " +
                  "lista saída fantasma: o que não existe fisicamente, ignore.";
        }

        private static string VideoLine(VideoOutput o, bool proven, string monitor) =>
            o.Kind + (proven ? " — OK" + (monitor.Length > 0 ? $" ({monitor})" : "") : " — não testada");

        private void OnDisplayChanged(object? sender, EventArgs e) => VideoRefresh();

        private void VideoRefresh()
        {
            if (_videoMap.Count == 0) return;
            List<VideoOutput> outputs;
            try { outputs = VideoOutputs.Snapshot(); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.Warn("Saídas de vídeo: " + ex.Message); return; }
            foreach (var o in outputs)
            {
                if (!_videoMap.TryGetValue((o.AdapterId, o.TargetId), out var known)) continue;
                if (o.Active && !known.Proven)
                {
                    System.Media.SystemSounds.Asterisk.Play();
                    known.Row.Text = VideoLine(known.Output, proven: true, o.Monitor);
                    known.Row.SetResourceReference(TextBlock.ForegroundProperty, "Ok");
                    _videoMap[(o.AdapterId, o.TargetId)] = (known.Output, known.Row, true);
                }
            }
        }

        private void VideoStop()
        {
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            _videoTimer.Stop();
            _videoStop.IsEnabled = false;
            _videoStatus.Text = "Mapa de vídeo fechado: " + string.Join(", ",
                _videoMap.Values.Select(v => v.Output.Kind + (v.Proven ? " OK" : " s/ teste")).DefaultIfEmpty("nada"));
        }

        // ---------------- RJ45 ----------------

        private async Task LanTest()
        {
            EnsureStarted();
            _lanStatus.Text = "Olhando o link...";
            _lan = await Task.Run(() => LanLink.Read());
            _lanStatus.Text = "RJ45: " + LanLink.Line(_lan);
        }

        // ---------------- resumo ----------------

        private void Save()
        {
            VuStop();
            _vu.IsChecked = false;
            if (_videoStop.IsEnabled) VideoStop();
            if (_usbTimer.IsEnabled) UsbStop();
            var summary = Compose();
            if (summary.Length == 0)
            {
                _status.Text = "Nada testado ainda: rode pelo menos uma seção antes de gravar.";
                return;
            }
            EnsureStarted();
            _ctx.Extras.Ports = summary;
            _ctx.KeepExtras();
            _ctx.Flow.Finish(BenchFlow.Ports);
            _status.Text = "Gravado no atendimento: " + summary;
        }

        /// <summary>O resumo curto (o campo do GLPI é de 255): as miudezas ficam no Copiar.</summary>
        internal string Compose()
        {
            var parts = new List<string>();
            var usb = UsbRows().ToList();
            if (usb.Count > 0)
            {
                var dead = usb.Count(r => r.Dead);
                var okay = usb.Count - dead;
                parts.Add($"USB {okay} OK" + (dead > 0 ? $", {dead} morta(s)" : "") + $" ({_usbBusy} interna(s)/ocupada(s))");
            }
            if (_jacks.Count > 0)
            {
                var detect = _jacks.Count(j => j.PresenceSupported);
                parts.Add($"áudio {_jacks.Count} jack(s)" + (detect > 0 ? " c/ presença" : " s/ presença"));
            }
            if (_videoMap.Count > 0)
                parts.Add("vídeo " + string.Join("/", _videoMap.Values.Select(v => v.Output.Kind.Split(' ')[0] + (v.Proven ? " OK" : " s/t"))));
            if (_lan != null) parts.Add("RJ45 " + LanLink.Line(_lan));
            var notes = _audioNotes.Text.Trim();
            if (notes.Length > 0) parts.Add("obs: " + notes);
            var all = string.Join(" · ", parts);
            return all.Length <= 240 ? all : all.Substring(0, 239) + "…";
        }

        private IEnumerable<(bool Dead, string Pos, string Obs, string Head)> UsbRows()
        {
            foreach (var child in _usbRows.Children.OfType<WrapPanel>())
            {
                var boxes = child.Children.OfType<TextBox>().ToList();
                var head = child.Children.OfType<TextBlock>().FirstOrDefault()?.Text ?? "";
                yield return (child.Tag == null, boxes.ElementAtOrDefault(0)?.Text.Trim() ?? "",
                    boxes.ElementAtOrDefault(1)?.Text.Trim() ?? "", head);
            }
        }

        /// <summary>Tudo por extenso, para colar na OS quando o resumo curto não basta.</summary>
        private string Details()
        {
            var sb = new StringBuilder();
            sb.AppendLine("Portas e conectores — " + DateTime.Now.ToString("dd/MM/yyyy HH:mm", Fmt.Culture));
            var usb = UsbRows().ToList();
            if (usb.Count > 0)
            {
                sb.AppendLine().AppendLine($"USB ({_usbBusy} interna(s)/ocupada(s) fora do teste):");
                foreach (var r in usb)
                    sb.AppendLine("  " + r.Head + " " + r.Pos + (r.Obs.Length > 0 ? " — " + r.Obs : ""));
            }
            if (_jacks.Count > 0)
            {
                sb.AppendLine().AppendLine("Jacks de áudio:");
                foreach (var j in _jacks)
                    sb.AppendLine($"  {(j.Render ? "saída" : "entrada")}: {j.Device}" +
                        (j.Location.Length > 0 ? $" ({j.Location}{(j.Color.Length > 0 ? ", " + j.Color : "")})" : "") +
                        (j.Connected is { } c ? c ? " — plugado" : " — livre" : " — presença não detectável"));
                if (_audioNotes.Text.Trim().Length > 0) sb.AppendLine("  obs: " + _audioNotes.Text.Trim());
            }
            if (_videoMap.Count > 0)
            {
                sb.AppendLine().AppendLine("Saídas de vídeo:");
                foreach (var v in _videoMap.Values)
                    sb.AppendLine("  " + VideoLine(v.Output, v.Proven, ""));
            }
            if (_lan != null) sb.AppendLine().AppendLine("RJ45: " + LanLink.Line(_lan));
            return sb.ToString();
        }
    }
}
