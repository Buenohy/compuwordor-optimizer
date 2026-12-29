using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    /// <summary>Ajustes por app, apps que vieram com o Windows, DNS, caminho da conexão e o registro exportado.</summary>
    [TestFixture]
    public class TunerTests
    {
        // ---------- arquivos da Steam ----------

        private const string Config = "\"UserLocalConfigStore\"\n{\n\t\"friends\"\n\t{\n\t\t\"nome\"\t\t\"O \\\"tal\\\" {x}\"\n\t}\n\t// comentário\n\t\"system\"\n\t{\n\t\t\"EnableGameOverlay\"\t\t\"1\"\n\t}\n}\n";

        [Test]
        public void Arquivo_da_Steam_e_lido_com_aspas_escapadas_e_comentarios()
        {
            var v = Vdf.Parse(Config);
            Assert.That(v.At("UserLocalConfigStore", "friends", "nome")!.Value, Is.EqualTo("O \"tal\" {x}"));
            Assert.That(v.At("userlocalconfigstore", "SYSTEM", "enablegameoverlay")!.Value, Is.EqualTo("1"), "a Steam não liga para maiúsculas");
            Assert.That(v.At("UserLocalConfigStore", "nada", "x"), Is.Null);
            foreach (var bad in new[] { "\"a\"\n{", "\"a\"\n{\n}\n}", "\"sem fim" }) Assert.Throws<FormatException>(() => Vdf.Parse(bad), bad);
        }

        [Test]
        public void Trocar_um_valor_da_Steam_nao_mexe_no_resto_e_cria_o_que_falta()
        {
            Assert.That(Vdf.Put(Config, "0", "UserLocalConfigStore", "system", "EnableGameOverlay"), Is.EqualTo(Config.Replace("\"EnableGameOverlay\"\t\t\"1\"", "\"EnableGameOverlay\"\t\t\"0\"")));
            var made = Vdf.Put(Config, "0", "UserLocalConfigStore", "News", "NotifyAvailableGames");
            Assert.That(Vdf.Parse(made).At("UserLocalConfigStore", "News", "NotifyAvailableGames")!.Value, Is.EqualTo("0"));
            Assert.That(Vdf.Parse(made).At("UserLocalConfigStore", "friends", "nome")!.Value, Is.EqualTo("O \"tal\" {x}"));
            var inside = Vdf.Put(Config, "9", "UserLocalConfigStore", "system", "Outra");
            Assert.That(Vdf.Parse(inside).At("UserLocalConfigStore", "system")!.Items.Count, Is.EqualTo(2));
            Assert.Throws<FormatException>(() => Vdf.Put("\"Outro\" { }", "1", "UserLocalConfigStore", "x"));
        }

        // ---------- opções em arquivos ----------

        [TestCase("{\n  \"A\": 1,\n  \"on\": true,\n  \"B\": {\"on\": false}\n}", "true", "{\n  \"A\": 1,\n  \"on\": false,\n  \"B\": {\"on\": false}\n}")]
        [TestCase("{\"B\":{\"on\":true},\"on\":true}", "true", "{\"B\":{\"on\":true},\"on\":false}")]
        [TestCase("{\"texto\":\"on\",\"x\":\"\\\"on\\\": true\",\"on\" : true }", "true", "{\"texto\":\"on\",\"x\":\"\\\"on\\\": true\",\"on\" : false }")]
        [TestCase("{\n  \"A\": 1\n}", null, "{\n  \"on\": false,\n  \"A\": 1\n}")]
        [TestCase("{}", null, "{\n  \"on\": false\n}")]
        public void Opcao_em_JSON_troca_so_o_valor(string text, string? before, string after)
        {
            var at = FileOption.JsonKey(text, "on");
            Assert.That(at is { } a ? text.Substring(a.Start, a.Length) : null, Is.EqualTo(before));
            var next = FileOption.PutJson(text, "on", "false");
            Assert.That(next, Is.EqualTo(after));
            // Desfazer devolve o texto com o mesmo significado: a opção some se não existia.
            var back = FileOption.PutJson(next, "on", before);
            if (before != null) Assert.That(back, Is.EqualTo(text));
            else Assert.That(FileOption.JsonKey(back, "on"), Is.Null);
            Assert.DoesNotThrow(() => System.Runtime.Serialization.Json.JsonReaderWriterFactory.CreateJsonReader(Encoding.UTF8.GetBytes(back), System.Xml.XmlDictionaryReaderQuotas.Max).ReadOuterXml());
        }

        [Test]
        public void Tirar_a_opcao_do_JSON_nao_deixa_virgula_sobrando()
        {
            foreach (var (from, to) in new[] { ("{\"on\":true,\"A\":1}", "{\"A\":1}"), ("{\"A\":1,\"on\":true}", "{\"A\":1}"), ("{\"A\":1,\n  \"on\": false,\n  \"B\":2}", "{\"A\":1,\n  \"B\":2}"), ("{ \"on\" : true }", "{}"), ("{\"x\":\"on\",\"on\":true}", "{\"x\":\"on\"}") })
                Assert.That(FileOption.PutJson(from, "on", null).Replace("\n", "").Replace(" ", ""), Is.EqualTo(to.Replace("\n", "").Replace(" ", "")), from);
        }

        [Test]
        public void Preferencias_do_Spotify_por_linha()
        {
            const string file = "app.player.volume=100\r\nui.hardware_acceleration=true\r\nautologin.username=\"x\"\r\n";
            Assert.That(FileOption.PutPrefs(file, "ui.hardware_acceleration", "false"), Is.EqualTo(file.Replace("=true", "=false")));
            Assert.That(FileOption.PutPrefs("a=1\n", "ui.hardware_acceleration", "false"), Is.EqualTo("a=1\nui.hardware_acceleration=false\n"));
            Assert.That(FileOption.PutPrefs("a=1", "b", "2"), Is.EqualTo("a=1\nb=2\n"));
            Assert.That(FileOption.PutPrefs("a=1\nb=2\nc=3\n", "b", null), Is.EqualTo("a=1\nc=3\n"));
        }

        [Test]
        public void Grava_guarda_uma_copia_e_mantem_a_marca_do_arquivo()
        {
            using var box = new Sandbox();
            var file = box.Text("settings.json", "\uFEFF{\"on\": true}");
            var t = FileOption.JsonTarget(file, "on");
            FileOption.Write(t, "false");
            Assert.That(FileOption.Read(t), Is.EqualTo("false"));
            Assert.That(File.ReadAllBytes(file).Take(3), Is.EqualTo(new byte[] { 0xEF, 0xBB, 0xBF }));
            Assert.That(File.ReadAllText(file + ".cmo-copia"), Is.EqualTo("{\"on\": true}"));
            FileOption.Write(t, "true");
            Assert.That(File.ReadAllText(file + ".cmo-copia"), Is.EqualTo("{\"on\": true}"), "a cópia é a de antes da primeira mudança");
            Assert.That(File.Exists(file + ".cmo-novo"), Is.False);
            var bad = box.File("binario.json", 50, 48, 0xC3);
            Assert.Throws<DecoderFallbackException>(() => FileOption.Write(FileOption.JsonTarget(bad, "on"), "false"), "arquivo que não é texto fica como está");
            Assert.Throws<FileNotFoundException>(() => FileOption.Write(FileOption.JsonTarget(box.Root + @"\nada.json", "on"), "false"));
        }

        // ---------- programas ----------

        private static (Sandbox Box, AppServices S, AppTuner Tuner) Pc()
        {
            var box = new Sandbox();
            var s = new AppServices(new MemoryRegistry(), null, new WindowsVersion { Build = 26200, Revision = 9300 });
            foreach (var t in s.Tweaks.All) t.After = null;
            return (box, s, new AppTuner(s, Path.Combine(box.Root, "Local"), Path.Combine(box.Root, "Roaming")));
        }

        [Test]
        public void Chrome_volta_ao_padrao_sem_deixar_politica_nenhuma()
        {
            const string policy = @"SOFTWARE\Policies\Google\Chrome";
            var (box, s, tuner) = Pc();
            using var _ = box;
            Assert.That(tuner.Read(false).FirstOrDefault(a => a.Id == "chrome")?.Tunes ?? new(), Is.Empty, "não está neste PC; no máximo sobrou o cache");
            s.Registry.Set(Hive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe", "", RegValue.S(box.File(@"Chrome\chrome.exe")));
            var chrome = tuner.Read(false).Single(a => a.Id == "chrome");
            var back = chrome.Tunes.Single(t => t.Title == "Continuar aberto depois de fechado");
            Assert.That((back.On, back.Recommended, back.NeedsAdmin), Is.EqualTo((true, false, true)));
            var before = chrome.ToDo.Count;
            tuner.Set(back, false);
            Assert.That(back.On, Is.False);
            Assert.That(s.Registry.GetInt(Hive.LocalMachine, policy, "BackgroundModeEnabled"), Is.EqualTo(0));
            Assert.That(chrome.ToDo.Count, Is.EqualTo(before - 1));
            var ahead = chrome.Tunes.Single(t => t.Title.StartsWith("Carregar páginas"));
            tuner.Set(ahead, false);
            Assert.That(s.Registry.GetInt(Hive.LocalMachine, policy, "NetworkPredictionOptions"), Is.EqualTo(2), "2 é o nunca do Chrome");
            tuner.Set(ahead, true);
            tuner.Set(back, true);
            Assert.That(s.Registry.KeyExists(Hive.LocalMachine, policy), Is.False, "sem políticas, some o aviso de navegador gerenciado");
            Assert.That(s.History.Records, Is.Empty);
            var saver = chrome.Tunes.Single(t => t.Title == "Economia de memória");
            Assert.That(saver.On, Is.False);
            tuner.Set(saver, true);
            Assert.That(saver.On, Is.True);
            s.History.UndoAll();
            Assert.That(s.Registry.KeyExists(Hive.LocalMachine, policy), Is.False);
        }

        [Test]
        public void Discord_e_Steam_mudam_no_arquivo_deles_e_desfazem_pelo_historico()
        {
            var (box, s, tuner) = Pc();
            using var _ = box;
            box.File(@"Local\Discord\app-1.0.9200\Discord.exe");
            var settings = box.Text(@"Roaming\discord\settings.json", "{\n  \"BACKGROUND_COLOR\": \"#121214\",\n  \"IS_MAXIMIZED\": true\n}");
            var original = File.ReadAllText(settings);
            string home = Path.Combine(box.Root, "Steam");
            s.Registry.Set(Hive.CurrentUser, @"Software\Valve\Steam", "SteamPath", RegValue.S(home.Replace('\\', '/')));
            box.File(@"Steam\steam.exe");
            // 76561197960287930 é a conta 22202: as opções são da conta que entrou por último.
            box.Text(@"Steam\config\loginusers.vdf", "\"users\"\n{\n\t\"76561197960265729\"\n\t{\n\t\t\"MostRecent\"\t\t\"0\"\n\t\t\"Timestamp\"\t\t\"9\"\n\t}\n\t\"76561197960287930\"\n\t{\n\t\t\"MostRecent\"\t\t\"1\"\n\t}\n}\n");
            box.Text(@"Steam\userdata\1\config\localconfig.vdf", Config);
            var mine = box.Text(@"Steam\userdata\22202\config\localconfig.vdf", Config);

            var list = tuner.Read(false);
            var gpu = list.Single(a => a.Id == "discord").Tunes.Single(t => t.Title == "Usar a placa de vídeo");
            Assert.That((gpu.On, gpu.CloseFirst, gpu.Recommended), Is.EqualTo((true, true, (bool?)null)));
            tuner.Set(gpu, false);
            Assert.That(gpu.On, Is.False);
            Assert.That(File.ReadAllText(settings), Does.Contain("\"IS_MAXIMIZED\": true").And.Contain("\"enableHardwareAcceleration\": false"));

            var steam = list.Single(a => a.Id == "steam");
            var overlay = steam.Tunes.Single(t => t.Title.StartsWith("Painel"));
            var ads = steam.Tunes.Single(t => t.Title.StartsWith("Janela de ofertas"));
            Assert.That((overlay.On, ads.On, ads.Recommended), Is.EqualTo((true, true, false)));
            tuner.Set(ads, false);
            tuner.Set(overlay, false);
            Assert.That(Vdf.Parse(File.ReadAllText(mine)).At("UserLocalConfigStore", "News", "NotifyAvailableGames")!.Value, Is.EqualTo("0"));
            Assert.That(File.ReadAllText(Path.Combine(home, @"userdata\1\config\localconfig.vdf")), Is.EqualTo(Config), "a outra conta fica como estava");

            Assert.That(s.History.Records.Count, Is.EqualTo(3));
            Assert.That(s.History.UndoAll(), Is.Empty);
            Assert.That((gpu.On, overlay.On), Is.EqualTo((true, true)));
            Assert.That(FileOption.Read(FileOption.JsonTarget(settings, "enableHardwareAcceleration")), Is.Null, "a opção não existia e volta a não existir");
            Assert.That(File.ReadAllText(settings).Replace("\r", "").Replace("\n", "").Replace(" ", ""), Is.EqualTo(original.Replace("\n", "").Replace(" ", "")));
        }

        [Test]
        public void Abrir_com_o_Windows_usa_a_mesma_lista_da_pagina_Inicializacao()
        {
            var (box, s, tuner) = Pc();
            using var _ = box;
            box.File(@"Local\Discord\app-1.0.9200\Discord.exe");
            s.Registry.Set(Hive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", "Discord", RegValue.S("\"" + Path.Combine(box.Root, @"Local\Discord\Update.exe") + "\" --processStart Discord.exe"));
            var t = tuner.Read(false).Single(a => a.Id == "discord").Tunes.Single(x => x.Title == "Abrir junto com o Windows");
            Assert.That(t.On, Is.True);
            tuner.Set(t, false);
            Assert.That(t.On, Is.False);
            Assert.That(s.Startup.Apps().Single(a => a.Name.Has("Discord")).Enabled, Is.False);
        }

        // ---------- apps que vieram com o Windows ----------

        private static InstalledApp Store(string package, string name = "") => new() { IsStore = true, PackageFullName = package, Name = name };

        [Test]
        public void So_entram_os_apps_conhecidos_e_os_sugeridos_vem_primeiro()
        {
            var list = Debloat.Find(new[]
            {
                Store("Microsoft.WindowsStore_22_x64__8wekyb3d8bbwe"), Store("Microsoft.Windows.Photos_1_x64__8wekyb3d8bbwe"), Store("Microsoft.BingWeather_4_x64__8wekyb3d8bbwe"),
                Store("Microsoft.BingNews_4_x64__8wekyb3d8bbwe"), Store("king.com.CandyCrushSaga_1.2_x86__kgqvnymyfvs32", "Candy Crush Saga"), Store("Microsoft.PeopleExperienceHost_10_neutral_neutral_cw5n1h2txyewy"),
                Store("Microsoft.Copilot_1_x64__8wekyb3d8bbwe"), new() { Name = "Microsoft.BingNews_falso", PackageFullName = "" }
            });
            Assert.That(list.Select(a => (a.Title, a.Suggested)), Is.EqualTo(new[] { ("Candy Crush Saga", true), ("Notícias", true), ("Clima", false), ("Copilot", false) }));
        }

        [Test]
        public void Loja_seguranca_e_pecas_do_Windows_nunca_aparecem()
        {
            foreach (var p in new[] { "Microsoft.WindowsStore", "Microsoft.StorePurchaseApp", "Microsoft.DesktopAppInstaller", "Microsoft.SecHealthUI", "Microsoft.WindowsTerminal", "Microsoft.WindowsCalculator", "Microsoft.Paint", "Microsoft.WindowsNotepad", "Microsoft.ScreenSketch", "Microsoft.WindowsCamera",
                "Microsoft.VCLibs.140.00", "Microsoft.UI.Xaml.2.8", "Microsoft.NET.Native.Runtime.2.2", "Microsoft.WindowsAppRuntime.1.5", "Microsoft.XboxIdentityProvider", "Microsoft.Xbox.TCUI", "Microsoft.XboxGamingOverlay", "Microsoft.HEIFImageExtension", "Microsoft.WebMediaExtensions", "MicrosoftWindows.Client.CBS",
                "Microsoft.LanguageExperiencePackpt-BR", "NVIDIACorp.NVIDIAControlPanel", "RealtekSemiconductorCorp.RealtekAudioControl", "MicrosoftWindows.Client.WebExperience", "Microsoft.ZuneMusic", "Microsoft.MicrosoftEdge.Stable" })
                Assert.That(Debloat.Find(new[] { Store(p + "_1.0_x64__8wekyb3d8bbwe") }), Is.Empty, p);
            Assert.That(Debloat.Count, Is.GreaterThan(40));
        }

        [TestCase("Microsoft.Todos_2.114_x64__8wekyb3d8bbwe", "Microsoft.Todos_8wekyb3d8bbwe")] [TestCase("Clipchamp.Clipchamp_4.1_neutral_~_yxz26nhyzhsrt", "Clipchamp.Clipchamp_yxz26nhyzhsrt")]
        public void Nome_que_a_Loja_entende(string package, string family) => Assert.That(Debloat.Family(package), Is.EqualTo(family));

        // ---------- DNS ----------

        /// <summary>Um servidor DNS de mentira neste PC, com atraso e erros à escolha.</summary>
        private sealed class FakeDns : IDisposable
        {
            private readonly UdpClient _udp;
            public int Port { get; }
            public int Asked;
            public FakeDns(string ip, int port, int delay, Func<int, bool>? answers = null)
            {
                _udp = new UdpClient(new IPEndPoint(IPAddress.Parse(ip), port));
                Port = ((IPEndPoint)_udp.Client.LocalEndPoint).Port;
                new Thread(() =>
                {
                    try
                    {
                        while (true)
                        {
                            IPEndPoint? from = null;
                            var q = _udp.Receive(ref from);
                            int n = Interlocked.Increment(ref Asked);
                            if (answers != null && !answers(n)) continue;
                            Thread.Sleep(delay);
                            q[2] = 0x81; q[3] = 0x80;
                            _udp.Send(q, q.Length, from);
                        }
                    }
                    catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { }
                }) { IsBackground = true }.Start();
            }
            public void Dispose() => _udp.Close();
        }

        [Test]
        public async Task Comparacao_de_DNS_poe_o_mais_rapido_na_frente_e_o_mudo_no_fim()
        {
            using var slow = new FakeDns("127.0.0.1", 0, 45);
            using var fast = new FakeDns("127.0.0.2", slow.Port, 5);
            using var bad = new FakeDns("127.0.0.3", slow.Port, 1, n => n % 2 == 0);
            var list = new[] { new DnsPreset("Lento", "", "127.0.0.1"), new DnsPreset("Falho", "", "127.0.0.3"), new DnsPreset("Rápido", "", "127.0.0.2"), new DnsPreset("Mudo", "", "127.0.0.9") };
            int steps = 0;
            var mine = new AdapterInfo { Dns = { "127.0.0.1" } };
            var r = await DnsBench.Run(mine, _ => Interlocked.Increment(ref steps), CancellationToken.None, slow.Port, list);
            Assert.That(r.Select(x => x.Provider.Name).Take(2), Is.EqualTo(new[] { "Rápido", "Lento" }));
            Assert.That(r[0].Ms, Is.InRange(4, 40));
            Assert.That(r[1].Ms, Is.InRange(40, 90));
            Assert.That((r[1].Current, r[0].Current), Is.EqualTo((true, false)));
            Assert.That(r[0].Answered, Is.EqualTo(DnsBench.Sites.Length));
            Assert.That(r.Skip(2).All(x => !x.Reliable), "quem falha metade das vezes não vale pelo tempo");
            Assert.That(r.Single(x => x.Provider.Name == "Mudo").Asked, Is.EqualTo(3), "sem resposta, desiste logo");
            Assert.That(steps, Is.EqualTo(5));
            Assert.That(DnsBench.Best(r)!.Provider.Name, Is.EqualTo("Rápido"));
        }

        [Test]
        public void Diferenca_pequena_nao_vale_a_troca_de_DNS()
        {
            DnsResult R(string name, double? ms, bool now = false, int ok = 12) => new() { Provider = new DnsPreset(name, "", "1.2.3.4"), Ms = ms, Current = now, Asked = 12, Answered = ok };
            Assert.That(DnsBench.Best(new[] { R("A", 10), R("B", 13, true) })!.Provider.Name, Is.EqualTo("B"));
            Assert.That(DnsBench.Best(new[] { R("A", 10), R("B", 30, true) })!.Provider.Name, Is.EqualTo("A"));
            Assert.That(DnsBench.Best(new[] { R("A", 100), R("B", 118, true) })!.Provider.Name, Is.EqualTo("B"));
            Assert.That(DnsBench.Best(new[] { R("A", 5, false, 6), R("B", 30, true) })!.Provider.Name, Is.EqualTo("B"));
            Assert.That(DnsBench.Best(new[] { R("A", null, false, 0) }), Is.Null);
        }

        [Test]
        public void Pergunta_e_resposta_no_formato_do_DNS()
        {
            var q = DnsBench.Question(0x1234, "www.gov.br");
            Assert.That(BitConverter.ToString(q), Is.EqualTo("12-34-01-00-00-01-00-00-00-00-00-00-03-77-77-77-03-67-6F-76-02-62-72-00-00-01-00-01"));
            var a = (byte[])q.Clone(); a[2] = 0x81; a[3] = 0x80;
            Assert.That(DnsBench.IsAnswer(a, 0x1234));
            Assert.That(DnsBench.IsAnswer(a, 0x1235), Is.False, "resposta de outra pergunta");
            Assert.That(DnsBench.IsAnswer(q, 0x1234), Is.False, "é a própria pergunta de volta");
            a[3] = 0x83;
            Assert.That(DnsBench.IsAnswer(a, 0x1234), Is.False, "site não existe");
            Assert.That(DnsBench.IsAnswer(new byte[3], 0), Is.False);
        }

        // ---------- caminho da conexão ----------

        private static List<RouteHop> Route(double? router, double? dns, double? net, Level netLevel = Level.Ok, bool wifi = true, Level nic = Level.Ok) => new()
        {
            new() { Name = "Este PC" }, new() { Icon = wifi ? "wifi-high" : "network", Level = nic }, new() { Ms = router, Level = router == null ? Level.Info : Level.Ok },
            new() { Ms = dns, Level = dns > 120 ? Level.Attention : Level.Ok }, new() { Ms = net, Level = netLevel }
        };

        [Test]
        public void Frase_diz_de_quem_e_a_demora()
        {
            Assert.That(NetRoute.Verdict(Route(2, 10, 12)), Is.EqualTo("Nenhum trecho está atrasando a conexão."));
            Assert.That(NetRoute.Verdict(Route(40, 50, 60)), Does.Contain("Wi-Fi"));
            Assert.That(NetRoute.Verdict(Route(40, 50, 60, wifi: false)), Does.Contain("Troque o cabo"));
            Assert.That(NetRoute.Verdict(Route(2, 10, 150, Level.Attention)), Does.Contain("provedor"));
            Assert.That(NetRoute.Verdict(Route(2, 10, null, Level.Critical)), Does.StartWith("O roteador responde, mas a internet não"));
            Assert.That(NetRoute.Verdict(Route(null, null, null, Level.Critical)), Does.StartWith("Nada responde"));
            Assert.That(NetRoute.Verdict(Route(null, 10, 150, Level.Attention)), Does.Contain("roteador ou o provedor"));
            Assert.That(NetRoute.Verdict(Route(2, 300, 12)), Does.Contain("DNS demora"));
            Assert.That(NetRoute.Verdict(Route(null, null, null, Level.Unknown, nic: Level.Critical)), Does.Contain("sem rede"));
            Assert.That(NetRoute.Verdict(new List<RouteHop>()), Is.Empty);
        }

        // ---------- registro ----------

        [Test]
        public void Registro_traz_as_mudancas_com_o_antes_e_o_depois()
        {
            var (box, s, _) = Pc();
            using var __ = box;
            s.Registry.Set(Hive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", RegValue.D(24));
            s.Tweaks.Set(s.Tweaks.Toggle("primeiro-plano")!, true);
            var text = RecordExport.Build(s);
            Assert.That(text, Does.Contain("Registro do Compuword Optimizer " + AppPaths.Version).And.Contain("Mudanças no Windows em vigor: 1").And.Contain("Win32PrioritySeparation: 24 para "));
            Assert.That(text, Does.Contain("Modo Jogo: 0 partidas"));
        }

        [Test]
        public void Salvar_o_registro_nunca_passa_por_cima_de_outro()
        {
            string? a = null, b = null;
            try
            {
                a = RecordExport.Save("um", "Teste do registro");
                b = RecordExport.Save("dois", "Teste do registro");
                Assert.That(b, Is.Not.EqualTo(a));
                Assert.That((File.ReadAllText(a), File.ReadAllText(b)), Is.EqualTo(("um", "dois")));
            }
            finally { foreach (var f in new[] { a, b }) if (f != null) File.Delete(f); }
        }
    }
}
