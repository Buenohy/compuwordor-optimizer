using System;
using System.IO;
using System.Linq;
using CMOptimizer.Core;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    [TestFixture]
    public class HistoryTests
    {
        private const string Key = @"Software\Teste\App";
        private MemoryRegistry _reg = null!;
        private ChangeHistory _h = null!;

        [SetUp]
        public void Setup() { _reg = new MemoryRegistry(); _h = new ChangeHistory(_reg, null); }

        [Test]
        public void Desfazer_volta_o_valor_antigo()
        {
            _reg.Set(Hive.CurrentUser, Key, "V", RegValue.D(5));
            var r = _h.Apply("a", "A", tx => tx.Set(Hive.CurrentUser, Key, "V", RegValue.D(1)))!;
            Assert.That(_reg.GetInt(Hive.CurrentUser, Key, "V"), Is.EqualTo(1));
            _h.Undo(r.Id);
            Assert.That(_reg.GetInt(Hive.CurrentUser, Key, "V"), Is.EqualTo(5));
            Assert.That(_h.Records, Is.Empty);
        }

        [Test]
        public void Desfazer_apaga_o_que_nao_existia_e_as_chaves_criadas()
        {
            _reg.CreateKey(Hive.CurrentUser, "Software");
            var r = _h.Apply("a", "A", tx => tx.Set(Hive.CurrentUser, Key, "V", RegValue.S("x")))!;
            Assert.That(_reg.KeyExists(Hive.CurrentUser, Key));
            _h.Undo(r.Id);
            Assert.That(_reg.Get(Hive.CurrentUser, Key, "V"), Is.Null);
            Assert.That(_reg.KeyExists(Hive.CurrentUser, Key), Is.False, "a chave criada pelo app deveria sumir");
        }

        [Test]
        public void Desfazer_nao_apaga_chave_que_outro_programa_passou_a_usar()
        {
            _reg.CreateKey(Hive.CurrentUser, "Software");
            var r = _h.Apply("a", "A", tx => tx.Set(Hive.CurrentUser, Key, "V", RegValue.D(1)))!;
            _reg.Set(Hive.CurrentUser, Key, "DeOutro", RegValue.D(9));
            _h.Undo(r.Id);
            Assert.That(_reg.GetInt(Hive.CurrentUser, Key, "DeOutro"), Is.EqualTo(9));
        }

        [Test]
        public void Varias_mudancas_no_mesmo_ajuste_guardam_o_original()
        {
            _reg.Set(Hive.CurrentUser, Key, "V", RegValue.D(7));
            foreach (var v in new[] { 1, 2, 3 }) _h.Apply("a", "A", tx => tx.Set(Hive.CurrentUser, Key, "V", RegValue.D(v)));
            Assert.That(_h.Records, Has.Count.EqualTo(1));
            _h.Undo(_h.Records[0].Id);
            Assert.That(_reg.GetInt(Hive.CurrentUser, Key, "V"), Is.EqualTo(7));
        }

        [Test]
        public void Voltar_ao_original_na_mao_limpa_o_historico()
        {
            _reg.Set(Hive.CurrentUser, Key, "V", RegValue.D(1));
            _h.Apply("a", "A", tx => tx.Set(Hive.CurrentUser, Key, "V", RegValue.D(0)));
            _h.Apply("a", "A", tx => tx.Set(Hive.CurrentUser, Key, "V", RegValue.D(1)));
            Assert.That(_h.Records, Is.Empty);
        }

        [Test]
        public void Falha_no_meio_volta_tudo()
        {
            _reg.Set(Hive.CurrentUser, Key, "V", RegValue.D(1));
            Assert.Throws<InvalidOperationException>(() => _h.Apply("a", "A", tx =>
            {
                tx.Set(Hive.CurrentUser, Key, "V", RegValue.D(2));
                throw new InvalidOperationException();
            }));
            Assert.That(_reg.GetInt(Hive.CurrentUser, Key, "V"), Is.EqualTo(1));
            Assert.That(_h.Records, Is.Empty);
        }

        [Test]
        public void Chave_apagada_volta_inteira()
        {
            _reg.Set(Hive.CurrentUser, Key + @"\Sub\Mais", "T", RegValue.S("texto"));
            _reg.Set(Hive.CurrentUser, Key, "B", RegValue.B(new byte[] { 1, 2, 255 }));
            var r = _h.Apply("a", "A", tx => tx.DeleteKey(Hive.CurrentUser, Key))!;
            Assert.That(_reg.KeyExists(Hive.CurrentUser, Key), Is.False);
            _h.Undo(r.Id);
            Assert.That(_reg.GetText(Hive.CurrentUser, Key + @"\Sub\Mais", "T"), Is.EqualTo("texto"));
            Assert.That(_reg.Get(Hive.CurrentUser, Key, "B")!.Data, Is.EqualTo(new byte[] { 1, 2, 255 }));
        }

        [Test]
        public void Criar_e_apagar_a_mesma_chave_nao_deixa_rastro()
        {
            _reg.CreateKey(Hive.CurrentUser, "Software");
            _h.Apply("menu", "M", tx => tx.Set(Hive.CurrentUser, Key + @"\Sub", "", RegValue.S("")));
            Assert.That(_h.Records, Has.Count.EqualTo(1));
            _h.Apply("menu", "M", tx => tx.DeleteKey(Hive.CurrentUser, Key));
            Assert.That(_h.Records, Is.Empty, "voltou ao que era antes do app");
            Assert.That(_reg.KeyExists(Hive.CurrentUser, Key), Is.False);
        }

        [Test]
        public void Apagar_chave_da_pessoa_e_recriar_guarda_o_conteudo_original()
        {
            _reg.Set(Hive.CurrentUser, Key + @"\Sub", "Dela", RegValue.S("importante"));
            _h.Apply("menu", "M", tx => tx.DeleteKey(Hive.CurrentUser, Key));
            _h.Apply("menu", "M", tx => tx.Set(Hive.CurrentUser, Key + @"\Sub", "", RegValue.S("")));
            _h.UndoAll();
            Assert.That(_reg.GetText(Hive.CurrentUser, Key + @"\Sub", "Dela"), Is.EqualTo("importante"));
            Assert.That(_reg.Get(Hive.CurrentUser, Key + @"\Sub", ""), Is.Null);
        }

        [Test]
        public void Mudanca_especial_guarda_o_primeiro_valor()
        {
            var now = "A";
            _h.CustomUndo["x"] = (_, old) => now = old;
            foreach (var v in new[] { "B", "C" }) { var from = now; _h.Apply("s", "S", tx => tx.Custom("x", "", from, v, () => now = v)); }
            Assert.That(_h.Records.Single().CustomOld, Is.EqualTo("A"));
            _h.UndoAll();
            Assert.That(now, Is.EqualTo("A"));
        }

        [Test]
        public void Historico_sobrevive_a_fechar_o_app()
        {
            var file = Path.Combine(Path.GetTempPath(), "cmo-hist-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                _reg.Set(Hive.LocalMachine, Key, "Q", new RegValue(Microsoft.Win32.RegistryValueKind.QWord, -5L));
                _reg.Set(Hive.LocalMachine, Key, "M", new RegValue(Microsoft.Win32.RegistryValueKind.MultiString, new[] { "um", "dois" }));
                var h = new ChangeHistory(_reg, file);
                h.Apply("a", "Ação com acento", tx => { tx.Delete(Hive.LocalMachine, Key, "Q"); tx.Set(Hive.LocalMachine, Key, "M", RegValue.S("z")); });
                var again = new ChangeHistory(_reg, file);
                Assert.That(again.Records.Single().Title, Is.EqualTo("Ação com acento"));
                Assert.That(again.Records.Single().NeedsAdmin);
                again.UndoAll();
                Assert.That(_reg.Get(Hive.LocalMachine, Key, "Q")!.Data, Is.EqualTo(-5L));
                Assert.That(_reg.Get(Hive.LocalMachine, Key, "M")!.Data, Is.EqualTo(new[] { "um", "dois" }));
            }
            finally { File.Delete(file); }
        }

        [TestCase(Hive.CurrentUser, @"Software\Microsoft\GameBar", false)]
        [TestCase(Hive.CurrentUser, @"Software\Policies\Microsoft\Windows\Explorer", true)]
        [TestCase(Hive.LocalMachine, @"SOFTWARE\X", true)]
        public void Sabe_quando_precisa_de_administrador(Hive hive, string path, bool admin) =>
            Assert.That(ChangeHistory.PathNeedsAdmin(hive, path), Is.EqualTo(admin));

        [Test]
        public void Registro_real_nao_apaga_chave_rasa() =>
            Assert.Throws<InvalidOperationException>(() => WindowsRegistry.Instance.DeleteKey(Hive.CurrentUser, @"Software\Microsoft"));
    }
}
