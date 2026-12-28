using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views.Bench
{
    /// <summary>
    /// Consulta aos logs do Windows: erros e avisos agrupados, com a curadoria de hardware explicada
    /// no topo e os minidumps de tela azul. Etapa opcional — serve ao diagnóstico, não trava o
    /// atendimento — e o resumo do que é hardware entra nas observações do relatório e do GLPI.
    /// </summary>
    internal sealed class LogsTab
    {
        private static readonly int[] Periods = { 7, 30, 90 };
        /// <summary>Tetos da tela; o Copiar leva tudo.</summary>
        private const int OthersCap = 12;
        private const int DumpsCap = 8;

        private readonly BenchContext _ctx;
        private readonly ComboBox _days = new ComboBox { Width = 120, VerticalAlignment = VerticalAlignment.Center };
        private readonly Button _read = new Button { Content = "Ler os logs" };
        private readonly Button _copy = new Button { Content = "Copiar", Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
        private readonly TextBlock _status = BenchUi.Status();
        private readonly StackPanel _list = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        private string _text = "";

        public FrameworkElement Root { get; }

        public LogsTab(BenchContext ctx)
        {
            _ctx = ctx;
            foreach (var d in Periods) _days.Items.Add(d + " dias");
            _days.SelectedIndex = 1;
            _read.Click += async (_, _) => await BenchUi.Guard(Read, _read, _copy);
            _copy.Click += (_, _) => BenchUi.Copy(_text, "Logs copiados.");

            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            row.Children.Add(BenchUi.Field("Período", _days));
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 10) };
            buttons.Children.Add(_read);
            buttons.Children.Add(_copy);
            row.Children.Add(buttons);

            var root = new StackPanel();
            root.Children.Add(row);
            root.Children.Add(_status);
            root.Children.Add(_list);
            Root = root;
        }

        /// <summary>O "Tentar de novo" da página cai aqui: lê de novo com o mesmo período.</summary>
        public async void Retry() => await BenchUi.Guard(Read, _read, _copy);

        private async Task Read()
        {
            int days = Periods[Math.Max(0, _days.SelectedIndex)];
            _ctx.Flow.Start(BenchFlow.Logs);
            _status.Text = "Lendo os registros de System e Application...";
            try
            {
                var (groups, dumps) = await Task.Run(() => (EventLogScan.Read(days), EventLogScan.Minidumps()));
                Show(groups, dumps, days);
                _text = EventLogScan.AsText(groups, dumps, days);
                _copy.IsEnabled = true;
                var summary = EventLogScan.Summary(groups);
                _ctx.Extras.EventsSummary = summary.Length > 0 ? summary : null;
                _ctx.KeepExtras();
                _ctx.Flow.Finish(BenchFlow.Logs);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ctx.Flow.Fail(BenchFlow.Logs, ex.GetBaseException().Message);
                _status.Text = ex.GetBaseException().Message;
            }
        }

        private void Show(List<EventGroup> groups, List<DumpFile> dumps, int days)
        {
            _list.Children.Clear();
            var hardware = groups.Where(g => g.Hint != null).ToList();
            var others = groups.Where(g => g.Hint == null).ToList();
            _status.Text = groups.Count == 0
                ? $"Nenhum erro ou aviso nos últimos {days} dias. Raro, mas bom sinal."
                : $"Últimos {days} dias: {hardware.Count} tipo(s) com cara de hardware e {others.Count} outro(s).";

            if (hardware.Count > 0)
            {
                Title("Sinais de hardware");
                foreach (var g in hardware) Row(g, highlight: true);
            }
            if (others.Count > 0)
            {
                Title("Outros erros e avisos");
                foreach (var g in others.Take(OthersCap)) Row(g, highlight: false);
                if (others.Count > OthersCap) Muted($"... e mais {others.Count - OthersCap} tipo(s) — o Copiar leva todos.");
            }
            if (dumps.Count > 0)
            {
                Title("Despejos de tela azul");
                foreach (var d in dumps.Take(DumpsCap))
                    Muted($"{System.IO.Path.GetFileName(d.Path)} — {Fmt.Bytes(d.SizeBytes)} — {d.When.ToString("dd/MM/yyyy HH:mm", Fmt.Culture)}");
            }
        }

        private void Title(string text)
        {
            var t = BenchUi.Text("Body", text);
            t.Margin = new Thickness(0, 12, 0, 4);
            t.FontWeight = FontWeights.SemiBold;
            _list.Children.Add(t);
        }

        private void Row(EventGroup g, bool highlight)
        {
            var box = new StackPanel { Margin = new Thickness(0, 2, 0, 6) };
            var head = BenchUi.Text("Body", EventLogScan.Head(g));
            if (highlight) head.FontWeight = FontWeights.SemiBold;
            box.Children.Add(head);
            if (g.Hint is { } hint)
            {
                var h = BenchUi.Text("Body", hint);
                h.SetResourceReference(TextBlock.ForegroundProperty, "Attention");
                box.Children.Add(h);
            }
            if (g.Sample.Length > 0) box.Children.Add(BenchUi.Text("Muted", g.Sample));
            _list.Children.Add(box);
        }

        private void Muted(string text)
        {
            var t = BenchUi.Text("Muted", text);
            t.Margin = new Thickness(0, 1, 0, 1);
            _list.Children.Add(t);
        }
    }
}
