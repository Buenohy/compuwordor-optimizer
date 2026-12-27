using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CMOptimizer.Core;
using CMOptimizer.Services;
using CMOptimizer.Views;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    [TestFixture]
    public class DriverRemovalTests
    {
        private Sandbox _box = null!;
        private string _package = "", _copies = "";

        [SetUp]
        public void Prepare()
        {
            _box = new Sandbox();
            _copies = Path.Combine(_box.Root, "CMOptimizer", "drivers-removidos");
            var dir = Path.Combine(_box.Root, "FileRepository", "e2fn.inf_amd64_1a2b");
            Directory.CreateDirectory(Path.Combine(dir, "x64"));
            _package = Path.Combine(dir, "e2fn.inf");
            File.WriteAllText(_package, "[Version]");
            File.WriteAllText(Path.Combine(dir, "e2fn.PNF"), "feito pelo Windows");
            File.WriteAllBytes(Path.Combine(dir, "x64", "e2fn.sys"), new byte[2000]);
        }

        [TearDown] public void Clean() => _box.Dispose();

        private const string Win11 = "10.0.26100.1";
        private static readonly HashSet<string> NoDisks = new();

        private static DriverDevice Card(string version = "2.1.4.3", string provider = "Intel", string inf = "oem7.inf", string cls = "Net", int problem = 0, string id = @"PCI\VEN_8086&DEV_15F3\1", string name = "Placa de rede") =>
            new() { Id = id, Name = name, Class = cls, Provider = provider, Inf = inf, VersionText = version, Problem = problem, Ids = new[] { @"PCI\VEN_8086&DEV_15F3" } };

        private static DriverPack Pack(params DriverDevice[] devices) => DriverReader.Group(devices)[0];

        // ---------- a pergunta ----------

        [Test]
        public void Pergunta_diz_o_que_acontece_e_como_voltar()
        {
            var plan = RemovalPlan.Of(Pack(Card(), Card(id: "b", name: "Outra porta")), 26200, NoDisks, 1_340_000, true);
            Assert.That((plan.Blocked, plan.Keeps), Is.EqualTo(((string?)null, true)));
            Assert.That(plan.Text, Does.StartWith("Este PC pode ficar sem internet"));
            Assert.That(plan.Text, Does.Contain("a versão 2.1.4.3 (Intel)"));
            Assert.That(plan.Text, Does.Contain("atende também"));
            Assert.That(plan.Text, Does.Contain("guarda uma cópia (1,3 MB): use Devolver"));
            Assert.That(plan.Text, Does.Contain("ponto de restauração"));
        }

        [Test]
        public void Pacote_grande_nao_fica_guardado()
        {
            var plan = RemovalPlan.Of(Pack(Card(cls: "Display")), 26200, NoDisks, 2_000_000_000, false);
            Assert.That((plan.Keeps, plan.Text.Contains("vídeo básico"), plan.Text.Contains("não fica cópia"), plan.Text.Contains("ponto de restauração")), Is.EqualTo((false, true, true, false)));
            Assert.That(RemovalPlan.Of(Pack(Card()), 26200, NoDisks, null, false).Text, Does.Contain("Não dá para guardar uma cópia"));
        }

        [Test]
        public void Dispositivo_virtual_sugere_desinstalar_o_programa() =>
            Assert.That(RemovalPlan.Of(Pack(Card(id: @"ROOT\NET\0000", provider: "Oracle")), 26200, NoDisks, 1000, false).Text, Does.Contain("em Aplicativos"));

        [TestCase("net1yx64.inf", "Net", 0, 26200, "faz parte do Windows")]
        [TestCase("oem5.inf", "Firmware", 0, 26200, "firmware")]
        [TestCase("", "Net", 28, 26200, "não tem driver")]
        [TestCase("oem5.inf", "USB", 0, 7601, "USB 3.0")]
        [TestCase("oem5.inf & format", "Net", 0, 26200, "faz parte do Windows")]
        public void Recusa_o_que_nao_deve_sair(string inf, string cls, int problem, int build, string why)
        {
            var plan = RemovalPlan.Of(Pack(Card(inf: inf, cls: cls, problem: problem)), build, NoDisks, 1000, true);
            Assert.That(plan.Blocked, Does.Contain(why));
        }

        [Test]
        public void Recusa_o_driver_do_caminho_do_disco()
        {
            var raid = Pack(Card(cls: "SCSIAdapter", id: @"PCI\RAID\1"));
            Assert.That(RemovalPlan.Of(raid, 26200, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"pci\raid\1" }, 1000, true).Blocked, Does.Contain("pode não ligar"));
            Assert.That(RemovalPlan.Of(raid, 26200, NoDisks, 1000, true).Blocked, Is.Null, "controladora sem disco pode sair");
            Assert.That(RemovalPlan.Of(Pack(Card(cls: "USB")), 9200, NoDisks, 1000, true).Blocked, Is.Null, "do Windows 8 em diante há driver USB 3.0 do próprio Windows");
        }

        // ---------- a cópia ----------

        private RemovedStore Store() => new(_copies) { Find = _ => _package, Guard = d => Directory.CreateDirectory(d) };

        [Test]
        public void Guarda_o_pacote_inteiro_e_acha_de_novo()
        {
            var s = Store();
            Assert.That(s.SizeOf("oem7.inf"), Is.EqualTo(2009), "sem contar o .pnf");
            var r = s.Keep(Pack(Card()));
            var found = s.List().Single();
            Assert.That((found.Folder, found.File, found.Size, found.Main.VersionText), Is.EqualTo((r.Folder, "e2fn.inf", 2009L, "2.1.4.3")));
            Assert.That(File.ReadAllText(s.PathOf(found)), Is.EqualTo("[Version]"));
            var folder = Path.GetDirectoryName(s.PathOf(found))!;
            Assert.That((File.Exists(Path.Combine(folder, "x64", "e2fn.sys")), File.Exists(Path.Combine(folder, "e2fn.PNF"))), Is.EqualTo((true, false)));
            Assert.That(found.Date?.Date, Is.EqualTo(DateTime.Today));
            s.Drop(found);
            Assert.That(s.List(), Is.Empty);
        }

        [Test]
        public void Copia_estragada_nao_aparece()
        {
            var s = Store();
            Assert.That(s.List(), Is.Empty, "pasta que ainda não existe");
            var r = s.Keep(Pack(Card()));
            File.Delete(s.PathOf(r));
            Assert.That(s.List(), Is.Empty, "ficha sem o pacote");
            s.Find = _ => null;
            Assert.Throws<IOException>(() => s.Keep(Pack(Card())));
        }

        [Test]
        public void So_administrador_escreve_na_pasta_das_copias()
        {
            var dir = Path.Combine(_box.Root, "protegida");
            Directory.CreateDirectory(dir);
            Assert.DoesNotThrow(() => AdminFolder.Guard(dir), "pasta que já existia");
            var rules = AdminFolder.Rules(true).GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier)).Cast<System.Security.AccessControl.FileSystemAccessRule>().ToList();
            Assert.That(rules.Where(r => (r.FileSystemRights & System.Security.AccessControl.FileSystemRights.WriteData) != 0).Select(r => r.IdentityReference.Value).Distinct(), Is.EquivalentTo(new[] { "S-1-5-32-544", "S-1-5-18" }));
        }

        [Test]
        public void Acha_o_pacote_pelo_conteudo_do_inf()
        {
            var inf = Path.Combine(_box.Root, "oem7.inf");
            File.WriteAllText(inf, "[Version]");
            var other = Path.Combine(_box.Root, "FileRepository", "a.inf_amd64_1", "a.inf");
            Directory.CreateDirectory(Path.GetDirectoryName(other)!);
            File.WriteAllText(other, "[Verslon]"); // mesmo tamanho, outro conteúdo
            Assert.That(RemovedStore.Search(inf, Path.Combine(_box.Root, "FileRepository")), Is.EqualTo(_package));
            File.WriteAllText(inf, "[Outro]");
            Assert.That(RemovedStore.Search(inf, Path.Combine(_box.Root, "FileRepository")), Is.Null);
            Assert.That(RemovedStore.Search(inf, Path.Combine(_box.Root, "nao-existe")), Is.Null);
        }

        // ---------- remover e devolver ----------

        /// <summary>Um PC de mentira, em que a remoção e a devolução mudam a lista de dispositivos.</summary>
        private (DriverCheck Check, List<DriverDevice> Pc) Pc(params DriverDevice[] devices)
        {
            var pc = devices.ToList();
            var check = new DriverCheck(new MemoryRegistry(), 26200, null) { ReadDevices = () => pc.ToList(), Store = Store(), Pause = 1, DiskPath = _ => NoDisks, Installed = inf => pc.Any(d => d.Inf.Same(inf)) };
            check.Load().Wait();
            return (check, pc);
        }

        private static InstallResult Remove(DriverCheck c, DriverPack? p = null) { p ??= c.Packs[0]; return c.Remove(p, c.Plan(p, false), (_, _) => { }).GetAwaiter().GetResult(); }
        private static InstallResult Restore(DriverCheck c) => c.Restore(c.Packs[0], (_, _) => { }).GetAwaiter().GetResult();
        private static readonly InstallResult Fine = DriverUninstaller.Outcome(0);

        [Test]
        public void Remove_e_a_linha_oferece_devolver()
        {
            var (check, pc) = Pc(Card());
            string? asked = null;
            check.Uninstall = (inf, _) => { asked = inf; Assert.That(Store().List(), Has.Count.EqualTo(1), "a cópia vem antes"); pc[0] = Card(Win11, "Microsoft", "net1yx64.inf"); return Task.FromResult(DriverUninstaller.Outcome(0)); };
            var r = Remove(check);
            Assert.That((r.Ok, r.Message, asked), Is.EqualTo((true, "Driver removido. Placa de rede agora usa o driver do Windows.", "oem7.inf")));
            var p = check.Packs.Single();
            var row = new DriverRow(p);
            Assert.That((p.Gone, p.CanRemove, p.Level, check.WindowsDevices, check.Outdated), Is.EqualTo((true, false, Level.Unknown, 0, 0)));
            Assert.That((row.New, row.NewDate, row.Now, row.CanUpdate, row.Glyph), Is.EqualTo(("Removido", "Cópia da 2.1.4.3", Win11, false, "trash")));

            check.InstallInf = inf => { Assert.That(File.Exists(inf)); pc[0] = Card(); return Task.FromResult(DriverCheck.Outcome(0)); };
            r = Restore(check);
            Assert.That((r.Ok, r.Message), Is.EqualTo((true, "Driver devolvido.")));
            p = check.Packs.Single();
            Assert.That((p.Gone, p.State, p.Result, p.Main.VersionText), Is.EqualTo((false, DriverState.Updated, "Devolvido.", "2.1.4.3")));
            Assert.That(Store().List(), Is.Empty, "a cópia já cumpriu o papel");
        }

        [Test]
        public void Diz_com_o_que_a_peca_ficou()
        {
            var (check, pc) = Pc(Card());
            check.Uninstall = (_, _) => { pc[0] = Card("", "", "", problem: 28); return Task.FromResult(DriverUninstaller.Outcome(0)); };
            Assert.That(Remove(check).Message, Is.EqualTo("Driver removido. Placa de rede está sem driver agora."));
            Assert.That((check.Packs[0].Level, check.Packs[0].Gone, new DriverRow(check.Packs[0]).Trouble), Is.EqualTo((Level.Critical, true, "Sem driver instalado")));

            (check, pc) = Pc(Card("3.0.0.0"));
            check.Uninstall = (_, _) => { pc[0] = Card("2.9.0.0", inf: "oem4.inf"); return Task.FromResult(DriverUninstaller.Outcome(0)); };
            Assert.That(Remove(check).Message, Is.EqualTo("Driver removido. Placa de rede voltou para a versão 2.9.0.0, que o Windows já tinha."));
            var p = check.Packs.Single(x => x.Main.VersionText == "2.9.0.0");
            Assert.That((p.Gone, p.CanRemove, p.Removed?.Main.VersionText), Is.EqualTo((false, true, "3.0.0.0")), "volta a ser uma linha normal, com a cópia no menu");
        }

        [Test]
        public void Pede_para_reiniciar_quando_a_peca_nao_larga_o_driver()
        {
            foreach (var code in new[] { 0, 3010 })
            {
                var (check, pc) = Pc(Card());
                check.Uninstall = (_, _) => { check.Installed = _ => false; return Task.FromResult(DriverUninstaller.Outcome(code)); }; // o pacote saiu, mas o dispositivo continua igual
                var r = Remove(check);
                Assert.That((r.Ok, r.Reboot, r.Message), Is.EqualTo((true, true, "Driver removido. Reinicie o PC para concluir.")));
                var p = check.Packs.Single();
                Assert.That((p.Gone, p.Pending, p.CanRemove, new DriverRow(p).New, new DriverRow(p).Trouble), Is.EqualTo((true, true, false, "Removido", "Reinicie o PC para concluir a remoção")));
                Assert.That(Store().List(), Has.Count.EqualTo(1), "a cópia não pode sumir enquanto o PC não reinicia");
                Store().Drop(Store().List()[0]);
            }
        }

        [Test]
        public void Sucesso_que_nao_mudou_nada_vira_falha()
        {
            var (check, _) = Pc(Card());
            check.Uninstall = (_, _) => Task.FromResult(DriverUninstaller.Outcome(0));
            var r = Remove(check);
            Assert.That((r.Ok, check.Packs[0].Result, check.Packs[0].CanRemove), Is.EqualTo((false, "O driver continua instalado. Reinicie o PC e tente de novo.", true)));
            Assert.That(Store().List(), Is.Empty);
        }

        [Test]
        public void Falha_nao_deixa_copia_para_tras_e_conta_o_motivo()
        {
            var (check, _) = Pc(Card());
            check.Uninstall = (_, _) => Task.FromResult(DriverUninstaller.Outcome(unchecked((int)0xE000023D)));
            var r = Remove(check);
            Assert.That((r.Ok, check.Packs[0].Result), Is.EqualTo((false, r.Message)));
            Assert.That(r.Message, Does.Contain("em uso"));
            Assert.That(Store().List(), Is.Empty);
        }

        [Test]
        public void Sem_a_copia_prometida_nada_e_removido()
        {
            var (check, _) = Pc(Card());
            check.Store.Guard = _ => throw new IOException("Espaço insuficiente no disco.");
            bool called = false;
            check.Uninstall = (_, _) => { called = true; return Task.FromResult(Fine); };
            var r = Remove(check);
            Assert.That((r.Ok, called), Is.EqualTo((false, false)));
            Assert.That(r.Message, Is.EqualTo("Não deu para guardar a cópia, então o driver não foi removido: Espaço insuficiente no disco."));
        }

        [Test]
        public void Dispositivo_desligado_continua_na_lista_e_devolve_depois()
        {
            var (check, pc) = Pc(Card(id: "usb", cls: "Ports", name: "USB Serial"));
            check.Uninstall = (_, _) => { pc.Clear(); return Task.FromResult(DriverUninstaller.Outcome(0)); };
            Assert.That(Remove(check).Ok);
            var p = check.Packs.Single();
            Assert.That((p.Absent, p.Gone, p.Problem, new DriverRow(p).Now), Is.EqualTo((true, true, 0, "Desligado")));
            check.InstallInf = _ => Task.FromResult(DriverCheck.Outcome(259)); // nenhum dispositivo para instalar agora
            Assert.That(Restore(check).Message, Does.Contain("quando você ligar"));
            Assert.That(check.Packs, Is.Empty);
        }

        [Test]
        public void Windows_que_prefere_outro_driver_mantem_a_copia()
        {
            var (check, pc) = Pc(Card());
            check.Uninstall = (_, _) => { pc[0] = Card(Win11, "Microsoft", "net1yx64.inf"); return Task.FromResult(DriverUninstaller.Outcome(0)); };
            Remove(check);
            check.InstallInf = _ => Task.FromResult(DriverCheck.Outcome(259));
            var r = Restore(check);
            Assert.That((r.Ok, check.Packs[0].Gone, check.Packs[0].Result), Is.EqualTo((false, true, r.Message)));
            Assert.That(Store().List(), Has.Count.EqualTo(1));
        }

        [Test]
        public void O_que_voltou_por_outro_caminho_sai_da_lista_de_removidos()
        {
            var (check, pc) = Pc(Card());
            check.Uninstall = (_, _) => { pc[0] = Card(Win11, "Microsoft", "net1yx64.inf"); return Task.FromResult(DriverUninstaller.Outcome(0)); };
            Remove(check);
            pc[0] = Card(inf: "oem9.inf"); // o Windows Update instalou de novo a mesma versão
            check.Load().Wait();
            Assert.That((check.Packs.Single().Removed, check.Packs[0].CanRemove), Is.EqualTo(((RemovedDriver?)null, true)));
        }

        [Test]
        public void Removido_nao_entra_na_busca_nem_no_atualizar_todos()
        {
            var (check, pc) = Pc(Card());
            check.Uninstall = (_, _) => { pc[0] = Card(Win11, "Microsoft", "net1yx64.inf"); return Task.FromResult(DriverUninstaller.Outcome(0)); };
            Remove(check);
            check.NewCatalog = () => throw new AssertionException("não deveria procurar");
            check.AskWindows = () => Task.FromResult(new List<WindowsDriver> { new() { HardwareId = @"PCI\VEN_8086&DEV_15F3", Item = new UpdateItem { Title = "Intel - Net - 2.1.5.12", Raw = new object() } } });
            check.NewCatalog = () => new CatalogClient();
            check.Search().Wait();
            var p = check.Packs.Single();
            Assert.That((p.Gone, p.Offer?.VersionText, check.Outdated, new DriverRow(p).CanUpdate), Is.EqualTo((true, "2.1.5.12", 0, false)), "a oferta fica no menu da linha");
        }

        [System.Runtime.InteropServices.DllImport("setupapi.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, EntryPoint = "SetupCopyOEMInfW", SetLastError = true)]
        private static extern bool SetupCopyOEMInf(string source, string? location, uint type, uint style, System.Text.StringBuilder name, uint size, IntPtr needed, IntPtr component);

        /// <summary>Põe um pacote no Windows, copia, remove e confere, com as funções de verdade. Só num PC de testes: CMO_INF aponta para o .inf.</summary>
        [Test, Explicit("mexe nos drivers do Windows")]
        public void De_verdade_copia_e_remove_um_pacote()
        {
            var name = new System.Text.StringBuilder(260);
            Assert.That(SetupCopyOEMInf(Environment.GetEnvironmentVariable("CMO_INF")!, null, 0, 0, name, 260, IntPtr.Zero, IntPtr.Zero), "código " + System.Runtime.InteropServices.Marshal.GetLastWin32Error());
            var inf = Path.GetFileName(name.ToString());
            Console.WriteLine($"{inf} -> {RemovedStore.Locate(inf)}");
            var store = new RemovedStore(_copies);
            var copy = store.Keep(Pack(Card(inf: inf)));
            Console.WriteLine($"cópia: {copy.Size} bytes, {string.Join(", ", Directory.GetFiles(Path.GetDirectoryName(store.PathOf(copy))!).Select(Path.GetFileName))}");
            var old = DriverUninstaller.Older(inf, new List<DriverDevice> { Card(id: @"PCI\NAO_EXISTE\1") }); // o caminho do Windows 7
            Console.WriteLine($"remoção: {old.Ok}, {old.Message}; {inf} ainda existe: {File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "inf", inf))}");
            Assert.That(old.Ok, old.Message);
            Console.WriteLine($"discos: {string.Join(" | ", DriverReader.DiskPath(DriverReader.Read(WindowsRegistry.Instance)))}");
        }

        [Test]
        public void Traduz_as_respostas_da_remocao()
        {
            Assert.That((DriverUninstaller.Outcome(0).Ok, DriverUninstaller.Outcome(3010).Ok, DriverUninstaller.Outcome(3010).Reboot), Is.EqualTo((true, true, true)));
            Assert.That(DriverUninstaller.Outcome(5).Message, Is.EqualTo("Precisa de administrador."));
            Assert.That(DriverUninstaller.Outcome(-1).Message, Does.Contain("0xFFFFFFFF"));
            Assert.That(DriverUninstaller.Run("netwtw08.inf", new List<DriverDevice>(), 26200).Result.Ok, Is.False, "nunca manda ao pnputil um driver do Windows");
        }
    }
}
