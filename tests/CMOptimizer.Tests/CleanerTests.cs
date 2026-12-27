using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using CMOptimizer.Core;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    [TestFixture]
    public class CleanerTests
    {
        private Sandbox _s = null!;
        [SetUp] public void Setup() => _s = new Sandbox();
        [TearDown] public void End() => _s.Dispose();

        private CleanTarget Target(string dir, TimeSpan? age = null, Func<string, bool>? filter = null) =>
            new() { Id = "t", Name = "Teste", MinAge = age ?? TimeSpan.FromHours(1), Roots = () => new[] { new CleanRoot(Path.Combine(_s.Root, dir), true, filter) } };

        [Test]
        public void Apaga_os_velhos_e_deixa_os_recentes()
        {
            var old = _s.File(@"temp\sub\velho.tmp", 5000);
            var fresh = _s.File(@"temp\novo.tmp", 700, 0.1);
            var t = Target("temp");
            Cleaner.Scan(t, CancellationToken.None);
            Assert.That(t.Bytes, Is.EqualTo(5000));
            Assert.That(t.Files, Is.EqualTo(1));
            var o = Cleaner.Clean(t, null, CancellationToken.None);
            Assert.That(o.Freed, Is.EqualTo(5000));
            Assert.That(File.Exists(old), Is.False);
            Assert.That(File.Exists(fresh), "arquivo recente não pode sumir");
            Assert.That(Directory.Exists(Path.Combine(_s.Root, @"temp\sub")), Is.False, "subpasta vazia deveria sair");
            Assert.That(Directory.Exists(Path.Combine(_s.Root, "temp")), "a pasta de origem fica");
        }

        [Test]
        public void Arquivo_extraido_agora_com_data_antiga_fica()
        {
            var p = _s.File(@"temp\setup\peca.dll", 100);
            File.SetCreationTime(p, DateTime.Now); // instalador aberto agora: alterado há anos, criado agora
            File.SetLastWriteTime(p, new DateTime(2020, 1, 1));
            var entry = new FileEntry(p, 100, new DateTime(2020, 1, 1), DateTime.Now, FileAttributes.Normal);
            Assert.That(entry.Newest, Is.GreaterThan(DateTime.Now.AddMinutes(-1)));
        }

        [Test]
        public void Arquivo_em_uso_e_contado_e_fica()
        {
            var p = _s.File(@"temp\aberto.log", 300);
            _s.File(@"temp\livre.log", 200);
            using (new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var o = Cleaner.Clean(Target("temp"), null, CancellationToken.None);
                Assert.That(o.Skipped, Is.EqualTo(1));
                Assert.That(o.Freed, Is.EqualTo(200));
            }
            Assert.That(File.Exists(p));
        }

        [Test]
        public void Somente_leitura_tambem_sai()
        {
            var p = _s.File(@"temp\protegido.tmp", 10);
            File.SetAttributes(p, FileAttributes.ReadOnly);
            Cleaner.Clean(Target("temp"), null, CancellationToken.None);
            Assert.That(File.Exists(p), Is.False);
        }

        [Test]
        public void Filtro_protege_os_outros_arquivos()
        {
            var keep = _s.File(@"explorer\iconcache_32.db");
            var go = _s.File(@"explorer\thumbcache_96.db");
            Cleaner.Clean(Target("explorer", null, n => n.StartsWith("thumbcache_")), null, CancellationToken.None);
            Assert.That(File.Exists(keep));
            Assert.That(File.Exists(go), Is.False);
        }

        /// <summary>Pastas criadas pelo teste nascem com a data de agora; esta envelhece todas.</summary>
        private void Age(string dir, double hours = 48)
        {
            var root = Path.Combine(_s.Root, dir);
            foreach (var d in Directory.GetDirectories(root, "*", SearchOption.AllDirectories).Concat(new[] { root }).OrderByDescending(d => d.Length))
            {
                Directory.SetCreationTime(d, DateTime.Now.AddHours(-hours));
                Directory.SetLastWriteTime(d, DateTime.Now.AddHours(-hours));
            }
        }

        private CleanTarget Temp() => new() { Id = "t", Name = "Temporários", WholeFolders = true, Roots = () => new[] { new CleanRoot(Path.Combine(_s.Root, "temp")) } };

        [Test]
        public void Pasta_temporaria_com_programa_ativo_fica_inteira()
        {
            var goes = _s.File(@"temp\antiga\a\resto.dat", 1000);
            var active = _s.File(@"temp\instalando\peca-velha.dll", 500);
            _s.File(@"temp\instalando\registro.log", 10, 0.2);
            var library = _s.File(@"temp\_MEI1234\modulo.pyd", 300);
            var data = _s.File(@"temp\_MEI1234\dados\textos.json", 40);
            Directory.CreateDirectory(Path.Combine(_s.Root, @"temp\vazia-antiga"));
            Age("temp");
            var fresh = Path.Combine(_s.Root, @"temp\vazia-nova");
            Directory.CreateDirectory(fresh);

            using (new FileStream(library, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var o = Cleaner.Clean(Temp(), null, CancellationToken.None);
                Assert.That(o.Freed, Is.EqualTo(1000));
                Assert.That(o.Skipped, Is.EqualTo(2), "os dois arquivos do programa aberto");
            }
            Assert.That(File.Exists(goes), Is.False);
            Assert.That(Directory.Exists(Path.Combine(_s.Root, @"temp\antiga")), Is.False);
            Assert.That(File.Exists(active), "a pasta teve movimento na última hora");
            Assert.That(File.Exists(data), "o programa aberto ainda pode precisar deste arquivo");
            Assert.That(Directory.Exists(fresh), "alguém acabou de criar e ainda vai usar");
            Assert.That(Directory.Exists(Path.Combine(_s.Root, @"temp\vazia-antiga")), Is.False);

            // Fechado o programa, a pasta dele sai na próxima limpeza.
            Assert.That(Cleaner.Clean(Temp(), null, CancellationToken.None).Freed, Is.EqualTo(340));
        }

        [Test]
        public void Pasta_de_onde_um_programa_roda_fica()
        {
            var exe = _s.File(@"temp\portatil\programa.exe", 1);
            File.Copy(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe"), exe, true);
            var note = _s.File(@"temp\portatil\leia.txt", 90);
            foreach (var set in new Action<string, DateTime>[] { File.SetCreationTime, File.SetLastWriteTime }) set(exe, DateTime.Now.AddDays(-2));
            Age("temp");
            // Fica esperando uma resposta que nunca vem.
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "/c set /p x=") { UseShellExecute = false, RedirectStandardInput = true, CreateNoWindow = true })!;
            try
            {
                Thread.Sleep(1500);
                Assert.That(p.HasExited, Is.False);
                Cleaner.Clean(Temp(), null, CancellationToken.None);
                Assert.That(File.Exists(note));
            }
            finally { p.Kill(); p.WaitForExit(); }
        }

        [Test]
        public void Pasta_guardada_pelo_reparo_sai_inteira()
        {
            var file = _s.File(@"SoftwareDistribution.cmo-20261222\Download\x\pacote.cab");
            var dir = Path.Combine(_s.Root, "SoftwareDistribution.cmo-20261222");
            var t = new CleanTarget { Id = "t", Name = "t", MinAge = TimeSpan.Zero, Roots = () => new[] { new CleanRoot(dir, removeSelf: true) } };
            Cleaner.Clean(t, null, CancellationToken.None);
            Assert.That(File.Exists(file), Is.False);
            Assert.That(Directory.Exists(dir), Is.False);
        }

        [Test]
        public void Travas_recusam_pastas_importantes()
        {
            var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            foreach (var bad in new[]
                     {
                         "", @"C:\", @"C:\Users", win, Path.Combine(win, "System32"), Path.Combine(win, "WinSxS"), profile, Path.Combine(profile, "AppData"),
                         Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                         Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                         Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"D:\Fotos", "relativa", win + @"\Temp\..\System32", win + @"\Temp\.."
                     })
                Assert.That(SafePath.CanEmpty(bad), Is.False, "deveria recusar: " + bad);
            foreach (var ok in new[] { win + @"\Temp", Path.GetTempPath(), @"D:\Temp", Path.Combine(profile, @"AppData\Local\Google\Chrome\User Data\Default\Cache") })
                Assert.That(SafePath.CanEmpty(ok), "deveria aceitar: " + ok);
        }

        [Test]
        public void Nenhum_alvo_do_catalogo_encosta_em_dados_pessoais()
        {
            var forbidden = new[] { "Login Data", "Cookies", "History", "Bookmarks", "Local Storage", "IndexedDB", "Sessions", "Documents", "Pictures", "Downloads", "Desktop", @"Spotify\Storage", "Content.Outlook", "User\\settings" };
            foreach (var t in CleanCatalog.Build())
                foreach (var r in t.Roots())
                    foreach (var f in forbidden)
                        Assert.That(r.Dir.IndexOf(f, StringComparison.OrdinalIgnoreCase), Is.LessThan(0), $"{t.Name}: {r.Dir}");
        }

        [Test]
        public void Alvos_tem_id_unico_e_texto()
        {
            var all = CleanCatalog.Build();
            Assert.That(all.Select(t => t.Id), Is.Unique);
            Assert.That(all.All(t => t.Name.Length > 0 && t.Note.Length > 0 && t.Group.Length > 0));
        }
    }

    [TestFixture]
    public class DuplicateTests
    {
        private Sandbox _s = null!;
        [SetUp] public void Setup() => _s = new Sandbox();
        [TearDown] public void End() => _s.Dispose();

        private List<DuplicateGroup> Find(long min = 1) => DuplicateFinder.Find(new[] { _s.Root }, min, null, CancellationToken.None).GetAwaiter().GetResult();

        [Test]
        public void Acha_por_conteudo_e_nao_por_nome()
        {
            _s.File(@"a\foto.jpg", 300_000, 100); _s.File(@"b\outra coisa.jpg", 300_000, 50); _s.File(@"c\foto.jpg", 300_000, 10, 99);
            var g = Find().Single();
            Assert.That(g.Files.Select(f => Path.GetFileName(f.Path)), Is.EqualTo(new[] { "foto.jpg", "outra coisa.jpg" }), "a mais antiga vem primeiro");
            Assert.That(g.Wasted, Is.EqualTo(300_000));
        }

        [Test]
        public void Diferenca_so_no_meio_nao_e_duplicado()
        {
            var a = _s.File("a.bin", 400_000);
            var b = _s.File("b.bin", 400_000);
            using (var f = new FileStream(b, FileMode.Open)) { f.Seek(200_000, SeekOrigin.Begin); f.WriteByte(255); }
            Assert.That(Find(), Is.Empty);
            File.Copy(a, a + ".copia");
            Assert.That(Find().Single().Files, Has.Count.EqualTo(2));
        }

        [Test]
        public void Respeita_tamanho_minimo_e_pula_pastas_de_projeto()
        {
            _s.File("p1", 50); _s.File("p2", 50);
            _s.File(@"node_modules\x\i.js", 5000); _s.File(@"node_modules\y\i.js", 5000);
            Assert.That(Find(1000), Is.Empty);
        }

        [Test]
        public void Pasta_dentro_de_outra_nao_conta_duas_vezes()
        {
            _s.File(@"a\1.bin", 5000);
            var g = DuplicateFinder.Find(new[] { _s.Root, Path.Combine(_s.Root, "a"), _s.Root + "\\" }, 1, null, CancellationToken.None).GetAwaiter().GetResult();
            Assert.That(g, Is.Empty);
        }

        [Test]
        public void Tamanhos_perto_do_limite_da_amostra()
        {
            foreach (var size in new[] { 65535, 65536, 65537, 131071, 131072, 131073 }) { _s.File($"x{size}.a", size); _s.File($"x{size}.b", size); }
            Assert.That(Find().Count, Is.EqualTo(6));
            Assert.That(Find().All(g => g.Files.Count == 2));
        }
    }

    [TestFixture]
    public class DiskScannerTests
    {
        [Test]
        public void Soma_pastas_e_lista_grandes()
        {
            using var s = new Sandbox();
            s.File(@"um\a.bin", 1000); s.File(@"um\dois\tres\quatro\cinco\seis\sete\b.bin", 2000); s.File("raiz.txt", 10);
            var r = DiskScanner.Scan(s.Root, null, CancellationToken.None).GetAwaiter().GetResult();
            Assert.That(r.Bytes, Is.EqualTo(3010));
            Assert.That(r.Files, Is.EqualTo(3));
            Assert.That(r.Tree.Bytes, Is.EqualTo(3010));
            Assert.That(r.Tree.Children.Single().Name, Is.EqualTo("um"));
            Assert.That(r.Tree.Children.Single().Bytes, Is.EqualTo(3000));
            Assert.That(r.ByArea.Values.Sum(), Is.EqualTo(3010));
        }

        [TestCase(@"C:\Windows\System32\a.dll", true)]
        [TestCase(@"C:\pagefile.sys", true)]
        [TestCase(@"C:\Users\ana\Videos\filme.mkv", false)]
        [TestCase(@"D:\$RECYCLE.BIN\x.iso", true)]
        public void Reconhece_arquivos_do_sistema(string p, bool system) => Assert.That(DiskScanner.IsSystemFile(p), Is.EqualTo(system));

        [TestCase(@"D:\SteamLibrary\steamapps\common\jogo\data.pak", true)]
        [TestCase(@"C:\Program Files\App\big.bin", true)]
        [TestCase(@"C:\Users\ana\Downloads\ubuntu.iso", false)]
        public void Reconhece_arquivos_de_programas(string p, bool program) => Assert.That(DiskScanner.IsProgramFile(p), Is.EqualTo(program));

        [Test]
        public void Blocos_do_mapa_somam_o_total()
        {
            var slices = new List<Controls.BlockSlice> { new("a", "", 0.0001, "x"), new("b", "", 70, "x"), new("c", "", 0, "x"), new("d", "", 30, "x", true) };
            var cells = Controls.BlockMap.Assign(slices, 366);
            Assert.That(cells, Has.Length.EqualTo(366));
            Assert.That(cells.Count(c => c == 0), Is.EqualTo(1), "fatia mínima ganha um bloco");
            Assert.That(cells.Count(c => c == 2), Is.EqualTo(0), "fatia zero não aparece");
        }
    }
}
