using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views.Bench
{
    /// <summary>
    /// Estado do BitLocker por volume, só leitura: o técnico precisa saber ANTES de formatar, trocar
    /// disco ou fazer backup — volume criptografado sem a chave de recuperação é dado perdido. A chave
    /// aparece só sob clique e não vai a log, relatório nem GLPI; ao GLPI vai apenas o resumo.
    /// </summary>
    internal sealed class BitLockerTab
    {
        private readonly BenchContext _ctx;
        private readonly Button _read = new Button { Content = "Ler o BitLocker" };
        private readonly TextBlock _status = BenchUi.Status();
        private readonly StackPanel _list = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };

        public FrameworkElement Root { get; }

        public BitLockerTab(BenchContext ctx)
        {
            _ctx = ctx;
            _read.Click += async (_, _) => await BenchUi.Guard(Read, _read);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            row.Children.Add(_read);
            var root = new StackPanel();
            root.Children.Add(row);
            root.Children.Add(_status);
            root.Children.Add(_list);
            Root = root;
        }

        /// <summary>O "Tentar de novo" da página cai aqui.</summary>
        public async void Retry() => await BenchUi.Guard(Read, _read);

        private async Task Read()
        {
            _ctx.Flow.Start(BenchFlow.BitLocker);
            _status.Text = "Consultando os volumes...";
            _list.Children.Clear();
            try
            {
                var r = await Task.Run(BitLockerInfo.Read);
                if (!r.Supported)
                {
                    // Edição sem o recurso não é erro: a etapa conclui com a resposta.
                    _status.Text = "Esta edição do Windows não tem BitLocker. Nada a conferir.";
                    Keep("sem BitLocker nesta edição");
                    _ctx.Flow.Finish(BenchFlow.BitLocker);
                    return;
                }
                if (r.AdminNeeded)
                {
                    Fail("Ler o BitLocker precisa do app aberto como administrador.");
                    return;
                }
                if (r.Volumes.Count == 0)
                {
                    _status.Text = "Nenhum volume com letra apareceu na consulta.";
                    Keep("nenhum volume");
                    _ctx.Flow.Finish(BenchFlow.BitLocker);
                    return;
                }
                bool anyOn = r.Volumes.Any(BitLockerInfo.HoldsEncryptedData);
                _status.Text = anyOn
                    ? "Há volume criptografado. Confira a chave de recuperação com o cliente antes de mexer."
                    : "Nenhum volume com BitLocker ativo.";
                foreach (var v in r.Volumes) ShowVolume(v);
                if (anyOn) Warnings();
                Keep(BitLockerInfo.Summary(r.Volumes));
                _ctx.Flow.Finish(BenchFlow.BitLocker);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Fail(ex.GetBaseException().Message);
            }
        }

        private void Keep(string summary)
        {
            _ctx.Extras.BitLocker = summary;
            _ctx.KeepExtras();
        }

        private void Fail(string reason)
        {
            _ctx.Flow.Fail(BenchFlow.BitLocker, reason);
            _status.Text = reason;
        }

        private void ShowVolume(BitLockerVolume v)
        {
            var box = new StackPanel { Margin = new Thickness(0, 4, 0, 6) };
            var head = BenchUi.Text("Body", BitLockerInfo.VolumeLine(v));
            head.FontWeight = FontWeights.SemiBold;
            box.Children.Add(head);
            if (v.Protectors.Count > 0)
                box.Children.Add(BenchUi.Text("Muted", "Protetores: " + string.Join(", ", v.Protectors.Select(BitLockerInfo.ProtectorWord))));
            // A senha numérica de recuperação só existe no protetor tipo 3; o botão só aparece quando há o que mostrar.
            if (v.Protectors.Contains(3))
            {
                var reveal = new Button { Content = "Mostrar chave de recuperação", Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
                reveal.Click += async (_, _) => await BenchUi.Guard(() => Reveal(v.Letter, box, reveal), reveal);
                box.Children.Add(reveal);
            }
            _list.Children.Add(box);
        }

        /// <summary>Mostra a chave na tela, sob clique e confirmação. Nunca vai a log nem a arquivo.</summary>
        private async Task Reveal(string letter, StackPanel box, Button reveal)
        {
            var shell = App.Current.Shell;
            if (shell == null) return;
            if (!await shell.Ask("Chave de recuperação",
                $"A chave do volume {letter} aparece na tela, para anotar ou copiar. Ela não é gravada em lugar nenhum pelo app.", "Mostrar")) return;
            if (await Task.Run(() => BitLockerInfo.RecoveryPassword(letter)) is not { Length: > 0 } key)
            {
                _status.Text = $"O volume {letter} não devolveu a senha numérica (protetor sem chave legível).";
                return;
            }
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            var text = new TextBox { Text = key, IsReadOnly = true, MinWidth = 330, VerticalAlignment = VerticalAlignment.Center };
            var copy = new Button { Content = "Copiar", Margin = new Thickness(8, 0, 0, 0) };
            copy.Click += (_, _) => BenchUi.Copy(key, "Chave copiada. Guarde onde o cliente mandar.");
            row.Children.Add(text);
            row.Children.Add(copy);
            box.Children.Add(row);
            reveal.Visibility = Visibility.Collapsed;
        }

        private void Warnings()
        {
            var warn = BenchUi.Text("Body", "Avisos da bancada:\n" +
                "• Backup VHDX feito com o volume destravado sai em claro — a restauração não terá BitLocker (religar depois, se o cliente usa).\n" +
                "• Antes de formatar, trocar o disco ou mexer na BIOS/TPM, confira a chave de recuperação com o cliente.");
            warn.Margin = new Thickness(0, 8, 0, 0);
            warn.SetResourceReference(TextBlock.ForegroundProperty, "Attention");
            _list.Children.Add(warn);
        }
    }
}
