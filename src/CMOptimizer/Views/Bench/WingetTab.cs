using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views.Bench
{
    /// <summary>
    /// Primeira etapa do atendimento: conferir se o winget funciona neste PC e, quando falta,
    /// ativar o que já vem no Windows ou instalar do zero — a etapa do agente prefere ele.
    /// Nos Windows sem winget a etapa conclui mesmo assim: o agente tem o caminho do MSI.
    /// </summary>
    internal sealed class WingetTab
    {
        private readonly BenchContext _ctx;
        private readonly TextBlock _status = BenchUi.Status();
        private readonly Button _check = new Button { Content = "Verificar o winget" };
        private readonly Button _fix = new Button { Content = "Garantir o winget", Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };

        public FrameworkElement Root { get; }

        public WingetTab(BenchContext ctx)
        {
            _ctx = ctx;
            _check.Click += async (_, _) => await BenchUi.Guard(() => Check(fix: false), _check, _fix);
            _fix.Click += async (_, _) => await BenchUi.Guard(() => Check(fix: true), _check, _fix);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            row.Children.Add(_check);
            row.Children.Add(_fix);
            var root = new StackPanel();
            root.Children.Add(row);
            root.Children.Add(_status);
            Root = root;
        }

        /// <summary>O "Tentar de novo" da página cai aqui: confere de novo, já consertando o que faltar.</summary>
        public async void Retry() => await BenchUi.Guard(() => Check(fix: true), _check, _fix);

        private async Task Check(bool fix)
        {
            _ctx.Flow.Start(BenchFlow.Winget);
            try
            {
                var windows = AppServices.Current.Windows;
                if (!Winget.Fits(windows))
                {
                    _status.Text = "Este Windows não tem winget. Pode seguir: a etapa do agente instala pelo MSI.";
                    _ctx.Flow.Finish(BenchFlow.Winget);
                    return;
                }
                _status.Text = "Conferindo o winget...";
                var probe = await Winget.Probe();
                if (probe == null && fix)
                {
                    _status.Text = "Ativando o winget que já vem no Windows...";
                    var exe = await Winget.Enable();
                    if (exe == null)
                    {
                        if (!Elevation.IsAdmin) { Fail("Instalar o winget precisa do app aberto como administrador."); return; }
                        _status.Text = "Instalando o winget, da Microsoft. São mais de 200 MB; aguarde...";
                        exe = await Winget.Install() ? await Winget.Find() : null;
                    }
                    if (exe != null) probe = await Winget.Probe();
                }
                if (probe is { } w)
                {
                    _fix.Visibility = Visibility.Collapsed;
                    _status.Text = $"winget {w.Version} pronto para a etapa do agente.";
                    _ctx.Flow.Finish(BenchFlow.Winget);
                }
                else if (fix) Fail("O winget não instalou desta vez. A etapa do agente ainda funciona pelo MSI.");
                else
                {
                    _fix.Visibility = Visibility.Visible;
                    Fail("O winget não está nesta conta. Use \"Garantir o winget\", ou siga: o agente instala pelo MSI.");
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { Fail(ex.GetBaseException().Message); }
        }

        private void Fail(string reason)
        {
            _ctx.Flow.Fail(BenchFlow.Winget, reason);
            _status.Text = reason;
        }
    }
}
