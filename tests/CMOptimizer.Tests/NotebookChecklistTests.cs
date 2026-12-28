using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    [TestFixture]
    public class NotebookChecklistTests
    {
        [Test]
        public void Preenche_a_linha_do_item_sem_mexer_nas_outras()
        {
            var text = "Notebook\r\n\r\nTela: _____\r\nCâmera: _____\r\n";
            var done = NotebookChecklist.Apply(text, "Tela", "OK — riscos leves no canto");
            Assert.That(done, Does.Contain("Tela: OK — riscos leves no canto"));
            Assert.That(done, Does.Contain("Câmera: _____"), "as outras linhas ficam como estavam");
            Assert.That(done, Does.Not.Contain("Tela: _____"));
        }

        [Test]
        public void Item_que_nao_existe_entra_no_final_e_vazio_nao_mexe()
        {
            var text = "Tela: OK\r\n";
            Assert.That(NotebookChecklist.Apply(text, "Leitor SD", "não tem"), Does.Contain("Leitor SD: não tem"));
            Assert.That(NotebookChecklist.Apply(text, "Tela", ""), Is.EqualTo(text), "valor vazio deixa quieto");
        }

        [Test]
        public void Veredito_junta_estado_e_observacao()
        {
            Assert.That(NotebookChecklist.Verdict("OK", "  "), Is.EqualTo("OK"));
            Assert.That(NotebookChecklist.Verdict("OK", "manchas na borda"), Is.EqualTo("OK — manchas na borda"));
        }

        [Test]
        public void Aplica_varios_na_ordem()
        {
            var text = "Tela: _____\r\nTeclado: _____\r\n";
            var done = NotebookChecklist.ApplyAll(text, new[] { ("Tela", "OK"), ("Teclado", "com defeito — tecla A morta") });
            Assert.That(done, Does.Contain("Tela: OK"));
            Assert.That(done, Does.Contain("Teclado: com defeito — tecla A morta"));
        }
    }
}
