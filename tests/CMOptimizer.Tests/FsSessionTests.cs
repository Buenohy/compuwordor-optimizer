using System;
using System.Collections.Generic;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    [TestFixture]
    public class FsSessionTests
    {
        private readonly List<(string Share, string User, string Password)> _added = new();
        private readonly List<(string Share, bool Force)> _cancelled = new();
        private Func<string, string, string, int> _add = null!;
        private Func<string, bool, int> _cancel = null!;
        private int _answer;

        [SetUp]
        public void Prepare()
        {
            _added.Clear(); _cancelled.Clear(); _answer = 0;
            _add = FsSession.AddConnection; _cancel = FsSession.CancelConnection;
            FsSession.AddConnection = (share, user, password) => { _added.Add((share, user, password)); return _answer; };
            FsSession.CancelConnection = (share, force) => { _cancelled.Add((share, force)); return 0; };
        }

        [TearDown]
        public void Restore() { FsSession.AddConnection = _add; FsSession.CancelConnection = _cancel; }

        [Test]
        public void Conectar_e_temporario_e_desconectar_avisa_a_tela_uma_vez_so()
        {
            int told = 0;
            using (var fs = FsSession.Connect(@"\\fs", "gabriel", "s3nh4"))
            {
                fs.StateChanged += () => told++;
                Assert.That(fs.Connected, Is.True);
                Assert.That(_added, Is.EqualTo(new[] { (@"\\fs", "gabriel", "s3nh4") }));
                fs.Disconnect();
                Assert.That(fs.Connected, Is.False);
            } // o Dispose de novo não pode desconectar duas vezes
            Assert.That(_cancelled, Is.EqualTo(new[] { (@"\\fs", true) }));
            Assert.That(told, Is.EqualTo(1));
        }

        [TestCase(1219, FsProblem.CredentialConflict, "já tem outra conexão")]
        [TestCase(1326, FsProblem.BadLogin, "senha")]
        [TestCase(53, FsProblem.NotFound, "não achou")]
        [TestCase(67, FsProblem.NotFound, "não achou")]
        [TestCase(5, FsProblem.Denied, "recusou o acesso")]
        [TestCase(1222, FsProblem.NoNetwork, "Sem rede")]
        [TestCase(9999, FsProblem.Other, "9999")]
        public void Cada_erro_do_Windows_vira_uma_frase_clara(int code, FsProblem problem, string says)
        {
            _answer = code;
            var ex = Assert.Throws<FsException>(() => FsSession.Connect(@"\\fs", "gabriel", "s3nh4"));
            Assert.That(ex!.Problem, Is.EqualTo(problem));
            Assert.That(ex.Message, Does.Contain(says));
        }

        [Test]
        public void Derrubar_a_conexao_antiga_usa_forca_e_tolera_ja_desconectado()
        {
            FsSession.DisconnectExisting(@"\\fs");
            Assert.That(_cancelled, Is.EqualTo(new[] { (@"\\fs", true) }));
            FsSession.CancelConnection = (share, force) => 2250; // já não estava conectado: não é erro
            Assert.That(() => FsSession.DisconnectExisting(@"\\fs"), Throws.Nothing);
        }
    }
}
