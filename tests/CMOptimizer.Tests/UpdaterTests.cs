using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using CMOptimizer.Core;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    /// <summary>O programa publicado nestes testes é o próprio CMOptimizer compilado, servido por um GitHub de mentira.</summary>
    [TestFixture]
    public class UpdaterTests
    {
        private static readonly RSACryptoServiceProvider Key = new(2048) { PersistKeyInCsp = false };
        private static readonly string PublicKey = Key.ToXmlString(false);
        private static readonly byte[] Program = File.ReadAllBytes(AppPaths.Exe);
        private static readonly Version Older = new(1, 0, 0, 0);

        private static ReleaseInfo Release(string? version = null, byte[]? program = null, RSACryptoServiceProvider? key = null, string notes = "Novidades: ação e à toa")
        {
            using var sha = SHA256.Create();
            var data = program ?? Program;
            var r = new ReleaseInfo { Version = version ?? AppPaths.Version, File = "CMOptimizer.exe", Size = data.Length, Sha256 = BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant(), Notes = notes };
            r.Signature = Convert.ToBase64String((key ?? Key).SignData(r.Signed, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
            return r;
        }

        private static MiniServer GitHub(ReleaseInfo info, byte[]? program = null) => new((path, _) =>
            path == "/latest/download/" + Updater.Sheet ? (200, Encoding.UTF8.GetBytes(Json.Write(info))) :
            path == $"/download/v{info.Version}/CMOptimizer.exe" ? (200, program ?? Program) : (404, new byte[0]));

        private sealed class Installed : IDisposable
        {
            private readonly Sandbox _box = new();
            public string Exe { get; }
            public string Folder { get; }
            public Installed() { Exe = Path.Combine(_box.Root, "app", "CMOptimizer.exe"); Folder = Path.Combine(_box.Root, "baixados"); Directory.CreateDirectory(Path.GetDirectoryName(Exe)!); File.WriteAllText(Exe, "versão velha"); }
            public Updater Updater(MiniServer s, Version? current = null, string? key = null) => new(s.Url, key ?? PublicKey, Exe, Folder, current ?? Older);
            public string[] Files => Directory.GetFiles(Path.GetDirectoryName(Exe)!).Select(f => Path.GetFileName(f)!).OrderBy(f => f).ToArray();
            public bool IsNew => File.ReadAllBytes(Exe).SequenceEqual(Program);
            public void Dispose() => _box.Dispose();
        }

        private static void Go(Updater u, string? skip = null) => Task.Run(() => u.Run(skip)).GetAwaiter().GetResult();

        [Test]
        public void Versao_nova_e_baixada_conferida_e_trocada()
        {
            using var pc = new Installed();
            using var s = GitHub(Release());
            var u = pc.Updater(s);
            Go(u);
            Assert.That((u.Phase, u.Found?.Version), Is.EqualTo((UpdatePhase.Ready, AppPaths.Version)), u.Problem);
            Assert.That(pc.IsNew);
            Assert.That(pc.Files, Is.EqualTo(new[] { "CMOptimizer.exe", "CMOptimizer.exe.antigo" }), "a versão anterior fica guardada até a nova abrir");
            SelfUpdate.Clean(pc.Exe, pc.Folder);
            Assert.That(pc.Files, Is.EqualTo(new[] { "CMOptimizer.exe" }));
            Assert.That(Directory.GetFiles(pc.Folder), Is.Empty);
        }

        [Test]
        public void Versao_que_nao_abre_e_desfeita()
        {
            using var pc = new Installed();
            using var s = GitHub(Release());
            Go(pc.Updater(s));
            Assert.That(SelfUpdate.Undo(pc.Exe));
            Assert.That(File.ReadAllText(pc.Exe), Is.EqualTo("versão velha"));
            Assert.That(pc.Files, Is.EqualTo(new[] { "CMOptimizer.exe" }));
            Assert.That(SelfUpdate.Undo(pc.Exe), Is.False, "sem versão guardada não há o que desfazer");
        }

        [Test]
        public void Mesma_versao_antiga_ou_marcada_como_ruim_nao_troca()
        {
            using var pc = new Installed();
            using var s = GitHub(Release());
            var u = pc.Updater(s, new Version(AppPaths.Version + ".0"));
            Go(u);
            Assert.That((u.Phase, u.Found), Is.EqualTo((UpdatePhase.Idle, (ReleaseInfo?)null)));
            Go(u = pc.Updater(s, new Version(99, 0, 0)));
            Assert.That(u.Phase, Is.EqualTo(UpdatePhase.Idle), "nunca volta para uma versão mais antiga");
            Go(u = pc.Updater(s), AppPaths.Version);
            Assert.That(u.Phase, Is.EqualTo(UpdatePhase.Idle));
            Assert.That(pc.IsNew, Is.False);
            Assert.That(s.Requests.Any(r => r.Head.Contains(".exe")), Is.False, "nem baixa");
        }

        [Test]
        public void Sem_a_assinatura_da_Compuword_nada_e_instalado()
        {
            using var other = new RSACryptoServiceProvider(2048) { PersistKeyInCsp = false };
            var changed = Release(); changed.Notes += "!";
            var unsigned = Release(); unsigned.Signature = "";
            foreach (var info in new[] { Release(key: other), changed, unsigned })
            {
                using var pc = new Installed();
                using var s = GitHub(info);
                var u = pc.Updater(s);
                Go(u);
                Assert.That(u.Phase, Is.EqualTo(UpdatePhase.Failed));
                Assert.That(u.Problem, Does.Contain("assinatura"));
                Assert.That(pc.IsNew, Is.False);
            }
        }

        [Test]
        public void Programa_trocado_no_servidor_e_recusado()
        {
            using var pc = new Installed();
            var fake = (byte[])Program.Clone(); fake[fake.Length - 1] ^= 1;
            using (var s = GitHub(Release(), fake)) { var u = pc.Updater(s); Go(u); Assert.That((u.Phase, pc.IsNew), Is.EqualTo((UpdatePhase.Failed, false))); Assert.That(u.Problem, Does.Contain("não confere")); }
            // Assinado por engano: não é o CMOptimizer ou é outra versão.
            var text = Encoding.UTF8.GetBytes("isto não é um programa");
            using (var s = GitHub(Release(program: text), text)) { var u = pc.Updater(s); Go(u); Assert.That((u.Phase, pc.IsNew), Is.EqualTo((UpdatePhase.Failed, false))); }
            using (var s = GitHub(Release("9.9.9"))) { var u = pc.Updater(s); Go(u); Assert.That((u.Phase, pc.IsNew), Is.EqualTo((UpdatePhase.Failed, false))); Assert.That(u.Problem, Does.Contain("9.9.9")); }
            Assert.That(pc.Files, Is.EqualTo(new[] { "CMOptimizer.exe" }));
        }

        [Test]
        public void Programa_da_outra_arquitetura_e_recusado()
        {
            bool x64 = AppPaths.Arch == "x64";
            using var pc = new Installed();
            var name = new AssemblyName("CMOptimizer") { Version = new Version(AppPaths.Version + ".0") };
            var made = AppDomain.CurrentDomain.DefineDynamicAssembly(name, AssemblyBuilderAccess.Save, Path.GetDirectoryName(pc.Exe));
            made.DefineDynamicModule("CMOptimizer", "outra.exe");
            made.Save("outra.exe", x64 ? PortableExecutableKinds.ILOnly | PortableExecutableKinds.Required32Bit : PortableExecutableKinds.ILOnly | PortableExecutableKinds.PE32Plus, x64 ? ImageFileMachine.I386 : ImageFileMachine.AMD64);
            var file = Path.Combine(Path.GetDirectoryName(pc.Exe)!, "outra.exe");
            var other = File.ReadAllBytes(file);
            File.Delete(file);
            using var s = GitHub(Release(program: other), other);
            var u = pc.Updater(s);
            Go(u);
            Assert.That((u.Phase, pc.IsNew), Is.EqualTo((UpdatePhase.Failed, false)));
            Assert.That(u.Problem, Does.Contain("não é o Compuword Optimizer " + AppPaths.Arch));
        }

        [Test]
        public void Cada_arquitetura_procura_a_sua_ficha() => Assert.That(Updater.Sheet, Is.EqualTo(IntPtr.Size == 8 ? "versao.json" : "versao-x32.json"));

        [TestCase("CMOptimizer-1.4.0-x64-Portable.exe", true)]
        [TestCase("CMOptimizer-1.4.0-x32-Portable.exe", true)]
        [TestCase("CMOptimizer-1.3.1.exe", true, Description = "o nome avulso de antes")]
        [TestCase("CMOptimizer.exe", false, Description = "o instalado")]
        [TestCase("Otimizador.exe", false, Description = "o nome que a pessoa escolheu")]
        [TestCase("CMOptimizer-9.8.7.exe", false, Description = "já é a versão")]
        public void Portatil_passa_a_se_chamar_como_a_versao_nova(string name, bool changes)
        {
            using var box = new Sandbox();
            var exe = Path.Combine(box.Root, name);
            var published = $"CMOptimizer-9.8.7-{AppPaths.Arch}-Portable.exe";
            File.WriteAllText(exe, "programa");

            File.WriteAllText(exe + ".antigo", "a versão anterior, ainda fechando");
            Assert.That(SelfUpdate.TakeName(exe, "9.8.7"), Is.EqualTo(exe), "espera a anterior sair");
            SelfUpdate.Clean(exe, box.Root + @"\nada");

            var now = SelfUpdate.TakeName(exe, "9.8.7");
            Assert.That(Path.GetFileName(now), Is.EqualTo(changes ? published : name));
            Assert.That(Directory.GetFiles(box.Root).Select(Path.GetFileName), Is.EqualTo(new[] { Path.GetFileName(now) }));
            Assert.That(SelfUpdate.TakeName(now, "9.8.7"), Is.EqualTo(now), "uma vez basta");
        }

        [Test]
        public void Nome_novo_que_ja_existe_nao_e_sobrescrito()
        {
            using var box = new Sandbox();
            string exe = Path.Combine(box.Root, "CMOptimizer-1.4.0-x64-Portable.exe"), there = Path.Combine(box.Root, $"CMOptimizer-9.8.7-{AppPaths.Arch}-Portable.exe");
            File.WriteAllText(exe, "este"); File.WriteAllText(there, "baixado à mão");
            Assert.That(SelfUpdate.TakeName(exe, "9.8.7"), Is.EqualTo(exe));
            Assert.That((File.ReadAllText(exe), File.ReadAllText(there)), Is.EqualTo(("este", "baixado à mão")));
        }

        [Test]
        public void Atalhos_acompanham_o_nome_novo()
        {
            using var box = new Sandbox();
            string Make(string link, string target)
            {
                var file = Path.Combine(box.Root, link);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(target, "programa");
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
                var l = shell.CreateShortcut(file); l.TargetPath = target; l.Arguments = "--pagina drivers"; l.IconLocation = target + ",0"; l.Save();
                return file;
            }
            string from = Path.Combine(box.Root, "CMOptimizer-1.4.0-x64-Portable.exe"), to = Path.Combine(box.Root, "CMOptimizer-9.8.7-x64-Portable.exe"), alien = Path.Combine(box.Root, "outro.exe");
            string desk = Make(@"mesa\CMOptimizer.lnk", from), menu = Make(@"menu\Programas\CMOptimizer.lnk", from), other = Make(@"mesa\Outro.lnk", alien), hidden = Make(@"mesa\pasta\fora.lnk", from);
            File.WriteAllText(Path.Combine(box.Root, @"mesa\estragado.lnk"), "não é um atalho");
            File.Move(from, to);
            Assert.That(Shortcuts.Follow(from, to, new[] { (Path.Combine(box.Root, "mesa"), false), (Path.Combine(box.Root, "menu"), true), (Path.Combine(box.Root, "não existe"), true) }), Is.EqualTo(2));
            Assert.That((Shortcuts.Target(desk), Shortcuts.Target(menu), Shortcuts.Target(other), Shortcuts.Target(hidden)), Is.EqualTo((to, to, alien, from)));
            var link = Encoding.Unicode.GetString(File.ReadAllBytes(desk).Concat(new byte[1]).ToArray()) + Encoding.Unicode.GetString(File.ReadAllBytes(desk).Skip(1).ToArray());
            Assert.That((link.Contains("--pagina drivers"), link.Contains(from + ",0") || link.Contains(from)), Is.EqualTo((true, false)), "o resto do atalho não muda, e o ícone acompanha");
        }

        [TestCase("1.2")]
        [TestCase("1.2.3.4")]
        [TestCase("..\\1")]
        public void Ficha_mal_preenchida_e_recusada(string version) => Assert.That(() => Release(version).Verify(PublicKey), Throws.InstanceOf<InvalidDataException>());

        [Test]
        public void Repositorio_ainda_vazio_ou_sem_internet_so_vira_aviso()
        {
            using var pc = new Installed();
            using var s = new MiniServer((_, _) => (404, new byte[0]));
            var u = pc.Updater(s);
            Go(u);
            Assert.That(u.Phase, Is.EqualTo(UpdatePhase.Failed));
            Assert.That(pc.Files, Is.EqualTo(new[] { "CMOptimizer.exe" }));
        }

        [Test]
        public void Troca_como_administrador_confere_tudo_de_novo()
        {
            using var pc = new Installed();
            void Drop(ReleaseInfo info, byte[] program)
            {
                Directory.CreateDirectory(pc.Folder);
                Json.Save(Path.Combine(pc.Folder, "versao.json"), info);
                File.WriteAllBytes(Path.Combine(pc.Folder, "CMOptimizer-" + info.Version + ".exe"), program);
            }
            var fake = (byte[])Program.Clone(); fake[100] ^= 1;
            Drop(Release(), fake);
            Assert.That(Updater.SwapFrom(pc.Folder, pc.Exe, PublicKey, Older), Is.EqualTo(1), "alguém trocou o arquivo depois de baixado");
            Drop(Release(), Program);
            Assert.That(Updater.SwapFrom(pc.Folder, pc.Exe, PublicKey, new Version(99, 0, 0)), Is.EqualTo(1), "não aceita voltar versão");
            Assert.That(pc.Files, Is.EqualTo(new[] { "CMOptimizer.exe" }));
            Assert.That(Updater.SwapFrom(pc.Folder, pc.Exe, PublicKey, Older), Is.EqualTo(0));
            Assert.That(pc.IsNew);
            Assert.That(Updater.SwapFrom(Path.Combine(pc.Folder, "nada"), pc.Exe, PublicKey, Older), Is.EqualTo(1));
        }

        [Test]
        public void Chave_publica_do_app_e_valida()
        {
            using var rsa = new RSACryptoServiceProvider { PersistKeyInCsp = false };
            rsa.FromXmlString(Compuword.UpdateKey);
            Assert.That(rsa.KeySize, Is.EqualTo(3072));
            Assert.That(rsa.PublicOnly, "a parte privada nunca pode ir no programa");
        }
    }
}
