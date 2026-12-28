using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using CMOptimizer.Services;

namespace CMOptimizer.Views.Bench
{
    /// <summary>
    /// Terceira etapa: conectar ao servidor de arquivos com o login do próprio técnico. A conexão é
    /// temporária — a senha só passa pela chamada de conectar e a caixa é limpa em seguida — e cai
    /// sozinha quando o pendrive do kit sai, o atendimento termina ou o app fecha.
    /// </summary>
    internal sealed class ServerTab
    {
        private readonly BenchContext _ctx;
        private readonly TextBox _share = new TextBox { Text = @"\\fs", MinWidth = 120 };
        private readonly TextBox _user = new TextBox { MinWidth = 140 };
        private readonly PasswordBox _password = new PasswordBox { MinWidth = 140 };
        private readonly Button _connect = new Button { Content = "Conectar" };
        private readonly Button _drop = new Button { Content = "Desconectar", Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
        private readonly TextBlock _status = BenchUi.Status();

        public FrameworkElement Root { get; }

        public ServerTab(BenchContext ctx)
        {
            _ctx = ctx;
            AutomationProperties.SetName(_user, "Usuário do servidor");
            AutomationProperties.SetName(_password, "Senha do servidor");
            _connect.Click += async (_, _) => await BenchUi.Guard(Connect, _connect, _drop);
            _drop.Click += (_, _) => Drop();
            _ctx.Ended += why => Root!.Dispatcher.BeginInvoke(new Action(() =>
            {
                _drop.IsEnabled = false;
                _status.Text = "Conexões do atendimento encerradas: " + why + ".";
            }));

            var fields = new WrapPanel();
            fields.Children.Add(BenchUi.Field("Servidor", _share));
            fields.Children.Add(BenchUi.Field("Usuário", _user));
            fields.Children.Add(BenchUi.Field("Senha (não fica salva)", _password));
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(_connect);
            buttons.Children.Add(_drop);
            var root = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            root.Children.Add(fields);
            root.Children.Add(buttons);
            root.Children.Add(_status);
            Root = root;
            if (_ctx.Fs is { Connected: true } open)
            {
                _drop.IsEnabled = true;
                _status.Text = "Conectado a " + open.Share + ".";
            }
        }

        /// <summary>O "Tentar de novo" da página cai aqui: com a senha digitada conecta; sem ela, pede.</summary>
        public async void Retry()
        {
            if (_password.Password.Length > 0) await BenchUi.Guard(Connect, _connect, _drop);
            else
            {
                _status.Text = "Digite a senha e clique em Conectar.";
                _password.Focus();
            }
        }

        private async Task Connect()
        {
            var share = _share.Text.Trim();
            var user = _user.Text.Trim();
            var password = _password.Password;
            _password.Clear();
            if (share.Length == 0 || user.Length == 0 || password.Length == 0)
            {
                _status.Text = "Preencha servidor, usuário e senha.";
                return;
            }
            _ctx.Flow.Start(BenchFlow.Server);
            _status.Text = "Conectando a " + share + "...";
            try
            {
                var session = await Task.Run(() =>
                {
                    try { return FsSession.Connect(share, user, password); }
                    catch (FsException ex) when (ex.Problem == FsProblem.CredentialConflict)
                    {
                        // Conexão antiga de outra conta: derruba e entra com a do técnico.
                        FsSession.DisconnectExisting(share);
                        return FsSession.Connect(share, user, password);
                    }
                });
                session.StateChanged += () => Root!.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!session.Connected) { _drop.IsEnabled = false; _status.Text = "Desconectado de " + share + "."; }
                }));
                _ctx.AttachFs(session);
                _drop.IsEnabled = true;
                _ctx.Flow.Finish(BenchFlow.Server);
                _status.Text = $"Conectado a {share} como {user}. Desconecta sozinho ao tirar o pendrive, encerrar o atendimento ou fechar o app.";
            }
            catch (FsException ex) { Fail(ex.Message); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Fail(ex.GetBaseException().Message); }
        }

        /// <summary>Desconecta por vontade do técnico. A etapa continua concluída: o trabalho foi feito.</summary>
        private void Drop()
        {
            _ctx.DropFs();
            _drop.IsEnabled = false;
            // Direto, sem esperar o aviso da sessão: ela pode ter sido criada por outra visita à página.
            _status.Text = "Desconectado.";
        }

        private void Fail(string reason)
        {
            _ctx.Flow.Fail(BenchFlow.Server, reason);
            _status.Text = reason;
        }
    }
}
