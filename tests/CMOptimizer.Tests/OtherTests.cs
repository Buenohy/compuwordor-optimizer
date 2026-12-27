using System;
using System.IO;
using System.Linq;
using CMOptimizer.Core;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    [TestFixture]
    public class StartupTests
    {
        private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run", Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

        [Test]
        public void Le_e_grava_a_marca_do_Gerenciador_de_Tarefas()
        {
            var r = new MemoryRegistry();
            r.Set(Hive.CurrentUser, Run, "Jogo", RegValue.S("\"C:\\Jogo\\jogo.exe\" -x"));
            r.Set(Hive.LocalMachine, Run, "Driver", RegValue.S("C:\\Driver\\d.exe"));
            r.Set(Hive.LocalMachine, Approved, "Driver", RegValue.B(new byte[] { 3, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 }));
            var h = new ChangeHistory(r, null);
            var s = new StartupService(r, h, TweakTests.Win81);
            var items = s.Apps().Where(a => a.Id.Contains("Run|")).ToDictionary(a => a.Name);
            Assert.That(items["Jogo"].Enabled); Assert.That(items["Jogo"].NeedsAdmin, Is.False); Assert.That(items["Jogo"].Broken);
            Assert.That(items["Driver"].Enabled, Is.False); Assert.That(items["Driver"].NeedsAdmin);
            s.SetEnabled(items["Jogo"], false);
            var b = (byte[])r.Get(Hive.CurrentUser, Approved, "Jogo")!.Data;
            Assert.That(b, Has.Length.EqualTo(12)); Assert.That(b[0], Is.EqualTo(3));
            Assert.That(DateTime.FromFileTimeUtc(BitConverter.ToInt64(b, 4)), Is.EqualTo(DateTime.UtcNow).Within(TimeSpan.FromMinutes(1)));
            Assert.That(r.GetText(Hive.CurrentUser, Run, "Jogo"), Is.Not.Null, "o item não pode ser apagado");
            h.UndoAll();
            Assert.That(r.Get(Hive.CurrentUser, Approved, "Jogo"), Is.Null);
        }

        [TestCase(new byte[] { 2, 0, 0, 0 }, true)] [TestCase(new byte[] { 6, 0, 0, 0 }, true)] [TestCase(new byte[] { 3, 0, 0, 0 }, false)] [TestCase(new byte[] { 7, 0 }, false)] [TestCase(new byte[0], true)]
        public void Marca(byte[] data, bool on) => Assert.That(StartupService.IsApproved(RegValue.B(data)), Is.EqualTo(on));

        [TestCase(1_500_000, 0, StartupImpact.High)] [TestCase(0, 4_000_000, StartupImpact.High)] [TestCase(500_000, 0, StartupImpact.Medium)] [TestCase(100_000, 100_000, StartupImpact.Low)]
        public void Impacto(long cpu, long disk, StartupImpact e) => Assert.That(StartupService.Classify(cpu, disk), Is.EqualTo(e));
    }

    [TestFixture]
    public class TextTests
    {
        [TestCase("\"C:\\Program Files\\A b\\x.exe\" /S /q", @"C:\Program Files\A b\x.exe", "/S /q")]
        [TestCase(@"C:\Program Files\A b\x.exe /S", @"C:\Program Files\A b\x.exe", "/S")]
        [TestCase("MsiExec.exe /X{123}", "MsiExec.exe", "/X{123}")]
        [TestCase(@"C:\x.exe", @"C:\x.exe", "")]
        [TestCase("rundll32 a.dll,B", "rundll32", "a.dll,B")]
        [TestCase("", "", "")]
        public void Comando(string c, string exe, string args)
        {
            var r = CommandLine.Split(c, _ => false);
            Assert.That((r.Exe, r.Args), Is.EqualTo((exe, args)));
        }

        [TestCase("a b", "\"a b\"")] [TestCase("diz \"oi\"", "\"diz \\\"oi\\\"\"")] [TestCase(@"C:\pasta\", "\"C:\\pasta\\\\\"")] [TestCase("a\\\"b", "\"a\\\\\\\"b\"")]
        public void Aspas(string arg, string expected) => Assert.That(Runner.Quote(arg), Is.EqualTo(expected));

        [TestCase(0, "0 bytes")] [TestCase(1, "1 byte")] [TestCase(2048, "2 KB")] [TestCase(5L << 20, "5,0 MB")] [TestCase(901L << 20, "901 MB")] [TestCase((long)(1.5 * (1L << 30)), "1,5 GB")] [TestCase(4L << 40, "4,0 TB")]
        public void Tamanho(long b, string e) => Assert.That(Fmt.Bytes(b), Is.EqualTo(e));

        [Test]
        public void Datas()
        {
            var now = new DateTime(2026, 12, 22, 21, 0, 0);
            Assert.That(Fmt.When(new DateTime(2026, 12, 22, 9, 5, 0), now), Is.EqualTo("hoje, 09:05"));
            Assert.That(Fmt.When(new DateTime(2026, 12, 21, 9, 5, 0), now), Is.EqualTo("ontem, 09:05"));
            Assert.That(Fmt.When(new DateTime(2026, 12, 18), now), Is.EqualTo("há 4 dias"));
            Assert.That(Fmt.When(DateTime.MinValue, now), Is.EqualTo("nunca"));
        }

        [TestCase("[==      20,5%     ]", 0.205)] [TestCase("Verificação 45% concluída.", 0.45)] [TestCase("nada", null)]
        public void Porcentagem(string l, double? e) => Assert.That(RepairService.ParsePercent(l), e == null ? Is.Null : Is.EqualTo(e).Within(0.0001));

        [Test]
        public void Resultado_do_SFC_e_a_frase_depois_da_porcentagem()
        {
            const string pt = "\r\nIniciando verificação do sistema.\r\nVerificação 99% concluída.\r\nVerificação 100% concluída.\r\n\r\nA Proteção de Recursos do Windows encontrou arquivos corrompidos e os reparou com êxito.\r\nPara reparos online, os detalhes estão no arquivo de log CBS em\r\nwindir\\Logs\\CBS\\CBS.log.\r\n";
            Assert.That(RepairService.Verdict(pt), Is.EqualTo("A Proteção de Recursos do Windows encontrou arquivos corrompidos e os reparou com êxito."));
            const string raw = "V\0e\0r\0i\0f\0i\0c\0a\0t\0i\0o\0n\0 \0100% complete.\r\r\n\r\r\nWindows Resource Protection did not find any integrity violations.\r\r\n";
            Assert.That(RepairService.Verdict(raw), Is.EqualTo("Windows Resource Protection did not find any integrity violations."));
            Assert.That(RepairService.Verdict("\r\nO SFC precisa de administrador.\r\n"), Is.EqualTo("O SFC precisa de administrador."));
            Assert.That(RepairService.Verdict(""), Is.EqualTo(""));
        }

        [TestCase("\"C:\\App\\app.exe\",0", @"C:\App\app.exe")] [TestCase(@"C:\App\i.ico", @"C:\App\i.ico")] [TestCase(@"C:\App\app.exe,-101", @"C:\App\app.exe")] [TestCase("", null)]
        public void Icone(string s, string? e) => Assert.That(InstalledAppsService.IconPath(s), Is.EqualTo(e));

        [TestCase("CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond", "Microsoft Corporation")] [TestCase("CN=24803D75-212C-471A-BC57-9EF86AB91435", "")]
        public void Editor(string s, string e) => Assert.That(InstalledAppsService.PublisherName(s), Is.EqualTo(e));

        [TestCase("google.com", "https://google.com")] [TestCase("https://a.b/c?d=1", "https://a.b/c?d=1")] [TestCase("isto não existe", null)] [TestCase("javascript:alert(1)", null)]
        public void Link(string s, string? e) => Assert.That(ToolCatalog.NormalizeLink(s), Is.EqualTo(e));

        [Test]
        public void Nomes_para_procurar_sobras_nunca_sao_genericos()
        {
            Assert.That(InstalledAppsService.Names(new InstalledApp { Name = "VLC media player" }), Is.EqualTo(new[] { "VLC media player" }));
            Assert.That(InstalledAppsService.Names(new InstalledApp { Name = "Notepad++ (64-bit x64)" }), Does.Contain("Notepad++"));
            Assert.That(InstalledAppsService.Names(new InstalledApp { Name = "Steam", Folder = @"C:\Program Files (x86)\Steam" }), Is.Empty);
            Assert.That(InstalledAppsService.Names(new InstalledApp { Name = "Microsoft" }), Is.Empty);
        }

        [Test]
        public void Configuracoes_vao_e_voltam()
        {
            var s = new AppSettings { Theme = "escuro", SmartBoostRamPercent = 77, DesktopBarLeft = null, CleanSelection = { ["lixeira"] = true }, Links = { new QuickLink { Name = "Ação", Target = "https://x.y" } } };
            var b = Json.Read<AppSettings>(Json.Write(s))!;
            Assert.That((b.Theme, b.SmartBoostRamPercent, b.DesktopBarLeft, b.CleanSelection["lixeira"], b.Links[0].Name), Is.EqualTo(("escuro", 77, (double?)null, true, "Ação")));
            var old = Json.Read<AppSettings>("{\"Theme\":\"claro\"}")!;
            Assert.That(old.WarnTemp, "opção nova precisa manter o padrão ao ler um arquivo antigo");
        }

        [Test]
        public void Icones_usados_existem()
        {
            foreach (var t in ToolCatalog.Build(new WindowsVersion { Build = 26200 }).SelectMany(g => g.Items)) Assert.That(Controls.Icon.Exists(t.Icon), t.Icon);
            foreach (var g in TweakCatalog.Groups) Assert.That(Controls.Icon.Exists(g.Icon), g.Icon);
            foreach (var j in RepairService.Jobs(TweakTests.Win81)) Assert.That(Controls.Icon.Exists(j.Icon), j.Icon);
            foreach (FileKind k in Enum.GetValues(typeof(FileKind))) Assert.That(Controls.Icon.Exists(Views.FileRow.GlyphOf(k)), k.ToString());
        }
    }

    [TestFixture]
    public class WindowsTests
    {
        private const string Key = @"Software\CMOptimizer.Teste\Area";

        [Test]
        public void Registro_de_verdade_grava_le_e_desfaz()
        {
            var r = WindowsRegistry.Instance;
            var h = new ChangeHistory(r, null);
            try
            {
                h.Apply("a", "A", tx => { tx.Set(Hive.CurrentUser, Key, "N", RegValue.D(-1)); tx.Set(Hive.CurrentUser, Key, "T", RegValue.S("é")); tx.Set(Hive.CurrentUser, Key, "B", RegValue.B(new byte[] { 9 })); });
                Assert.That(r.GetInt(Hive.CurrentUser, Key, "N"), Is.EqualTo(-1));
                Assert.That(r.GetText(Hive.CurrentUser, Key, "T"), Is.EqualTo("é"));
                h.UndoAll();
                Assert.That(r.KeyExists(Hive.CurrentUser, Key), Is.False);
            }
            finally { try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\CMOptimizer.Teste", false); } catch { } }
        }

        [Test]
        public void Lista_de_processos_tem_este_teste()
        {
            var list = ProcessService.Snapshot();
            var me = list.SingleOrDefault(p => p.Pid == System.Diagnostics.Process.GetCurrentProcess().Id);
            Assert.That(me, Is.Not.Null);
            Assert.That(me!.Name, Does.Contain("CMOptimizer.Tests"));
            Assert.That(me.Memory, Is.GreaterThan(1 << 20));
            var g = ProcessService.Groups(list).Single(x => x.Items.Contains(me));
            Assert.That(g.Protected, "o próprio app não pode se encerrar");
        }

        [Test]
        public void Encerrar_recusa_processo_do_Windows()
        {
            var g = new ProcGroup { Title = "lsass", Protected = true };
            Assert.That(ProcessService.End(g, true), Has.Count.EqualTo(1));
            foreach (var n in new[] { "lsass", "csrss.exe", "explorer", "MsMpEng", "svchost" }) Assert.That(ProcessService.IsCritical(n), n);
        }

        [Test]
        public void Memoria_faz_sentido()
        {
            var m = MemoryInfo.Read();
            Assert.That(m.Total, Is.GreaterThan(1L << 28));
            Assert.That(m.Used + m.Cached + m.Free, Is.EqualTo(m.Total));
        }

        [Test]
        public void Encerra_um_programa_de_verdade()
        {
            // Uma cópia numa pasta só do teste: encerrar por caminho não alcança nada que a pessoa tenha aberto.
            using var box = new Sandbox();
            var exe = Path.Combine(box.Root, "cmo-teste-encerrar.exe");
            File.Copy(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe"), exe);
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "/c set /p x=") { UseShellExecute = false, RedirectStandardInput = true, CreateNoWindow = true })!;
            System.Threading.Thread.Sleep(1500);
            var g = ProcessService.Groups(ProcessService.Snapshot()).Single(x => x.Items.Any(i => i.Pid == p.Id));
            Assert.That(g.Items, Has.Count.EqualTo(1));
            Assert.That(g.Protected, Is.False);
            var errors = ProcessService.End(g, true);
            Assert.That(errors, Is.Empty);
            Assert.That(p.WaitForExit(5000));
        }
    }
}
