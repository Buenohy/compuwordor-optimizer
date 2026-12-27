using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    [TestFixture]
    public class DriverTests
    {
        private static string Page(string name) { using var r = new StreamReader(typeof(DriverTests).Assembly.GetManifestResourceStream(name)!); return r.ReadToEnd(); }
        private static Version V(string s) => DriverVersion.Parse(s)!;
        private static DateTime D(string s) => DateTime.ParseExact(s, "yyyy-MM-dd", null);

        // ---------- versões ----------

        [Test]
        public void Le_versoes_de_dois_a_quatro_numeros()
        {
            Assert.That(V("2.1.5.15"), Is.EqualTo(new Version(2, 1, 5, 15)));
            Assert.That(V("10.1.45"), Is.EqualTo(V("10.1.45.0")));
            foreach (var bad in new[] { null, "", "n/a", "7", "1.2.3.4.5", "1.2b", "1..2" }) Assert.That(DriverVersion.Parse(bad), Is.Null, bad);
        }

        [TestCase("Intel Net Driver Update (2.1.5.15)", "2.1.5.15")]
        [TestCase("Intel - net - 24.10.0.4", "24.10.0.4")]
        [TestCase("NVIDIA - Display - 3/23/2018 12:00:00 AM - 23.21.13.9135", "23.21.13.9135")]
        [TestCase("Intel - Other hardware - Intel(R) Management Engine Interface", "")]
        public void Acha_a_versao_no_titulo(string title, string version) => Assert.That(DriverVersion.FromTitle(title), Is.EqualTo(version));

        [Test]
        public void So_e_mais_novo_com_numero_maior_e_data_que_nao_volta()
        {
            Assert.That(DriverVersion.IsNewer(V("2.1.5.15"), D("2026-07-22"), V("2.1.4.3"), D("2024-03-14")));
            Assert.That(DriverVersion.IsNewer(V("2.1.4.3"), D("2024-03-14"), V("2.1.4.3"), D("2024-03-14")), Is.False, "a mesma");
            Assert.That(DriverVersion.IsNewer(V("1168.1.1.1"), D("2020-01-01"), V("10.79.50.1003"), D("2025-10-02")), Is.False, "outra família, mais velha");
            Assert.That(DriverVersion.IsNewer(V("10.1.37.7"), D("1968-07-18"), V("10.1.36.7"), D("1968-07-18")), "a Intel usa 1968; vale só o número");
            Assert.That(DriverVersion.IsNewer(V("1.0"), null, null, null), "sem driver, qualquer um serve");
        }

        // ---------- páginas do catálogo ----------

        [Test]
        public void Le_a_pagina_de_busca()
        {
            var rows = CatalogClient.Rows(Page("busca.html"));
            Assert.That(rows.Count, Is.EqualTo(4));
            Assert.That(rows[0].Id, Is.EqualTo("fb91283a-9f24-4f9c-98ae-b905123a372c"));
            Assert.That((rows[0].Title, rows[0].VersionText, rows[0].Date, rows[0].Size), Is.EqualTo(("Intel Net Driver Update (2.1.5.15)", "2.1.5.15", (DateTime?)D("2026-07-21"), 388867L)));
            Assert.That(rows[0].Kind, Is.EqualTo("Drivers (Networking)"));
            Assert.That(rows[2].VersionText, Is.EqualTo("10.18.10.5069"), "a coluna traz n/a; a versão vem do título");
            Assert.That(CatalogClient.Rows("<html>We did not find any results</html>"), Is.Empty);
        }

        [Test]
        public void Le_os_detalhes_e_o_pacote()
        {
            var d = CatalogClient.ReadDetails(Page("detalhe.html"));
            Assert.That(d.Architecture, Is.EqualTo("AMD64"));
            Assert.That(d.Date, Is.EqualTo(D("2026-07-22")));
            Assert.That(d.Ids.Contains(@"PCI\VEN_8086&DEV_15F3&REV_03"), "sem diferenciar maiúsculas");
            Assert.That(d.Ids.Contains(@"nao\conta"), Is.False);
            var (url, sha) = CatalogClient.ReadPackage(Page("pacote.html"));
            Assert.That(url, Does.StartWith("https://catalog.s.download.windowsupdate.com/"));
            Assert.That(sha, Is.EqualTo("7abdc0ebcf2b7c9b3809d0336e265dabc038c020b6d4a40d43ed8de1d1bff70f"));
        }

        [Test]
        public void Recusa_pacote_de_outro_endereco_ou_sem_impressao_digital()
        {
            var page = Page("pacote.html");
            Assert.Throws<InvalidOperationException>(() => CatalogClient.ReadPackage(page.Replace("catalog.s.download.windowsupdate.com", "exemplo.com")));
            Assert.Throws<InvalidOperationException>(() => CatalogClient.ReadPackage(page.Replace("catalog.s.download.windowsupdate.com", "windowsupdate.com.exemplo.com")));
            Assert.Throws<InvalidOperationException>(() => CatalogClient.ReadPackage(page.Replace("er3A688rfJs4CdAzbiZdq8A4wCC21KQNQ+2N4dG/9w8=", "")));
            Assert.Throws<InvalidOperationException>(() => CatalogClient.ReadPackage(""));
        }

        [Test]
        public void Sabe_para_qual_Windows_o_driver_foi_publicado()
        {
            const string w25 = "Windows 11 Client, version 25H2 and later, Servicing Drivers", vb = "Windows 10, Vibranium and later, Servicing Drivers", w10 = "Windows 10 and later drivers", seven = "Windows 7, Windows 8, Windows 8.1 Drivers";
            Assert.That((CatalogClient.Fits(w25, 26200), CatalogClient.Fits(w25, 28000), CatalogClient.Fits(w25, 26100)), Is.EqualTo((true, true, false)));
            Assert.That((CatalogClient.Fits(vb, 19045), CatalogClient.Fits(vb, 26200), CatalogClient.Fits(vb, 17763)), Is.EqualTo((true, true, false)));
            Assert.That((CatalogClient.Fits(w10, 10240), CatalogClient.Fits(w10, 7601)), Is.EqualTo((true, false)));
            Assert.That((CatalogClient.Fits(seven, 7601), CatalogClient.Fits(seven, 9600), CatalogClient.Fits(seven, 26200)), Is.EqualTo((true, true, false)));
            Assert.That(CatalogClient.Fits("Windows Server 2019 and later, Servicing Drivers", 26200), Is.False);
            Assert.That(CatalogClient.Fits("Windows 10 S, Vibranium and later, Servicing Drivers", 26200), Is.False, "o modo S não vale para os outros");
        }

        // ---------- comparação ----------

        private const string Generic = @"PCI\VEN_8086&DEV_15F3", Exact = @"PCI\VEN_8086&DEV_15F3&SUBSYS_87D21043", Win = "Windows 11 Client, version 24H2 and later, Servicing Drivers";

        private sealed class FakeCatalog : CatalogClient
        {
            public readonly Dictionary<string, List<CatalogRow>> Results = new(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, CatalogDetails> Pages = new();
            public int Searches, Looks;
            public bool Offline;
            public override Task<List<CatalogRow>> Search(string id, CancellationToken ct)
            {
                Interlocked.Increment(ref Searches);
                if (Offline) return Task.FromException<List<CatalogRow>>(new System.Net.Http.HttpRequestException("sem rede"));
                return Task.FromResult(Results.TryGetValue(id, out var r) ? r : new List<CatalogRow>());
            }
            public override Task<CatalogDetails> Details(string id, CancellationToken ct) { Looks++; return Task.FromResult(Pages[id]); }
            public void Add(string query, string id, string version, string date, string[] ids, string products = Win, string? arch = null)
            {
                if (!Results.TryGetValue(query, out var l)) Results[query] = l = new List<CatalogRow>();
                l.Add(new CatalogRow { Id = id, Title = "Driver " + version, Products = products, Kind = "Drivers (Networking)", VersionText = version, Date = D(date), Size = 100 });
                Pages[id] = new CatalogDetails { Architecture = arch ?? DriverCheck.Architecture, Date = D(date), Ids = new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase) };
            }
        }

        private static DriverDevice Card(string version = "2.1.4.3", string date = "2024-03-14", string? match = null) => new()
        {
            Id = "rede", Name = "Placa de rede", Class = "Net", Provider = "Intel", Inf = "oem7.inf", VersionText = version, Date = D(date), Match = (match ?? Generic).ToLowerInvariant(),
            Ids = new[] { Exact + "&REV_03", Exact, Generic + "&REV_03", Generic }
        };

        private static (DriverState State, DriverOffer? Offer) Compare(FakeCatalog c, DriverDevice d, int build = 26200) => c.Compare(d, build, DriverCheck.Architecture, CancellationToken.None).GetAwaiter().GetResult();

        [Test]
        public void Acha_a_versao_mais_nova_que_serve_neste_dispositivo()
        {
            var c = new FakeCatalog();
            c.Add(Generic, "a", "2.1.9.0", "2026-09-01", new[] { @"PCI\VEN_8086&DEV_15F3&SUBSYS_11112222" }); // de outro fabricante de PC
            c.Add(Generic, "b", "2.1.7.0", "2026-08-01", new[] { Generic }, arch: "ARM64");
            c.Add(Generic, "c", "2.1.6.0", "2026-07-25", new[] { Generic }, "Windows 11 Client, version 26H1 and later, Servicing Drivers"); // Windows mais novo que este
            c.Add(Generic, "d", "2.1.5.15", "2026-07-22", new[] { Generic + "&REV_03" });
            c.Add(Generic, "e", "2.1.5.12", "2026-03-24", new[] { Generic });
            var (state, offer) = Compare(c, Card());
            Assert.That((state, offer?.CatalogId, offer?.VersionText), Is.EqualTo((DriverState.Outdated, "d", "2.1.5.15")));
        }

        [Test]
        public void Nao_oferece_driver_com_identificador_mais_generico()
        {
            // O driver atual foi escolhido pelo modelo exato; o Windows recusaria um genérico, mesmo mais novo.
            var c = new FakeCatalog();
            c.Add(Exact, "a", "2.1.4.3", "2024-03-14", new[] { Exact });
            c.Add(Exact, "b", "2.1.5.15", "2026-07-22", new[] { Generic });
            Assert.That(Compare(c, Card(match: Exact)).State, Is.EqualTo(DriverState.Current));
            c.Add(Exact, "c", "2.1.5.1", "2026-05-01", new[] { Exact });
            Assert.That(Compare(c, Card(match: Exact)).Offer?.CatalogId, Is.EqualTo("c"));
        }

        [Test]
        public void Diz_quando_esta_em_dia_e_quando_o_catalogo_nao_conhece()
        {
            var c = new FakeCatalog();
            Assert.That(Compare(c, Card()).State, Is.EqualTo(DriverState.Unlisted));
            c.Add(Generic, "a", "2.1.4.3", "2024-03-14", new[] { Generic });
            Assert.That(Compare(c, Card()).State, Is.EqualTo(DriverState.Current));
            Assert.That(c.Looks, Is.Zero, "nada mais novo: não precisa abrir os detalhes");
        }

        [Test]
        public void Sem_driver_procura_pelo_fabricante_e_peca()
        {
            var c = new FakeCatalog();
            c.Add(Generic, "a", "2.1.5.15", "2026-07-22", new[] { Generic });
            var d = new DriverDevice { Id = "x", Name = "Controlador Ethernet", Problem = 28, Ids = Card().Ids };
            Assert.That(Compare(c, d).Offer?.CatalogId, Is.EqualTo("a"));
        }

        [Test]
        public void Escolhe_o_que_procurar()
        {
            string Q(DriverDevice d) { var (e, b) = CatalogClient.Queries(d); return string.Join(" ", e) + " | " + b; }
            Assert.That(Q(Card()), Is.EqualTo($"{Exact} {Generic.ToLowerInvariant()} | "));
            Assert.That(Q(new DriverDevice { Match = @"usb\vid_8087&pid_0029&rev_0001", Ids = new[] { @"USB\VID_8087&PID_0029&REV_0001", @"USB\VID_8087&PID_0029" } }), Is.EqualTo(@"usb\vid_8087&pid_0029&rev_0001 | USB\VID_8087&PID_0029"));
            Assert.That(Q(new DriverDevice { Match = "x", Ids = new[] { @"HDAUDIO\FUNC_01&VEN_10EC&DEV_0897&SUBSYS_10438797&REV_1004", @"HDAUDIO\FUNC_01&VEN_10EC&DEV_0897&SUBSYS_10438797" } }), Is.EqualTo(@"HDAUDIO\FUNC_01&VEN_10EC&DEV_0897&SUBSYS_10438797 x | HDAUDIO\FUNC_01&VEN_10EC&DEV_0897"));
            Assert.That(Q(new DriverDevice { Problem = 28, Ids = new[] { @"ACPI\VEN_ABCD&DEV_0001" } }), Is.EqualTo(@" | ACPI\VEN_ABCD&DEV_0001"));
        }

        // ---------- leitura do PC ----------

        [Test]
        public void Le_o_driver_de_um_dispositivo_no_Registro()
        {
            var r = new MemoryRegistry();
            const string id = @"PCI\VEN_8086&DEV_15F3\3&1", key = @"SYSTEM\CurrentControlSet\Enum\" + id, cls = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}\0001";
            r.Set(Hive.LocalMachine, key, "DeviceDesc", RegValue.S("@oem7.inf,%e15f3nc.devicedesc%;Intel(R) Ethernet Controller I225-V"));
            r.Set(Hive.LocalMachine, key, "Class", RegValue.S("Net"));
            r.Set(Hive.LocalMachine, key, "Driver", RegValue.S(@"{4d36e972-e325-11ce-bfc1-08002be10318}\0001"));
            r.Set(Hive.LocalMachine, key, "HardwareID", new RegValue(Microsoft.Win32.RegistryValueKind.MultiString, new[] { Exact, Generic }));
            r.Set(Hive.LocalMachine, key, "CompatibleIDs", new RegValue(Microsoft.Win32.RegistryValueKind.MultiString, new[] { Generic, @"PCI\CC_0200" }));
            r.Set(Hive.LocalMachine, cls, "DriverVersion", RegValue.S("2.1.4.3"));
            r.Set(Hive.LocalMachine, cls, "DriverDate", RegValue.S("3-14-2024"));
            r.Set(Hive.LocalMachine, cls, "ProviderName", RegValue.S("Intel"));
            r.Set(Hive.LocalMachine, cls, "InfPath", RegValue.S("oem7.inf"));
            r.Set(Hive.LocalMachine, cls, "MatchingDeviceId", RegValue.S(Generic.ToLowerInvariant()));
            var d = DriverReader.Read(r, id, 0)!;
            Assert.That((d.Name, d.Class, d.Provider, d.VersionText, d.Date, d.Match), Is.EqualTo(("Intel(R) Ethernet Controller I225-V", "Net", "Intel", "2.1.4.3", (DateTime?)D("2024-03-14"), Generic.ToLowerInvariant())));
            Assert.That(d.Ids, Is.EqualTo(new[] { Exact, Generic, @"PCI\CC_0200" }));
            Assert.That(DriverReader.Read(r, @"STORAGE\Volume\1", 0), Is.Null, "volume não tem driver");
            Assert.That(DriverReader.Read(r, @"PCI\DESCONHECIDO\1", 28), Is.Not.Null, "sem driver entra na lista");
            Assert.That(DriverReader.Date(BitConverter.GetBytes(D("2023-06-08").ToFileTimeUtc()), "1-1-2000"), Is.EqualTo(D("2023-06-08")), "a data em binário vale mais que o texto");
        }

        [Test]
        public void Junta_dispositivos_do_mesmo_driver_e_separa_os_sem_driver()
        {
            DriverDevice N(string name, string cls, int problem = 0, string inf = "oem2.inf") => new() { Id = name, Name = name, Class = cls, Inf = problem == 28 ? "" : inf, VersionText = "10.1", Provider = "Intel", Problem = problem };
            var packs = DriverReader.Group(new[] { N("SMBus", "System"), N("Áudio HDMI", "MEDIA"), N("PCI A", "", 28), N("PCI B", "", 28), N("Tecla", "Keyboard", 22, "k.inf") });
            Assert.That(packs.Count, Is.EqualTo(4));
            Assert.That((packs[0].Title, packs[0].Others), Is.EqualTo(("Áudio HDMI", 1)), "o tipo mais importante dá o nome");
            Assert.That(packs.Count(p => p.Level == Level.Critical), Is.EqualTo(2), "desativado de propósito não é problema");
        }

        [Test]
        public void Video_basico_conta_como_falta_de_driver()
        {
            var d = new DriverDevice { Name = "Adaptador de Vídeo Básico da Microsoft", Class = "Display", Provider = "Microsoft", Inf = "display.inf", VersionText = "10.0.26100.1" };
            var p = DriverReader.Group(new[] { d })[0];
            Assert.That((p.Missing, p.Level), Is.EqualTo((true, Level.Critical)));
            Assert.That(p.ProblemText, Does.Contain("falta o driver da placa"));
        }

        // ---------- busca completa ----------

        private static WindowsDriver Wu(string id, string title) => new() { HardwareId = id, Date = D("2026-10-01"), Item = new UpdateItem { Title = title, IsDriver = true, Size = 5, Raw = new object() } };

        private static DriverCheck Check(FakeCatalog c, List<WindowsDriver>? windows, string? file, params DriverDevice[] devices) => new(new MemoryRegistry(), 26200, file)
        {
            ReadDevices = () => devices.ToList(), NewCatalog = () => c, MakePoint = _ => Task.FromResult<string?>(null),
            AskWindows = () => windows != null ? Task.FromResult(windows) : Task.FromException<List<WindowsDriver>>(new InvalidOperationException("sem resposta"))
        };

        [Test]
        public void Junta_catalogo_e_Windows_Update()
        {
            var c = new FakeCatalog();
            c.Add(Generic, "a", "2.1.5.15", "2026-07-22", new[] { Generic });
            var mouse = new DriverDevice { Id = "mouse", Name = "Mouse", Class = "Mouse", Provider = "Microsoft", Inf = "msmouse.inf", VersionText = "10.0.1.1", Ids = new[] { @"HID\VID_046D&PID_C52B" } };
            var disk = new DriverDevice { Id = "nvme", Name = "NVMe", Class = "SCSIAdapter", Provider = "Microsoft", Inf = "stornvme.inf", VersionText = "10.0.1.1", Ids = new[] { @"PCI\CC_010802" } };
            var check = Check(c, new List<WindowsDriver> { Wu(Generic, "Intel - Net - 2.1.5.12"), Wu(@"HID\VID_046D&PID_C52B", "Logitech - HIDClass - 1.10.80.0") }, null, Card(), mouse, disk);
            check.Search().GetAwaiter().GetResult();
            Assert.That(check.Packs.Count, Is.EqualTo(2), "o mouse usava o driver do Windows e entrou porque há o do fabricante");
            var card = check.Packs.Single(p => p.Title == "Placa de rede");
            Assert.That((card.State, card.Offer!.VersionText, card.Offer.FromUpdate), Is.EqualTo((DriverState.Outdated, "2.1.5.15", false)), "vale a versão maior");
            Assert.That(check.Packs.Single(p => p.Title == "Mouse").Offer!.FromUpdate);
            Assert.That((check.WindowsDevices, check.Outdated, check.Note), Is.EqualTo((1, 2, (string?)null)));
        }

        [Test]
        public void Na_mesma_versao_prefere_o_Windows_Update()
        {
            var c = new FakeCatalog();
            c.Add(Generic, "a", "2.1.5.15", "2026-07-22", new[] { Generic });
            var check = Check(c, new List<WindowsDriver> { Wu(Generic, "Intel - Net - 2.1.5.15") }, null, Card());
            check.Search().GetAwaiter().GetResult();
            Assert.That(check.Packs[0].Offer!.FromUpdate);
        }

        [Test]
        public void Diz_o_que_nao_respondeu()
        {
            var offline = Check(new FakeCatalog { Offline = true }, new List<WindowsDriver>(), null, Card());
            offline.Search().GetAwaiter().GetResult();
            Assert.That((offline.Packs[0].State, offline.Note), Is.EqualTo((DriverState.Current, "O catálogo da Microsoft não respondeu; a comparação usou só o Windows Update.")));

            var none = Check(new FakeCatalog { Offline = true }, null, null, Card());
            none.Search().GetAwaiter().GetResult();
            Assert.That((none.Packs[0].State, none.Checked), Is.EqualTo((DriverState.Waiting, (DateTime?)null)), "sem resposta nenhuma, não afirma nada");
            Assert.That(none.Note, Does.StartWith("Sem resposta da Microsoft"));

            var c = new FakeCatalog(); c.Add(Generic, "a", "2.1.4.3", "2024-03-14", new[] { Generic });
            var quiet = Check(c, null, null, Card());
            quiet.Search().GetAwaiter().GetResult();
            Assert.That((quiet.Packs[0].State, quiet.Note), Is.EqualTo((DriverState.Current, "O Windows Update não respondeu; a comparação usou só o catálogo da Microsoft.")));
        }

        [Test]
        public void Lembra_o_resultado_ate_o_driver_mudar()
        {
            var file = Path.Combine(Path.GetTempPath(), "cmo-drivers-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var c = new FakeCatalog(); c.Add(Generic, "a", "2.1.5.15", "2026-07-22", new[] { Generic });
                var lost = new DriverDevice { Id = "x", Name = "Sem driver", Problem = 28, Ids = new[] { @"PCI\VEN_1&DEV_2" } };
                Check(c, new List<WindowsDriver>(), file, Card(), lost).Search().GetAwaiter().GetResult();

                var again = Check(new FakeCatalog(), null, file, Card(), lost);
                again.Load().GetAwaiter().GetResult();
                Assert.That((again.Outdated, again.Checked?.Date), Is.EqualTo((1, (DateTime?)DateTime.Today)));
                Assert.That(DriverCheck.LastResult(file)!.Value.Outdated, Is.EqualTo(1), "o sem driver conta à parte");

                var updated = Check(new FakeCatalog(), null, file, Card("2.1.5.15", "2026-07-22"), lost);
                updated.Load().GetAwaiter().GetResult();
                Assert.That(updated.Packs.Single(p => p.Title == "Placa de rede").State, Is.EqualTo(DriverState.Waiting), "outra versão instalada: precisa comparar de novo");
                Assert.That((again.Waiting, updated.Waiting), Is.EqualTo((0, 1)));
            }
            finally { File.Delete(file); }
        }

        [Test]
        public void Traduz_as_respostas_do_pnputil()
        {
            Assert.That((DriverCheck.Outcome(0).Ok, DriverCheck.Outcome(0).Reboot), Is.EqualTo((true, false)));
            Assert.That((DriverCheck.Outcome(3010).Ok, DriverCheck.Outcome(3010).Reboot), Is.EqualTo((true, true)));
            Assert.That(DriverCheck.Outcome(259).Ok, Is.False);
            Assert.That(DriverCheck.Outcome(259).Message, Does.Contain("manteve o driver atual"));
            Assert.That(DriverCheck.Outcome(-536870353).Message, Does.Contain("0xE000022F"));
        }

        // ---------- atualização ----------

        private static (DriverCheck Check, DriverPack Pack) Found(List<DriverDevice> pc, Func<InstallResult> install)
        {
            var c = new FakeCatalog(); c.Add(Generic, "a", "2.1.5.15", "2026-07-22", new[] { Generic });
            var check = Check(c, new List<WindowsDriver>(), null);
            check.ReadDevices = () => pc.ToList();
            check.Pause = 1;
            check.InstallPackage = (_, _, ct) => { ct.ThrowIfCancellationRequested(); return Task.FromResult(install()); };
            check.Search().GetAwaiter().GetResult();
            return (check, check.Packs.Single());
        }

        private static InstallResult Go(DriverCheck c, DriverPack p, CancellationToken ct = default) => c.Update(p, (_, _) => { }, ct).GetAwaiter().GetResult();

        [Test]
        public void Atualizado_so_quando_o_dispositivo_trocou_mesmo_de_driver()
        {
            var pc = new List<DriverDevice> { Card() };
            var (check, pack) = Found(pc, () => { pc[0] = Card("2.1.5.15", "2026-07-22"); return DriverCheck.Outcome(0); });
            Assert.That(Go(check, pack).Ok);
            Assert.That((check.Packs[0].State, check.Packs[0].Result, check.Packs[0].Main.VersionText, check.Outdated), Is.EqualTo((DriverState.Updated, "Atualizado.", "2.1.5.15", 0)));

            pc = new List<DriverDevice> { Card() };
            (check, pack) = Found(pc, () => DriverCheck.Outcome(0));
            var r = Go(check, pack);
            Assert.That((r.Ok, r.Message), Is.EqualTo((false, "O Windows guardou o driver novo, mas manteve o atual neste dispositivo.")), "código de sucesso, mas nada mudou");
            Assert.That((check.Packs[0].State, check.Packs[0].Result, check.Outdated), Is.EqualTo((DriverState.Outdated, r.Message, 1)));

            pc = new List<DriverDevice> { Card() };
            (check, pack) = Found(pc, () => DriverCheck.Outcome(3010));
            Assert.That((Go(check, pack).Reboot, check.Packs[0].State, check.Packs[0].Result), Is.EqualTo((true, DriverState.Updated, "Atualizado. Reinicie o PC para concluir.")), "a troca só aparece depois de reiniciar");
        }

        [Test]
        public void Um_ponto_de_restauracao_por_sessao()
        {
            var check = Check(new FakeCatalog(), null, null);
            int points = 0; string? answer = "A Restauração do Sistema está desligada.";
            check.MakePoint = _ => { points++; return Task.FromResult<string?>(answer); };
            Assert.That(check.Point().Result, Is.EqualTo(answer), "a página pergunta se segue sem ele");
            answer = null;
            Assert.That((check.Point().Result, check.Point().Result, points), Is.EqualTo(((string?)null, (string?)null, 2)));
        }

        [Test]
        public void Interromper_nao_vira_erro_na_linha()
        {
            var (check, pack) = Found(new List<DriverDevice> { Card() }, () => DriverCheck.Outcome(0));
            var r = Go(check, pack, new CancellationToken(true));
            Assert.That((r.Ok, r.Stopped, check.Packs[0].Result, check.Packs[0].State, check.Phase), Is.EqualTo((false, true, "", DriverState.Outdated, DriverPhase.Idle)));
        }

        // ---------- pacote ----------

        /// <summary>Um .cab sem compressão, montado à mão.</summary>
        private static byte[] Cab(params (string Name, byte[] Data)[] files)
        {
            var m = new MemoryStream(); var w = new BinaryWriter(m);
            int names = files.Sum(f => 16 + System.Text.Encoding.ASCII.GetByteCount(f.Name) + 1), size = files.Sum(f => f.Data.Length), data = 36 + 8 + names;
            w.Write(new[] { 'M', 'S', 'C', 'F' }); w.Write(0); w.Write(data + 8 + size); w.Write(0); w.Write(44); w.Write(0); w.Write((byte)3); w.Write((byte)1); w.Write((short)1); w.Write((short)files.Length); w.Write((short)0); w.Write((short)1); w.Write((short)0);
            w.Write(data); w.Write((short)1); w.Write((short)0);
            int at = 0;
            foreach (var f in files) { w.Write(f.Data.Length); w.Write(at); w.Write((short)0); w.Write((short)0x5A21); w.Write((short)0); w.Write((short)0x20); w.Write(System.Text.Encoding.ASCII.GetBytes(f.Name + "\0")); at += f.Data.Length; }
            w.Write(0); w.Write((short)size); w.Write((short)size);
            foreach (var f in files) w.Write(f.Data);
            w.Flush();
            return m.ToArray();
        }

        [Test]
        public void Abre_o_pacote_com_subpastas_e_recusa_nome_que_sai_da_pasta()
        {
            using var box = new Sandbox();
            byte[] B(string s) => System.Text.Encoding.UTF8.GetBytes(s);
            string cab = Path.Combine(box.Root, "driver.cab"), open = Path.Combine(box.Root, "aberto");
            Directory.CreateDirectory(open);
            File.WriteAllBytes(cab, Cab(("placa.inf", B("[Version]")), (@"x64\placa.sys", B("driver"))));
            Assert.That(Cabinet.Extract(cab, open), Is.EqualTo(2));
            Assert.That((File.ReadAllText(Path.Combine(open, "placa.inf")), File.ReadAllText(Path.Combine(open, "x64", "placa.sys"))), Is.EqualTo(("[Version]", "driver")));

            File.WriteAllBytes(cab, Cab((@"..\fora.txt", B("x"))));
            Assert.That(Assert.Throws<InvalidDataException>(() => Cabinet.Extract(cab, open))!.Message, Does.Contain("recusado"));
            Assert.That(File.Exists(Path.Combine(box.Root, "fora.txt")), Is.False);

            File.WriteAllText(cab, "isto não é um pacote");
            Assert.Throws<InvalidDataException>(() => Cabinet.Extract(cab, open));

            File.WriteAllBytes(cab, Cab(("a.inf", B("x"))));
            Assert.Throws<OperationCanceledException>(() => Cabinet.Extract(cab, open, new CancellationToken(true)));
        }

        [Test]
        public void Busca_na_internet_usa_o_nome_ou_o_identificador()
        {
            Assert.That(Uri.UnescapeDataString(Views.DriversPage.WebSearch(new DriverDevice { Name = "VirtualBox Host-Only Ethernet Adapter", Provider = "Oracle" })), Does.EndWith("q=driver Oracle VirtualBox Host-Only Ethernet Adapter"));
            Assert.That(Uri.UnescapeDataString(Views.DriversPage.WebSearch(new DriverDevice { Name = "Controlador PCI", Problem = 28, Ids = Card().Ids })), Does.EndWith("q=driver VEN_8086&DEV_15F3"));
        }

        /// <summary>Consulta de verdade ao catálogo da Microsoft. Só roda quando pedido: CMO_PC aponta para a lista de dispositivos.</summary>
        [Test, Explicit("usa a internet")]
        public void Ao_vivo_no_catalogo()
        {
            var devices = Json.Load<List<DriverDevice>>(Environment.GetEnvironmentVariable("CMO_PC")!)!;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var check = new DriverCheck(new MemoryRegistry(), int.TryParse(Environment.GetEnvironmentVariable("CMO_COMPILACAO"), out var build) ? build : 26200, null) { ReadDevices = () => devices, AskWindows = () => Task.FromException<List<WindowsDriver>>(new InvalidOperationException("sem Windows Update aqui")) };
            check.Search().Wait();
            Console.WriteLine($"{clock.Elapsed.TotalSeconds:0.0} s; {check.Summary()}; nota: {check.Note}; do Windows: {check.WindowsDevices}");
            foreach (var p in check.Packs) Console.WriteLine($"{p.State,-9} {p.Title} [{p.Kind.Name}] +{p.Others}: {p.Main.VersionText} de {p.Main.Date:dd/MM/yyyy} -> {p.Offer?.VersionText} de {p.Offer?.Date:dd/MM/yyyy} {p.Offer?.Title} ({p.Offer?.Size}) {p.ProblemText}");
        }
    }
}
