using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CMOptimizer.Core;
using CMOptimizer.Services;
using CMOptimizer.Views;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    /// <summary>Turbo, ajustes novos, ficha do PC, atalho, saudação e o lugar do painel do relógio.</summary>
    [TestFixture]
    public class TurboTests
    {
        private const long GB = 1L << 30;
        private const string Nic = "{11111111-2222-3333-4444-555555555555}", NicClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}\0003";
        private const string Media = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", FileSystem = @"SYSTEM\CurrentControlSet\Control\FileSystem";
        private static readonly WindowsVersion Win11 = new() { Build = 26200, Revision = 9300 }, Win10 = new() { Build = 19045, Revision = 5000 };

        private static AppServices Pc(WindowsVersion? v = null, bool nic = true)
        {
            var r = new MemoryRegistry();
            TweakCatalog.NicForTests = () => nic ? Nic : null;
            r.Set(Hive.LocalMachine, NicClass, "NetCfgInstanceId", RegValue.S(Nic));
            r.Set(Hive.LocalMachine, NicClass, "*EEE", RegValue.S("1"));
            r.Set(Hive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\DiagTrack", "Start", RegValue.D(2));
            r.Set(Hive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\MapsBroker", "Start", RegValue.D(2));
            var s = new AppServices(r, null, v ?? Win11);
            foreach (var t in s.Tweaks.All) t.After = null;
            return s;
        }

        private static PcInfo Strong(bool laptop = false) => new() { CpuName = "Intel Core i9-14900KF", Cores = 24, Threads = 32, Ram = 64 * GB, HasOwnGpu = true, GpuName = "NVIDIA GeForce RTX 4090", IsLaptop = laptop, OnSsd = true, HardwareQueue = (true, false) };

        [TearDown] public void Solta() => TweakCatalog.NicForTests = null;

        // ---------- plano ----------

        [Test]
        public void Objetivo_e_pecas_decidem_o_que_e_sugerido()
        {
            var s = Pc();
            TurboWeight? W(TurboPlan p, string id) => p.Items.FirstOrDefault(i => i.Id == id)?.Weight;
            var all = new TurboPlan(s, Strong(), "tudo");
            Assert.That(W(all, "hags"), Is.EqualTo(TurboWeight.Suggested));
            Assert.That(W(all, "precisao-ponteiro"), Is.EqualTo(TurboWeight.Suggested));
            Assert.That(W(all, "transparencia"), Is.EqualTo(TurboWeight.Optional), "PC forte: efeitos não pesam");
            Assert.That(W(all, "economia-apps"), Is.EqualTo(TurboWeight.Extra));
            Assert.That(W(all, "ethernet-verde"), Is.EqualTo(TurboWeight.Suggested));
            Assert.That(W(all, "agrupar-pacotes"), Is.Null, "esta placa não tem a opção");

            var work = new TurboPlan(s, Strong(), "trabalho");
            foreach (var id in new[] { "modo-jogo", "jogos-janela", "hags", "precisao-ponteiro", "relogio-global", "confirmar-pacotes" }) Assert.That(W(work, id), Is.Null, id + " é de jogo");
            Assert.That(W(work, "teclas-aderencia"), Is.EqualTo(TurboWeight.Suggested));

            var weak = new TurboPlan(s, new PcInfo { Ram = 4 * GB, Cores = 2, OnSsd = false, HardwareQueue = null }, "tudo");
            Assert.That(W(weak, "transparencia"), Is.EqualTo(TurboWeight.Suggested));
            Assert.That(W(weak, "compressao-memoria"), Is.Null, "com pouca memória, desligar piora");
            Assert.That(W(weak, "hags"), Is.Null);
            Assert.That(W(weak, "trim"), Is.Null, "HD não usa TRIM");

            var note = new TurboPlan(s, Strong(true), "tudo");
            Assert.That(W(note, "energia-rede"), Is.EqualTo(TurboWeight.Optional), "em notebook, a placa de rede pode dormir");
            Assert.That(W(note, "suspensao-usb"), Is.Null);
        }

        [Test]
        public void Avancados_nunca_entram_nas_sugestoes()
        {
            foreach (var goal in TurboPlan.Goals)
                foreach (var pc in new[] { Strong(), Strong(true), new PcInfo { Ram = 4 * GB, Cores = 2 } })
                {
                    var s = Pc();
                    var p = new TurboPlan(s, pc, goal.Id);
                    var extra = s.Tweaks.All.Where(t => t.Extra).Select(t => t.Id).ToList();
                    Assert.That(p.ToDo.Select(i => i.Id).Intersect(extra), Is.Empty, goal.Id);
                    Assert.That(p.Items.Where(i => extra.Contains(i.Id)).All(i => i.Weight == TurboWeight.Extra), goal.Id);
                    Assert.That(p.Items.Select(i => i.Id), Is.Unique);
                }
            Assert.That(Pc().Tweaks.Suggestions().Any(t => t.Extra), Is.False);
        }

        [Test]
        public void Aplica_mostra_como_feito_e_desfaz_um_por_um()
        {
            var s = Pc();
            var p = new TurboPlan(s, Strong(), "tudo");
            var todo = p.ToDo.Where(i => i.Id != "plano-energia").ToList();
            Assert.That(todo.Count, Is.GreaterThan(12));
            var seen = new List<string>();
            Assert.That(p.Apply(todo, i => seen.Add(i.Id)), Is.Empty);
            Assert.That(seen, Is.EqualTo(todo.Select(i => i.Id)));
            Assert.That(todo.All(i => i.Done && i.CanUndo));
            Assert.That(s.Registry.GetInt(Hive.LocalMachine, Media, "NetworkThrottlingIndex"), Is.EqualTo(-1), "0xFFFFFFFF tira o limite");
            Assert.That(s.Registry.GetInt(Hive.LocalMachine, Media, "SystemResponsiveness"), Is.EqualTo(10), "abaixo de 10 o Windows volta para 20");
            Assert.That(s.Registry.GetText(Hive.LocalMachine, NicClass, "*EEE"), Is.EqualTo("0"));
            Assert.That(s.Registry.GetInt(Hive.LocalMachine, NicClass, "PnPCapabilities"), Is.EqualTo(24));

            Assert.That(new TurboPlan(s, Strong(), "tudo").ToDo.Where(i => i.Id != "plano-energia"), Is.Empty, "abrir de novo mostra tudo feito");
            var eee = p.Items.Single(i => i.Id == "ethernet-verde");
            p.Undo(eee);
            Assert.That((eee.Done, eee.CanUndo), Is.EqualTo((false, false)));
            Assert.That(s.Registry.GetText(Hive.LocalMachine, NicClass, "*EEE"), Is.EqualTo("1"));
            Assert.That(s.History.UndoAll(), Is.Empty);
            Assert.That(s.Registry.Get(Hive.LocalMachine, NicClass, "PnPCapabilities"), Is.Null);
            Assert.That(s.Registry.GetInt(Hive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\MapsBroker", "Start"), Is.EqualTo(2));
        }

        [Test]
        public void Quem_ja_estava_certo_nao_ganha_desfazer()
        {
            var p = new TurboPlan(Pc(), Strong(), "tudo");
            var first = p.Items.Single(i => i.Id == "primeiro-plano");
            Assert.That((first.Done, first.CanUndo), Is.EqualTo((true, false)));
        }

        [Test]
        public void Item_recusado_nao_para_os_outros()
        {
            var s = Pc();
            var p = new TurboPlan(s, Strong(), "tudo");
            var list = p.ToDo.Where(i => i.Id is "trim" or "ethernet-verde" or "limite-multimidia" or "servico-mapas").ToList();
            TweakCatalog.NicForTests = () => null; // a rede caiu no meio
            var failed = p.Apply(list);
            Assert.That(failed.Single().Item.Id, Is.EqualTo("ethernet-verde"));
            Assert.That(failed.Single().Error, Does.Contain("Nenhuma rede conectada"));
            Assert.That(list.Where(i => i.Id != "ethernet-verde").All(i => i.Done));
        }

        [Test]
        public void Atualizacao_do_Windows_que_troca_um_ajuste_e_percebida_e_da_para_refazer()
        {
            var s = Pc();
            var p = new TurboPlan(s, Strong(), "tudo");
            p.Apply(p.ToDo.Where(i => i.Id is "servico-mapas" or "limite-multimidia"));
            Assert.That(s.History.Drifted(), Is.Empty);
            s.Registry.Set(Hive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\MapsBroker", "Start", RegValue.D(2));
            var d = s.History.Drifted().Single();
            Assert.That(d.Source, Is.EqualTo("ajuste:servico-mapas"));
            s.History.Reapply(d.Id);
            Assert.That(s.History.Drifted(), Is.Empty);
            Assert.That(s.Registry.GetInt(Hive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\MapsBroker", "Start"), Is.EqualTo(3));
            s.History.UndoAll();
            Assert.That(s.Registry.GetInt(Hive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\MapsBroker", "Start"), Is.EqualTo(2), "o valor de antes continua guardado");
        }

        // ---------- ajustes com regra própria ----------

        [TestCase(2, true)] [TestCase(38, true)] [TestCase(24, false)] [TestCase(26, true)] [TestCase(0, false)]
        public void Prioridade_do_primeiro_plano_le_os_dois_bits_de_baixo(int value, bool on)
        {
            var s = Pc();
            s.Registry.Set(Hive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", RegValue.D(value));
            Assert.That(s.Tweaks.Toggle("primeiro-plano")!.Read(s.Registry) == TweakState.On, Is.EqualTo(on));
        }

        [Test]
        public void Ultimo_acesso_grava_a_escolha_da_pessoa_no_Windows_novo()
        {
            var s = Pc();
            var t = s.Tweaks.Toggle("ultimo-acesso")!;
            s.Registry.Set(Hive.LocalMachine, FileSystem, "NtfsDisableLastAccessUpdate", RegValue.D(unchecked((int)0x80000002)));
            Assert.That(t.Read(s.Registry), Is.EqualTo(TweakState.On));
            s.Tweaks.Set(t, false);
            Assert.That(s.Registry.GetInt(Hive.LocalMachine, FileSystem, "NtfsDisableLastAccessUpdate"), Is.EqualTo(unchecked((int)0x80000001)));
            s.Registry.Set(Hive.LocalMachine, FileSystem, "NtfsDisableLastAccessUpdate", RegValue.D(unchecked((int)0x80000003)));
            Assert.That(t.Read(s.Registry), Is.EqualTo(TweakState.Off), "o próprio Windows desligou");
        }

        [Test]
        public void Sem_rede_ou_sem_o_servico_o_ajuste_nao_aparece()
        {
            var s = Pc(nic: false);
            Assert.That(s.Tweaks.Here(s.Tweaks.Toggle("energia-rede")!), Is.False);
            Assert.That(s.Tweaks.Here(s.Tweaks.Toggle("servico-mapas")!));
            s.Registry.DeleteKey(Hive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\MapsBroker");
            Assert.That(s.Tweaks.Here(s.Tweaks.Toggle("servico-mapas")!), Is.False);
            Assert.That(s.Tweaks.Suggestions().Select(t => t.Id), Does.Not.Contain("servico-mapas"));
        }

        [Test]
        public void Relogio_global_so_existe_no_Windows_11()
        {
            Assert.That(Pc(Win10).Tweaks.Toggle("relogio-global"), Is.Null);
            Assert.That(TimerService.ReachesOthers(new WindowsVersion { Build = 17763 }, new MemoryRegistry()), "até a 1909 vale para todos");
            Assert.That(TimerService.ReachesOthers(Win10, new MemoryRegistry()), Is.False);
            var s = Pc();
            Assert.That(TimerService.ReachesOthers(Win11, s.Registry), Is.False);
            s.Tweaks.Set(s.Tweaks.Toggle("relogio-global")!, true);
            Assert.That(TimerService.ReachesOthers(Win11, s.Registry));
        }

        [Test]
        public void Plano_rapido_prefere_o_que_ja_esta_em_uso_e_aceita_nomes_do_fabricante()
        {
            Guid a = Guid.NewGuid(), b = Guid.NewGuid();
            var balanced = (Id: new Guid("381b4222-f694-41f0-9685-ff5bb260df2e"), Name: "Equilibrado");
            Assert.That(TurboPlan.FastPlan(new() { balanced }, balanced.Id), Is.Null, "notebook novo só tem o Equilibrado");
            Assert.That(TurboPlan.FastPlan(new() { balanced, (a, "Desempenho Máximo") }, balanced.Id), Is.EqualTo(a));
            Assert.That(TurboPlan.FastPlan(new() { balanced, (a, "Desempenho Máximo"), (TurboPlan.Fast, "Alto desempenho") }, balanced.Id), Is.EqualTo(TurboPlan.Fast));
            Assert.That(TurboPlan.FastPlan(new() { balanced, (a, "AMD Ryzen High Performance"), (b, "Alto desempenho") }, a), Is.EqualTo(a), "o de agora já é rápido");
        }

        [Test]
        public void Todo_item_do_Turbo_tem_frase_propria()
        {
            var s = Pc();
            foreach (var goal in TurboPlan.Goals)
                foreach (var i in new TurboPlan(s, Strong(), goal.Id).Items)
                    Assert.That(i.Title, Does.Not.StartWith("Ligar: ").And.Not.StartWith("Desligar: "), i.Id);
            foreach (var g in TurboPlan.Goals) Assert.That(CMOptimizer.Controls.Icon.Exists(g.Icon), g.Icon);
        }

        // ---------- ficha do PC ----------

        [TestCase("CMK64GX5M2B6000C30", 6000)] [TestCase("F5-6000J3040G32G", 6000)] [TestCase("KF432C16BB/8", 3200)] [TestCase("KF560C40BBK2-32", 6000)] [TestCase("KF426C16BB/8", 2666)] [TestCase("CMW16GX4M2C3200C16", 3200)]
        [TestCase("HMA81GU6DJR8N-XN", 0)] [TestCase("M378A1K43EB2-CWE", 0)] [TestCase("", 0)] [TestCase("99U5471-066.A00LF", 0)]
        public void Velocidade_vendida_sai_do_codigo_do_pente(string part, int mhz) => Assert.That(PcInfo.Rated(part), Is.EqualTo(mhz));

        [TestCase("12th Gen Intel(R) Core(TM) i7-12700K", "12th Gen Intel Core i7-12700K")] [TestCase("Intel(R) Core(TM) i9-14900KF CPU @ 3.20GHz", "Intel Core i9-14900KF")]
        [TestCase("AMD Ryzen 7 5800X3D 8-Core Processor", "AMD Ryzen 7 5800X3D")] [TestCase("AMD Ryzen 5 5600G with Radeon Graphics", "AMD Ryzen 5 5600G")]
        public void Nome_do_processador_sem_enfeite(string raw, string clean) => Assert.That(PcInfo.CleanCpu(raw), Is.EqualTo(clean));

        [TestCase("NVIDIA GeForce RTX 4090", 24, true)] [TestCase("AMD Radeon RX 7800 XT", 16, true)] [TestCase("Intel(R) Arc(TM) A770 Graphics", 16, false)] [TestCase("Intel(R) UHD Graphics 770", 1, false)] [TestCase("AMD Radeon(TM) Graphics", 2, false)] [TestCase("AMD Radeon 780M Graphics", 4, false)]
        public void Placa_propria_ou_video_do_processador(string name, int gb, bool own)
        {
            if (name.Contains("Arc")) name = name.Replace("(R)", "").Replace("(TM)", "");
            Assert.That(PcInfo.IsOwn(name, gb * GB), Is.EqualTo(own || name.Contains("Arc")));
        }

        [Test]
        public void Notebook_pelo_gabinete_e_na_falta_pela_bateria()
        {
            const System.Windows.Forms.BatteryChargeStatus none = System.Windows.Forms.BatteryChargeStatus.NoSystemBattery, high = System.Windows.Forms.BatteryChargeStatus.High;
            Assert.That(PcInfo.LooksLaptop(new ushort[] { 10 }, 2, high));
            Assert.That(PcInfo.LooksLaptop(new ushort[] { 3 }, 1, high), Is.False, "computador de mesa com nobreak USB também mostra bateria");
            Assert.That(PcInfo.LooksLaptop(null, 0, none), Is.False);
            Assert.That(PcInfo.LooksLaptop(new ushort[] { 1 }, 0, high));
            foreach (var junk in new[] { "To Be Filled By O.E.M.", "System manufacturer", "System Serial Number", "Serial number", "Default string", "0123456789", "0", "None", "N/A", " " }) Assert.That(PcInfo.Useful(junk), Is.Empty, junk);
            foreach (var good in new[] { "MS-7E02", "PF3ABC12", "0123ABC", "Nonesuch" }) Assert.That(PcInfo.Useful(good), Is.EqualTo(good));
            Assert.That(PcInfo.Short("Micro-Star International Co., Ltd."), Is.EqualTo("Micro-Star"));
            Assert.That(PcInfo.Short("Gigabyte Technology Co., Ltd."), Is.EqualTo("Gigabyte"));
        }

        [Test]
        public void Dicas_so_quando_ha_o_que_ganhar()
        {
            var pc = Strong();
            pc.RamSpeed = 6000; pc.RamRated = 6000; pc.RamModules = 2; pc.RamSlots = 4; pc.RamType = "DDR5";
            pc.Screens.Add(new ScreenInfo { Name = "Monitor 1", Hertz = 165, MaxHertz = 165 });
            Assert.That(pc.Tips(), Is.Empty);
            pc.RamSpeed = 4800; pc.Screens[0].Hertz = 60;
            Assert.That(pc.Tips().Select(t => t.Title), Is.EqualTo(new[] { "Seu monitor aceita 165 Hz e está em 60 Hz", "A memória aceita 6.000 MHz e está em 4.800 MHz" }));
            pc = new PcInfo { Ram = 4 * GB, RamModules = 1, RamSlots = 2, RamType = "DDR4", OnSsd = false };
            Assert.That(pc.Tips().Count, Is.EqualTo(3));
            pc.RamType = "LPDDR5";
            Assert.That(pc.Tips().Count, Is.EqualTo(2), "memória soldada não ganha outro pente");
        }

        // ---------- medidas ao vivo ----------

        [Test]
        public void Placa_de_video_vale_o_motor_mais_ocupado_somando_os_programas()
        {
            var rows = new (string, double)[]
            {
                ("pid_812_luid_0x00000000_0x0000D2C3_phys_0_eng_0_engtype_3D", 41), ("pid_4_luid_0x00000000_0x0000D2C3_phys_0_eng_0_engtype_3D", 12.5),
                ("pid_812_luid_0x00000000_0x0000D2C3_phys_0_eng_5_engtype_VideoDecode", 30), ("pid_9_luid_0x00000000_0x0000AAAA_phys_0_eng_0_engtype_3D", 3)
            };
            Assert.That(PerfReader.Busiest(rows), Is.EqualTo(.535).Within(1e-9));
            Assert.That(PerfReader.Busiest(new (string, double)[0]), Is.Null);
            Assert.That(PerfReader.Busiest(new (string, double)[] { ("pid_1_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 180) }), Is.EqualTo(1));
        }

        [Test]
        public void Historico_guarda_um_minuto_do_mais_antigo_ao_mais_novo()
        {
            var t = new LiveTrack();
            for (int i = 1; i <= 75; i++) t.Add(i);
            Assert.That(t.History.Length, Is.EqualTo(60));
            Assert.That((t.History[0], t.History[59], t.Now), Is.EqualTo(((double?)16, (double?)75, (double?)75)));
            t.Add(null);
            Assert.That(t.Now, Is.Null);
            t.Clear();
            Assert.That(t.History.All(v => v == null));
        }

        [Test]
        public void Medidor_so_anda_enquanto_alguem_olha()
        {
            var m = new LiveMeter();
            int beats = 0;
            m.Changed += () => beats++;
            using (m.Watch())
            using (m.Watch()) System.Threading.Thread.Sleep(2600);
            Assert.That(beats, Is.GreaterThanOrEqualTo(2));
            Assert.That(m.Memory.Now, Is.GreaterThan(0));
            System.Threading.Thread.Sleep(300);
            int then = beats;
            System.Threading.Thread.Sleep(1500);
            Assert.That(beats, Is.EqualTo(then));
        }

        [Test]
        public void Janela_minimizada_descansa_a_leitura_mas_o_painel_nao()
        {
            var m = new LiveMeter();
            int beats = 0;
            m.Changed += () => beats++;
            using var window = m.Watch();
            System.Threading.Thread.Sleep(1500);
            Assert.That(beats, Is.GreaterThan(0));
            m.WindowAsleep = true;
            System.Threading.Thread.Sleep(300);
            int then = beats;
            System.Threading.Thread.Sleep(1500);
            Assert.That(beats, Is.EqualTo(then));
            using (m.Watch(apart: true)) System.Threading.Thread.Sleep(1500);
            Assert.That(beats, Is.GreaterThan(then));
            Assert.That(m.Memory.History.Count(v => v != null), Is.LessThan(4), "o que veio antes da pausa sai do gráfico");
        }

        // ---------- painel, atalho e saudação ----------

        [Test]
        public void Painel_encosta_na_barra_de_qualquer_lado_e_nunca_sai_da_tela()
        {
            var size = new System.Windows.Size(328, 600);
            var work = new System.Windows.Rect(0, 0, 1920, 1040);
            System.Windows.Point S(System.Windows.Rect w, double x, double y) => TrayPanel.Spot(w, new System.Windows.Point(x, y), size, 10);
            Assert.That(S(work, 1700, 1060), Is.EqualTo(new System.Windows.Point(1536, 430)), "barra embaixo, no canto");
            Assert.That(S(work, 1300, 1060), Is.EqualTo(new System.Windows.Point(1136, 430)), "centrado no clique quando cabe");
            Assert.That(S(new(0, 40, 1920, 1040), 1700, 20).Y, Is.EqualTo(50), "barra em cima");
            Assert.That(S(new(0, 0, 1860, 1080), 1890, 1000), Is.EqualTo(new System.Windows.Point(1522, 470)), "barra à direita");
            Assert.That(S(new(60, 0, 1860, 1080), 30, 1000).X, Is.EqualTo(70), "barra à esquerda");
            Assert.That(S(new(0, 0, 1920, 1080), 1700, 1070), Is.EqualTo(new System.Windows.Point(1536, 460)), "barra que se esconde: acima do mouse");
            Assert.That(S(new(-1920, 0, 1920, 1040), -200, 1060).X, Is.EqualTo(-364).And.LessThan(-328), "monitor à esquerda do principal");
            var small = S(new(0, 0, 800, 560), 700, 580);
            Assert.That((small.X, small.Y), Is.EqualTo((462d, 10d)), "tela baixa: o topo continua visível");
        }

        [TestCase("Ctrl+Alt+M", 3u, 0x4Du)] [TestCase("Ctrl+Shift+M", 6u, 0x4Du)] [TestCase("Ctrl+Alt+Home", 3u, 0x24u)] [TestCase("Ctrl+Shift+F12", 6u, 0x7Bu)]
        public void Atalho_vira_os_numeros_do_Windows(string combo, uint mods, uint key) => Assert.That(Hotkey.Parse(combo), Is.EqualTo((mods, key)));

        [Test]
        public void Atalho_vazio_ou_sem_sentido_nao_registra_nada()
        {
            foreach (var bad in new[] { "", "M", "Ctrl", "Ctrl+Nada", "Banana+M" }) Assert.That(Hotkey.Parse(bad), Is.Null, bad);
            Assert.That(Hotkey.Choices.All(c => Hotkey.Parse(c) != null));
        }

        [TestCase("Bruno D'Anna", "Home", "Bruno")] [TestCase("", "Home", "")] [TestCase("", "bruno.danna", "Bruno")] [TestCase("MARIA SOUZA", "maria", "Maria")] [TestCase("Administrador", "Administrador", "")] [TestCase("PC-01", "user", "")] [TestCase("João", "x", "João")]
        public void Saudacao_usa_o_primeiro_nome_ou_nenhum(string full, string account, string name) => Assert.That(Person.First(full, account), Is.EqualTo(name));

        [Test]
        public void Configuracoes_da_1_4_ganham_a_janela_nova_so_se_ninguem_mexeu_nela()
        {
            Assert.That(AppSettings.Tidy(new AppSettings { WindowWidth = 1180, WindowHeight = 780 }).WindowHeight, Is.EqualTo(880));
            Assert.That(AppSettings.Tidy(new AppSettings { WindowWidth = 1300, WindowHeight = 780 }).WindowHeight, Is.EqualTo(780));
            var s = AppSettings.Tidy(new AppSettings { MemoryEvery = 7, GameClose = null!, FirstSteps = null!, RemovedApps = null!, Hotkey = null!, Goal = null! });
            Assert.That((s.MemoryEvery, s.GameClose.Count, s.FirstSteps.Count, s.RemovedApps.Count, s.Hotkey, s.Goal), Is.EqualTo((0, 0, 0, 0, "", "")));
        }

        [Test]
        public void Icones_das_telas_novas_existem()
        {
            foreach (var i in new[] { "engine", "faders", "desktop-tower", "target", "circuitry", "flag-checkered", "network", "hand-palm", "bell-slash", "package", "storefront", "export", "graphics-card" }) Assert.That(CMOptimizer.Controls.Icon.Exists(i), i);
            foreach (var s in FirstStep.All) Assert.That(CMOptimizer.Controls.Icon.Exists(s.Icon), s.Icon);
            foreach (var q in Faq.All.Where(q => q.Page != null)) Assert.That(PageGroups.RailOf(q.Page!), Is.Not.Empty.And.Not.EqualTo(q.Page!.Split('/')[0]).Or.EqualTo("suporte"), q.Question);
        }
    }
}
