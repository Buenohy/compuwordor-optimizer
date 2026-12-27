using System;
using System.ComponentModel;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    public enum FsProblem { BadLogin, CredentialConflict, NotFound, Denied, NoNetwork, Other }

    public sealed class FsException : Exception
    {
        public FsProblem Problem { get; }
        public FsException(FsProblem problem, string message) : base(message) { Problem = problem; }
    }

    /// <summary>
    /// Conexão temporária a um compartilhamento (por exemplo \\fs): o Windows não guarda a credencial
    /// em lugar nenhum e esquece a conexão ao desconectar. A senha só passa pela chamada de conectar;
    /// não fica em campo, arquivo, registro nem no Gerenciador de Credenciais.
    /// </summary>
    public sealed class FsSession : IDisposable
    {
        // Trocados nos testes, para não falar com a rede de verdade.
        internal static Func<string, string, string, int> AddConnection = (share, user, password) =>
        {
            var r = new Native.NETRESOURCE { dwType = Native.RESOURCETYPE_DISK, lpRemoteName = share };
            return Native.WNetAddConnection2(ref r, password, user, Native.CONNECT_TEMPORARY);
        };
        internal static Func<string, bool, int> CancelConnection = (share, force) => Native.WNetCancelConnection2(share, 0, force);

        public string Share { get; }
        public bool Connected { get; private set; }
        /// <summary>Avisa a tela quando a conexão cai ou é desfeita.</summary>
        public event Action? StateChanged;

        private FsSession(string share) { Share = share; Connected = true; }

        /// <summary>Conecta com a conta do técnico. A senha é usada aqui e descartada.</summary>
        public static FsSession Connect(string share, string user, string password)
        {
            int code = AddConnection(share, user, password);
            if (code != 0) throw Problem(share, code);
            Log.Info("Servidor: conectado a " + share); // nunca registrar usuário nem senha
            return new FsSession(share);
        }

        /// <summary>Derruba uma conexão que já existia (o caso do erro 1219), para entrar de novo com outra conta.</summary>
        public static void DisconnectExisting(string share)
        {
            int code = CancelConnection(share, true);
            if (code != 0 && code != Native.ERROR_NOT_CONNECTED) throw Problem(share, code);
        }

        public void Disconnect()
        {
            if (!Connected) return;
            Connected = false;
            int code = CancelConnection(Share, true);
            if (code == 0 || code == Native.ERROR_NOT_CONNECTED) Log.Info("Servidor: desconectado de " + Share);
            else Log.Warn("Servidor: ao desconectar de " + Share + ": " + Describe(code));
            StateChanged?.Invoke();
        }

        public void Dispose() => Disconnect();

        internal static FsException Problem(string share, int code)
        {
            var p = code switch
            {
                Native.ERROR_SESSION_CREDENTIAL_CONFLICT => FsProblem.CredentialConflict,
                Native.ERROR_LOGON_FAILURE => FsProblem.BadLogin,
                Native.ERROR_BAD_NETPATH or Native.ERROR_BAD_NET_NAME => FsProblem.NotFound,
                Native.ERROR_NET_ACCESS_DENIED => FsProblem.Denied,
                Native.ERROR_NO_NETWORK => FsProblem.NoNetwork,
                _ => FsProblem.Other
            };
            var message = p switch
            {
                FsProblem.CredentialConflict => $"Este PC já tem outra conexão com {share}. Desconecte a antiga para entrar com a sua conta.",
                FsProblem.BadLogin => "Usuário ou senha não confere. Digite de novo.",
                FsProblem.NotFound => $"O Windows não achou {share}. Confira o nome e a rede.",
                FsProblem.Denied => "O servidor recusou o acesso desta conta. Fale com quem cuida das permissões.",
                FsProblem.NoNetwork => "Sem rede agora. Conecte o cabo ou o Wi-Fi e tente de novo.",
                _ => $"O Windows não conectou a {share}: {Describe(code)}"
            };
            Log.Warn($"Servidor: erro {code} ao conectar a {share}");
            return new FsException(p, message);
        }

        /// <summary>A frase do próprio Windows para o código, como detalhe de registro.</summary>
        private static string Describe(int code) => new Win32Exception(code).Message + $" (erro {code})";
    }
}
