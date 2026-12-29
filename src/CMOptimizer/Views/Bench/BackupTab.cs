using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views.Bench
{
    /// <summary>
    /// A imagem VHDX no servidor antes de intervenção arriscada (seção 18): volumes do disco do
    /// sistema pré-marcados, destino na sessão do \\fs aberta na aba Servidor, Disk2vhd baixado sob
    /// demanda (só com assinatura da Microsoft) e progresso pelo crescimento do arquivo. Etapa
    /// opcional: nem todo atendimento tira imagem.
    /// </summary>
    internal sealed class BackupTab
    {
        private readonly BenchContext _ctx;
        private readonly TextBox _folder = new TextBox { MinWidth = 340 };
        private readonly TextBox _file = new TextBox { MinWidth = 300 };
        private readonly StackPanel _volumes = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        private readonly Button _list = new Button { Content = "Listar os volumes" };
        private readonly Button _run = new Button { Content = "Fazer o backup", Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
        private readonly Button _cancel = new Button { Content = "Cancelar", Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };
        private readonly TextBlock _status = BenchUi.Status();
        private readonly ProgressBar _bar = new ProgressBar { Height = 10, Margin = new Thickness(0, 10, 0, 0), Maximum = 100, Visibility = Visibility.Collapsed };
        private CancellationTokenSource? _stop;

        public FrameworkElement Root { get; }

        public BackupTab(BenchContext ctx)
        {
            _ctx = ctx;
            _folder.Text = ctx.Extras.BackupFolder ?? "";
            _file.Text = VhdxBackup.SuggestName(ctx.Ticket, ctx.PersonName, BenchMachine.Hostname);
            _list.Click += async (_, _) => await BenchUi.Guard(ListVolumes, _list, _run);
            _run.Click += async (_, _) => await BenchUi.Guard(Make, _run, _list);
            _cancel.Click += (_, _) => _stop?.Cancel();

            var where = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            where.Children.Add(BenchUi.Field("Pasta no servidor (\\\\fs\\...)", _folder));
            where.Children.Add(BenchUi.Field("Nome do arquivo", _file));

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            buttons.Children.Add(_list);
            buttons.Children.Add(_run);
            buttons.Children.Add(_cancel);

            var root = new StackPanel();
            root.Children.Add(where);
            root.Children.Add(_volumes);
            root.Children.Add(buttons);
            root.Children.Add(_bar);
            root.Children.Add(_status);
            Root = root;
        }

        /// <summary>O "Tentar de novo" da página cai aqui.</summary>
        public async void Retry() => await BenchUi.Guard(_volumes.Children.Count > 0 ? Make : ListVolumes, _run, _list);

        /// <summary>Enumera os volumes e pré-marca os do disco do Windows (ou só o C:, no Windows 7).</summary>
        private async Task ListVolumes()
        {
            _status.Text = "Olhando os volumes...";
            var found = await Task.Run(VhdxBackup.Volumes);
            _volumes.Children.Clear();
            foreach (var v in found)
            {
                var box = new CheckBox
                {
                    Content = $"{v.Letter} — {Fmt.Bytes(v.UsedBytes)} usados de {Fmt.Bytes(v.TotalBytes)}",
                    IsChecked = v.OnSystemDisk || (!found.Any(x => x.OnSystemDisk) && v.Letter.StartsWith("C", StringComparison.OrdinalIgnoreCase)),
                    Tag = v,
                    Margin = new Thickness(0, 2, 0, 2)
                };
                _volumes.Children.Add(box);
            }
            if (_folder.Text.Trim().Length == 0 && _ctx.Fs is { Connected: true } fs)
                _folder.Text = fs.Share.TrimEnd('\\') + @"\Bancada\VHDX";
            _run.IsEnabled = found.Count > 0;
            _status.Text = found.Count == 0
                ? "Nenhum volume fixo com letra apareceu."
                : "Confira os volumes marcados, a pasta e o nome, e mande o backup.";
        }

        private List<BackupVolume> Chosen() => _volumes.Children.OfType<CheckBox>()
            .Where(c => c.IsChecked == true).Select(c => (BackupVolume)c.Tag).ToList();

        private async Task Make()
        {
            var chosen = Chosen();
            var folder = _folder.Text.Trim();
            var name = _file.Text.Trim();
            if (name.Length > 0 && !name.EndsWith(".vhdx", StringComparison.OrdinalIgnoreCase)) name += ".vhdx";
            _ctx.Extras.BackupFolder = folder.Length > 0 ? folder : null;
            _ctx.KeepExtras();

            // Pré-checagens antes de tocar o quadro: impedimento aqui não é falha da etapa.
            _status.Text = "Conferindo destino, espaço e VSS...";
            var (errors, warnings) = await Task.Run(() =>
                VhdxBackup.Preflight(chosen, folder, _ctx.Extras.BitLocker, VhdxBackup.FreeAt(folder), VhdxBackup.VssWarning()));
            if (name.Length == 0) errors.Insert(0, "Diga o nome do arquivo.");
            var dest = errors.Count > 0 ? "" : Path.Combine(folder, name);
            if (dest.Length > 0 && File.Exists(dest)) errors.Add("Já existe um arquivo com esse nome no destino. Troque o nome.");
            if (errors.Count > 0)
            {
                _status.Text = string.Join("\n", errors.Concat(warnings));
                return;
            }
            if (warnings.Count > 0 && App.Current.Shell is { } shell &&
                !await shell.Ask("Avisos antes do backup", string.Join("\n\n", warnings), "Continuar")) return;

            var exe = VhdxBackup.Locate(_ctx.ToolsFolder);
            if (exe == null)
            {
                _status.Text = "Baixando o Disk2vhd da Sysinternals e conferindo a assinatura...";
                try { exe = await VhdxBackup.Download(_ctx.ToolsFolder); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _status.Text = ex.GetBaseException().Message;
                    return;
                }
            }

            long used = chosen.Sum(v => v.UsedBytes);
            _ctx.Flow.Start(BenchFlow.Backup);
            _bar.Visibility = Visibility.Visible;
            _bar.Value = 0;
            _cancel.Visibility = Visibility.Visible;
            _stop = new CancellationTokenSource();
            try
            {
                var progress = new Progress<(long Done, long Target)>(p =>
                {
                    // Backup longo = técnico presente: o vigia de 2 h não pode derrubar o \\fs no meio da cópia.
                    _ctx.Touch();
                    _bar.Value = p.Target > 0 ? Math.Min(100, 100d * p.Done / p.Target) : 0;
                    _status.Text = $"Copiando a quente: {Fmt.Bytes(p.Done)} de ~{Fmt.Bytes(p.Target)}... pode demorar.";
                });
                var outcome = await VhdxBackup.Run(exe, chosen.Select(v => v.Letter).ToList(), dest, used, progress, _stop.Token);
                if (outcome.Ok)
                {
                    _bar.Value = 100;
                    _ctx.Extras.Backup = VhdxBackup.Line(outcome.File, outcome.SizeBytes);
                    _ctx.KeepExtras();
                    _ctx.Flow.Finish(BenchFlow.Backup);
                    _status.Text = "Backup no servidor: " + _ctx.Extras.Backup + "\nA restauração é manual (montar o VHDX ou subir numa VM).";
                }
                else
                {
                    _ctx.Flow.Fail(BenchFlow.Backup, outcome.Why);
                    _status.Text = outcome.Why;
                }
            }
            catch (OperationCanceledException)
            {
                // A tela só afirma "apagado" quando apagou: parcial preso no servidor enganaria o técnico.
                if (TryDeletePartial(dest))
                {
                    _ctx.Flow.Fail(BenchFlow.Backup, "Backup cancelado pelo técnico; o arquivo parcial foi apagado.");
                    _status.Text = "Cancelado. O arquivo parcial foi apagado do servidor.";
                }
                else
                {
                    _ctx.Flow.Fail(BenchFlow.Backup, "Backup cancelado; o arquivo parcial FICOU no destino.");
                    _status.Text = "Cancelado, mas o arquivo parcial FICOU no destino (" + dest + "): apague à mão.";
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ctx.Flow.Fail(BenchFlow.Backup, ex.GetBaseException().Message);
                _status.Text = ex.GetBaseException().Message;
            }
            finally
            {
                _cancel.Visibility = Visibility.Collapsed;
                _stop?.Dispose();
                _stop = null;
            }
        }

        private static bool TryDeletePartial(string file)
        {
            try
            {
                if (File.Exists(file)) File.Delete(file);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn("Backup: o arquivo parcial ficou no destino: " + ex.Message);
                return false;
            }
        }
    }
}
