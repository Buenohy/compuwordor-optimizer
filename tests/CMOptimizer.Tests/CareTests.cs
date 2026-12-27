using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using CMOptimizer.Core;
using CMOptimizer.Services;
using CMOptimizer.Views;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    [TestFixture]
    public class CareTests
    {
        private const long MB = 1L << 20, GB = 1L << 30;

        /// <summary>Um PC de mentira com relógio próprio: cada batida anda 30 segundos.</summary>
        private sealed class FakePc
        {
            public DateTime Now = new(2026, 12, 23, 9, 0, 0);
            public double Used = .5, Cpu = .1;
            public long Frees = 2 * GB, Temp, TempCleans = long.MaxValue, Free = 200 * GB, CacheFrees;
            public bool FullScreen, InCall;
            public string? Front = "excel";
            public int MemoryRuns, TempRuns, CacheRuns, TempLooks;
            public bool WaitForDisk = true;
            public ManualResetEvent? SlowDisk;
            public readonly List<ProcInfo> Procs = new();
            public readonly Dictionary<int, double> Load = new();
            public readonly Dictionary<int, uint> Priority = new();
            public readonly HashSet<int> Games = new();
            public readonly List<CareNews> News = new();
            public readonly AppSettings Settings = new() { SmartBoost = true };
            public readonly AutoCare Care;

            public FakePc(string? file = null)
            {
                Care = new AutoCare(file, new CareSenses
                {
                    Now = () => Now,
                    Memory = () => Memory(Used),
                    Cpu = () => Cpu,
                    Disk = () => new VolumeInfo { Root = @"C:\", Total = 500 * GB, Free = Free, IsSystem = true },
                    Temp = () => { TempLooks++; SlowDisk?.WaitOne(); return Temp; },
                    Processes = () => Procs.Select(p => new ProcInfo { Pid = p.Pid, Name = p.Name, Session = p.Session, Created = p.Created, CpuTicks = p.CpuTicks }).ToList(),
                    Front = () => Front, InCall = () => InCall, FullScreen = () => FullScreen, IsGame = Games.Contains,
                    Top = () => ("Google Chrome", 3 * GB), TitleOf = pid => "Programa " + pid,
                    FreeMemory = _ => { MemoryRuns++; return new BoostResult { Before = Memory(Used), After = Memory(Used), MemoryFreed = Frees }; },
                    CleanTemp = _ => { TempRuns++; var f = Math.Min(Temp, TempCleans); Temp -= f; return f; },
                    CleanCaches = _ => { CacheRuns++; Free += CacheFrees; return CacheFrees; },
                    GetPriority = pid => Priority.TryGetValue(pid, out var p) ? p : 0x20,
                    SetPriority = (pid, p) => { Priority[pid] = (uint)p; return true; }
                });
                Care.News += News.Add;
            }

            private static MemoryInfo Memory(double used) => new() { Total = 16 * GB, Available = (long)((1 - used) * 16 * GB) };

            public void Proc(int pid, string name, double load, int session = -1)
            {
                Procs.Add(new ProcInfo { Pid = pid, Name = name, Created = 1000 + pid, Session = session < 0 ? System.Diagnostics.Process.GetCurrentProcess().SessionId : session });
                Load[pid] = load;
            }

            /// <summary>Deixa o tempo passar, batida por batida.</summary>
            public void Run(double minutes)
            {
                for (int i = 0; i < Math.Round(minutes * 2); i++)
                {
                    Now += AutoCare.Beat;
                    foreach (var p in Procs) p.CpuTicks += (long)(Load[p.Pid] * AutoCare.Beat.Ticks * Environment.ProcessorCount);
                    Care.Tick(Settings).Wait();
                    if (WaitForDisk) Care.DiskWork.Wait();
                }
            }
        }

        // ---------- memória ----------

        [Test]
        public void Limpeza_com_hora_marcada_conta_da_escolha_e_junta_as_do_dia()
        {
            var pc = new FakePc { Used = .3 };
            pc.Settings.SmartBoost = false; // funciona mesmo com a otimização automática desligada
            pc.Run(120);
            Assert.That((pc.MemoryRuns, pc.Care.NextTimed), Is.EqualTo((0, (DateTime?)null)));
            pc.Settings.MemoryEvery = 15;
            pc.Run(1);
            Assert.That(pc.MemoryRuns, Is.Zero, "a primeira é daqui a 15 minutos, e não na hora");
            Assert.That(pc.Care.NextTimed, Is.EqualTo(pc.Now.AddMinutes(14.5)).Within(TimeSpan.FromSeconds(31)));
            pc.Run(15);
            Assert.That(pc.MemoryRuns, Is.EqualTo(1));
            pc.Run(45);
            Assert.That(pc.MemoryRuns, Is.EqualTo(4));
            var e = pc.Care.History.Single();
            Assert.That((e.Reason, e.Result, e.Freed, e.Times), Is.EqualTo(("Limpeza a cada 15 minutos", "Liberou 8,0 GB de memória em 4 vezes", 8 * GB, 4)), "uma linha por dia, para não esconder o resto");
            Assert.That(pc.News, Is.Empty, "a pessoa pediu: não precisa avisar toda vez");

            pc.Frees = 0;
            pc.Run(30);
            Assert.That(pc.Care.History.Single().Times, Is.EqualTo(4), "sem nada liberado, não conta");
            pc.Settings.MemoryEvery = 60;
            pc.Run(30);
            Assert.That(pc.MemoryRuns, Is.EqualTo(6), "trocar o intervalo recomeça a conta");
            pc.Settings.MemoryEvery = 0;
            pc.Run(120);
            Assert.That((pc.MemoryRuns, pc.Care.NextTimed), Is.EqualTo((6, (DateTime?)null)));
        }

        [Test]
        public void Memoria_so_age_depois_de_dois_minutos_acima_do_limite()
        {
            var pc = new FakePc { Used = .79 };
            pc.Run(30);
            Assert.That(pc.MemoryRuns, Is.Zero, "abaixo do limite de 80%");
            pc.Used = .91;
            pc.Run(1.5);
            pc.Used = .5;
            pc.Run(1);
            Assert.That(pc.MemoryRuns, Is.Zero, "um pico curto não conta");
            pc.Used = .91;
            pc.Run(3);
            Assert.That(pc.MemoryRuns, Is.EqualTo(1));
            var e = pc.Care.History.Single();
            Assert.That((e.Kind, e.Reason, e.Result, e.Freed), Is.EqualTo(("memoria", "Memória em 91%", "Liberou 2,0 GB de memória", 2 * GB)));
            Assert.That(pc.News.Single().Title, Is.EqualTo("Memória liberada"));
        }

        [Test]
        public void Memoria_espera_vinte_minutos_e_recua_quando_nao_adianta()
        {
            var pc = new FakePc { Used = .95 };
            pc.Run(24);
            Assert.That(pc.MemoryRuns, Is.EqualTo(2), "a primeira espera é de 20 minutos");
            pc.Run(36);
            Assert.That(pc.MemoryRuns, Is.EqualTo(2), "encheu de novo logo depois: a espera dobra");
            pc.Run(4);
            Assert.That(pc.MemoryRuns, Is.EqualTo(3));
            pc.Used = .5;
            pc.Run(90);
            pc.Used = .95;
            pc.Run(24);
            Assert.That(pc.MemoryRuns, Is.EqualTo(5), "depois de uma hora de folga, volta aos 20 minutos");
            pc = new FakePc { Used = .95, Frees = 60 * MB };
            pc.Run(9 * 60);
            // Espera 40, 80, 160 e depois no máximo 240 minutos.
            Assert.That(pc.MemoryRuns, Is.EqualTo(5));
            Assert.That(pc.Care.History[0].Result, Does.StartWith("Quase nada para liberar.").And.Contain("Google Chrome, com 3,0 GB"));
            Assert.That(pc.News.Count, Is.EqualTo(2), "o aviso de memória cheia sai no máximo a cada 6 horas");
            Assert.That(pc.News[0].Page, Is.EqualTo("processos"));
        }

        [Test]
        public void Limite_e_chaves_sao_respeitados()
        {
            var pc = new FakePc { Used = .85, Temp = 3 * GB, Free = 5 * GB };
            pc.Settings.SmartBoostRamPercent = 90;
            pc.Settings.CareTemp = pc.Settings.CareDisk = false;
            pc.Run(120);
            Assert.That((pc.MemoryRuns, pc.TempRuns, pc.CacheRuns), Is.EqualTo((0, 0, 0)));
            pc.Settings.SmartBoostRamPercent = 80;
            pc.Settings.CareMemory = false;
            pc.Run(10);
            Assert.That(pc.MemoryRuns, Is.Zero);
            pc.Settings.CareMemory = true;
            pc.Settings.SmartBoost = false;
            pc.Run(10);
            Assert.That(pc.MemoryRuns, Is.Zero, "tudo desligado");
            Assert.That(pc.Care.Memory.UsedFraction, Is.EqualTo(.85).Within(.001), "continua medindo para a tela");
        }

        // ---------- temporários ----------

        [Test]
        public void Temporarios_saem_quando_passam_do_limite()
        {
            var pc = new FakePc { Temp = 900 * MB };
            pc.Run(2.5);
            Assert.That(pc.TempLooks, Is.Zero, "deixa o Windows terminar de ligar");
            pc.Run(2);
            Assert.That((pc.TempLooks, pc.TempRuns), Is.EqualTo((1, 0)));
            Assert.That(pc.Care.Temp, Is.EqualTo(900 * MB));
            pc.Temp = 1300 * MB;
            pc.Run(61);
            Assert.That((pc.TempLooks, pc.TempRuns), Is.EqualTo((2, 1)));
            Assert.That(pc.Care.Temp, Is.Zero);
            var e = pc.Care.History.Single();
            Assert.That((e.Kind, e.Reason, e.Result), Is.EqualTo(("temporarios", "1,27 GB de temporários", "Apagou 1,27 GB")));
        }

        [Test]
        public void Temporarios_que_nao_saem_nao_fazem_insistir()
        {
            var pc = new FakePc { Temp = 2 * GB, TempCleans = 0 };
            pc.Run(12 * 60);
            Assert.That(pc.TempRuns, Is.EqualTo(2), "uma tentativa a cada 6 horas");
            Assert.That(pc.Care.History, Is.Empty, "sem resultado, nada para contar");
        }

        [Test]
        public void Disco_lento_nao_para_a_vigia_da_memoria()
        {
            using var slow = new ManualResetEvent(false);
            var pc = new FakePc { Temp = 2 * GB, SlowDisk = slow, WaitForDisk = false };
            pc.Run(4); // a medição dos temporários começa e não termina
            Assert.That(SpinWait.SpinUntil(() => pc.TempLooks == 1, 5000));
            pc.Used = .95;
            pc.Run(5);
            Assert.That((pc.MemoryRuns, pc.TempLooks, pc.TempRuns), Is.EqualTo((1, 1, 0)), "a memória segue, e o disco não começa outra vez por cima");
            slow.Set();
            pc.Care.DiskWork.Wait();
            Assert.That(pc.TempRuns, Is.EqualTo(1));
        }

        [Test]
        public void Em_tela_cheia_o_disco_espera()
        {
            var pc = new FakePc { Temp = 2 * GB, Free = 4 * GB, FullScreen = true };
            pc.Run(90);
            Assert.That((pc.TempLooks, pc.CacheRuns), Is.EqualTo((0, 0)));
            pc.FullScreen = false;
            pc.Run(11);
            Assert.That((pc.TempRuns, pc.CacheRuns), Is.EqualTo((1, 1)));
        }

        // ---------- disco ----------

        [Test]
        public void Disco_quase_cheio_limpa_caches_uma_vez_por_dia()
        {
            var pc = new FakePc { Free = 60 * GB, CacheFrees = 3 * GB };
            pc.Run(60);
            Assert.That(pc.CacheRuns, Is.Zero, "apertado ainda não é cheio");
            pc.Free = 6 * GB;
            pc.Run(16);
            Assert.That(pc.CacheRuns, Is.EqualTo(1));
            Assert.That(pc.Care.History[0].Reason, Is.EqualTo("Só 6,0 GB livres no disco C"));
            Assert.That(pc.News.Last().Title, Is.EqualTo("O disco C está quase cheio"), "3 GB não bastaram");
            pc.Run(23 * 60);
            Assert.That(pc.CacheRuns, Is.EqualTo(1));
            pc.CacheFrees = 0;
            pc.Run(2 * 60);
            Assert.That(pc.CacheRuns, Is.EqualTo(2));
            pc.Run(70 * 60);
            Assert.That(pc.CacheRuns, Is.EqualTo(2), "sem resultado, espera três dias");
        }

        [TestCase(500, 9, "Full")] [TestCase(500, 20, "Full")] [TestCase(500, 30, "Tight")] [TestCase(500, 60, "Fine")]
        [TestCase(120, 11, "Tight")] [TestCase(120, 9, "Full")] [TestCase(120, 26, "Fine")] [TestCase(4000, 120, "Fine")] [TestCase(4000, 45, "Full")] [TestCase(0, 0, "Fine")]
        public void Folga_do_disco(int total, int free, string room) =>
            Assert.That(new VolumeInfo { Total = total * GB, Free = free * GB }.Room.ToString(), Is.EqualTo(room));

        // ---------- processador ----------

        [Test]
        public void Programa_pesado_em_segundo_plano_cede_a_vez_e_recebe_de_volta()
        {
            var pc = new FakePc { Cpu = .95 };
            pc.Proc(100, "HandBrake", .7);
            pc.Proc(101, "excel", .2);       // o que a pessoa está usando
            pc.Proc(102, "ms-teams", .3);    // chamada
            pc.Proc(103, "svchost", .4);     // do Windows
            pc.Proc(104, "leve", .02);
            pc.Proc(105, "servico", .5, 0);  // outra sessão
            pc.Proc(106, "escolhido", .4); pc.Priority[106] = 0x80; // prioridade que alguém definiu
            pc.Proc(107, "protegido", .4); pc.Settings.BoostIgnore.Add("protegido");
            pc.Proc(108, "jogo atras da janela", .6); pc.Games.Add(108);
            pc.Run(1);
            Assert.That(pc.Priority.Count, Is.EqualTo(1), "menos de um minuto e meio no talo ainda não conta");
            pc.Run(1);
            Assert.That(pc.Priority[100], Is.EqualTo(0x4000u), "abaixo do normal");
            Assert.That(pc.Priority.Where(p => p.Key != 106).Select(p => p.Key), Is.EqualTo(new[] { 100 }), "só ele");
            Assert.That(pc.Priority[106], Is.EqualTo(0x80u));
            Assert.That(pc.Care.Slowed, Is.EqualTo(new[] { "Programa 100" }));
            Assert.That(pc.Care.History.Single().Reason, Is.EqualTo("Programa 100 usava 70% do processador em segundo plano"));

            pc.Load[100] = .01;
            pc.Cpu = .3;
            pc.Run(.5);
            Assert.That(pc.Priority[100], Is.EqualTo(0x4000u), "um respiro curto não basta");
            pc.Run(.5);
            Assert.That(pc.Priority[100], Is.EqualTo(0x20u));
            Assert.That(pc.Care.AnySlowed, Is.False);
        }

        [Test]
        public void Prioridade_volta_ao_vir_para_a_frente_ao_desligar_e_em_chamada_nao_mexe()
        {
            FakePc Busy() { var x = new FakePc { Cpu = .95 }; x.Proc(100, "HandBrake", .7); x.Run(3); return x; }
            var pc = Busy();
            Assert.That(pc.Care.AnySlowed);
            pc.Front = "handbrake";
            pc.Care.CheckFront();
            Assert.That(pc.Priority[100], Is.EqualTo(0x20u));
            pc.Run(5);
            Assert.That(pc.Priority[100], Is.EqualTo(0x20u), "na frente, não perde prioridade");

            pc = Busy();
            pc.Priority[100] = 0x80;
            pc.Care.Release();
            Assert.That(pc.Priority[100], Is.EqualTo(0x80u), "a pessoa escolheu prioridade alta nesse meio-tempo");

            pc = Busy();
            pc.Settings.CareCpu = false;
            pc.Run(.5);
            Assert.That(pc.Priority[100], Is.EqualTo(0x20u));

            pc = Busy();
            pc.Procs.Clear();
            pc.Run(.5);
            Assert.That(pc.Care.AnySlowed, Is.False, "programa que fechou sai da lista");

            pc = new FakePc { Cpu = .95, InCall = true };
            pc.Proc(100, "HandBrake", .7);
            pc.Run(10);
            Assert.That(pc.Priority, Is.Empty);
        }

        [Test]
        public void Chamada_e_percebida_pelo_microfone_ou_camera()
        {
            const string root = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\";
            var r = new MemoryRegistry();
            Assert.That(CallWatch.Active(r), Is.False);
            void Use(string path, long start, long stop)
            {
                r.Set(Hive.CurrentUser, root + path, "LastUsedTimeStart", new RegValue(Microsoft.Win32.RegistryValueKind.QWord, start));
                r.Set(Hive.CurrentUser, root + path, "LastUsedTimeStop", new RegValue(Microsoft.Win32.RegistryValueKind.QWord, stop));
            }
            Use(@"microphone\MSTeams_8wekyb3d8bbwe", 134000000000000000, 134000000900000000);
            Use(@"microphone\NonPackaged\C:#Program Files#Zoom#Zoom.exe", 134000000000000000, 134000000900000000);
            Assert.That(CallWatch.Active(r), Is.False, "já terminou de usar");
            Use(@"microphone\NonPackaged\C:#Program Files#Zoom#Zoom.exe", 134000001000000000, 0);
            Assert.That(CallWatch.Active(r));
            Use(@"microphone\NonPackaged\C:#Program Files#Zoom#Zoom.exe", 134000001000000000, 134000001900000000);
            Use(@"webcam\Microsoft.WindowsCamera_8wekyb3d8bbwe", 134000001000000000, 0);
            Assert.That(CallWatch.Active(r));
        }

        // ---------- lista e avisos ----------

        [Test]
        public void O_que_fez_fica_gravado_e_a_lista_tem_tamanho_maximo()
        {
            using var s = new Sandbox();
            var file = Path.Combine(s.Root, "atividade.json");
            var pc = new FakePc(file) { Used = .95 };
            pc.Settings.CareNotify = false;
            pc.Run(30);
            Assert.That(pc.News, Is.Empty, "avisos desligados");
            var again = new FakePc(file);
            Assert.That(again.Care.History.Count, Is.EqualTo(2));
            Assert.That(again.Care.History[0].Date, Is.GreaterThan(again.Care.History[1].Date), "do mais novo para o mais antigo");
            Json.Save(file, new CareLog { Items = Enumerable.Range(0, 200).Select(i => new CareEvent { Kind = "memoria", Result = i.ToString() }).ToList() });
            pc = new FakePc(file) { Used = .95 };
            pc.Run(3);
            Assert.That(Json.Load<CareLog>(file)!.Items.Count, Is.EqualTo(200));
        }

        // ---------- limpeza sozinha ----------

        [Test]
        public void Limpeza_automatica_nunca_leva_lixeira_opcionais_nem_o_que_a_pessoa_desmarcou()
        {
            var s = new AppSettings { CleanSelection = { ["lixeira"] = true, ["miniaturas"] = true, ["cache-internet"] = false } };
            var temp = CareCleaner.Targets(s, false);
            Assert.That(temp.Select(t => t.Id), Is.EquivalentTo(new[] { CleanCatalog.UserTemp, CleanCatalog.WindowsTemp }));
            Assert.That(temp.All(t => t.KeepDocuments && t.MinAge == TimeSpan.FromHours(24)));
            var all = CareCleaner.Targets(s, true);
            Assert.That(all.Count, Is.GreaterThan(temp.Count));
            Assert.That(all.Any(t => t.IsRecycleBin || !t.Default || t.Services.Length > 0 || t.Id is "miniaturas" or "cache-internet" or "relatorios-erro-sistema"), Is.False);
            Assert.That(all.Select(t => t.Id).Distinct().Count(), Is.EqualTo(all.Count));
            s.CleanSelection[CleanCatalog.UserTemp] = false;
            Assert.That(CareCleaner.Targets(s, false).Any(t => t.Id == CleanCatalog.UserTemp), Is.False);
        }

        [Test]
        public void Documentos_nos_temporarios_ficam_com_a_pasta_deles()
        {
            using var s = new Sandbox();
            var contract = s.File(@"temp\Temp1_enviado.zip\contrato.docx", 500);
            var sibling = s.File(@"temp\Temp1_enviado.zip\logo.png", 50);
            var loose = s.File(@"temp\planilha.XLSX", 70);
            var junk = s.File(@"temp\instalador\peca.cab", 1000);
            var old = s.File(@"temp\resto.tmp", 30);
            foreach (var d in Directory.GetDirectories(Path.Combine(s.Root, "temp"))) { Directory.SetCreationTime(d, DateTime.Now.AddDays(-3)); Directory.SetLastWriteTime(d, DateTime.Now.AddDays(-3)); }
            var t = new CleanTarget { Id = "t", Name = "t", WholeFolders = true, KeepDocuments = true, Roots = () => new[] { new CleanRoot(Path.Combine(s.Root, "temp")) } };
            Cleaner.Scan(t, CancellationToken.None);
            Assert.That(t.Bytes, Is.EqualTo(1030));
            Assert.That(Cleaner.Clean(t, null, CancellationToken.None).Freed, Is.EqualTo(1030));
            foreach (var f in new[] { contract, sibling, loose }) Assert.That(File.Exists(f), f);
            foreach (var f in new[] { junk, old }) Assert.That(File.Exists(f), Is.False, f);
        }

        // ---------- primeira vez ----------

        private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";

        [Test]
        public void Primeira_vez_liga_tudo_uma_vez_so()
        {
            var r = new MemoryRegistry();
            var s = AppSettings.Tidy(Json.Read<AppSettings>("{\"Theme\":\"claro\",\"SmartBoost\":false,\"CloseToTray\":false,\"SmartBoostRamPercent\":85}")!);
            Assert.That((s.CareMemory, s.CareTemp, s.CareDisk, s.CareCpu, s.CareNotify, s.CareTempMB, s.Revision, s.Compact, s.CompactWidth), Is.EqualTo((true, true, true, true, true, 1024, 0, (bool?)null, 460d)), "arquivo da versão 1.1 recebe os valores novos");
            AutoCare.Introduce(s, r, AppPaths.Exe.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase) ? @"C:\windows\notepad.exe" : AppPaths.Exe);
            Assert.That((s.SmartBoost, s.CloseToTray, s.StartWithWindows, s.SmartBoostRamPercent, s.Revision), Is.EqualTo((true, true, true, 80, 2)));
            Assert.That(AutoStart.IsOn(r, s));
            Assert.That(r.GetText(Hive.CurrentUser, Run, "CMOptimizer"), Does.EndWith("--bandeja"));

            s.SmartBoost = s.CloseToTray = false;
            AutoStart.Set(r, s, false);
            AutoCare.Introduce(s, r, @"C:\windows\notepad.exe");
            Assert.That((s.SmartBoost, s.CloseToTray, AutoStart.IsOn(r, s)), Is.EqualTo((false, false, false)), "quem desligou continua desligado");
        }

        [TestCase(@"\\servidor\pasta\CMOptimizer.exe")] [TestCase("")]
        public void De_fora_do_PC_nao_se_instala_no_inicio(string exe)
        {
            var r = new MemoryRegistry();
            var s = new AppSettings();
            AutoCare.Introduce(s, r, exe);
            Assert.That((s.SmartBoost, s.CloseToTray, AutoStart.IsOn(r, s), s.Revision), Is.EqualTo((false, false, false, 2)));
            Assert.That(AutoCare.IsSettled(Path.Combine(Path.GetTempPath(), @"Temp1_CMOptimizer.zip\CMOptimizer.exe")), Is.False, "aberto de dentro de um ZIP");
        }

        [Test]
        public void Instalado_para_todos_usa_uma_entrada_so_e_respeita_cada_pessoa()
        {
            var r = new MemoryRegistry();
            var s = new AppSettings();
            AutoStart.Set(r, s, true);
            Assert.That(r.GetText(Hive.CurrentUser, Run, "CMOptimizer"), Is.Not.Null);
            r.Set(Hive.LocalMachine, Run, "CMOptimizer", RegValue.S(@"""C:\Program Files\CMOptimizer\CMOptimizer.exe"" --bandeja"));
            AutoStart.FixPath(r);
            Assert.That(r.GetText(Hive.CurrentUser, Run, "CMOptimizer"), Is.Null, "senão abriria duas vezes");
            Assert.That(AutoStart.IsOn(r, s));
            AutoStart.Set(r, s, false);
            Assert.That(AutoStart.IsOn(r, s), Is.False);
            AutoStart.Set(r, s, true);
            Assert.That((AutoStart.IsOn(r, s), r.GetText(Hive.CurrentUser, Run, "CMOptimizer")), Is.EqualTo((true, (string?)null)));
        }

        [Test]
        public void Quem_abre_com_o_Windows_e_a_versao_mais_nova()
        {
            var r = new MemoryRegistry();
            var there = typeof(AutoStart).Assembly.Location; // um arquivo que existe, em outro caminho que não o do comando
            string Now() => r.GetText(Hive.CurrentUser, Run, "CMOptimizer")!;
            r.Set(Hive.CurrentUser, Run, "CMOptimizer", RegValue.S("\"" + there.ToUpperInvariant() + "\" --bandeja"));
            var before = Now();
            AutoStart.FixPath(r, _ => false);
            Assert.That(Now(), Is.EqualTo(before), "o instalado continua, se não for mais velho");
            string? asked = null;
            AutoStart.FixPath(r, f => { asked = f; return true; });
            Assert.That(asked, Is.EqualTo(there.ToUpperInvariant()));
            Assert.That(Now(), Is.EqualTo("\"" + AppPaths.Exe + "\" --bandeja"));
            Assert.That(AppPaths.IsOlder(AppPaths.Exe), Is.False, "a mesma versão não é mais velha");
            Assert.That(AppPaths.IsOlder(typeof(CareTests).Assembly.Location), Is.False, "outro programa não conta");
            Assert.That(AppPaths.IsOlder(@"C:\não\existe.exe"), Is.False);
        }

        // ---------- janela compacta ----------

        [Test]
        public void As_duas_janelas_tem_as_mesmas_medidas()
        {
            static List<string> Keys(string name)
            {
                using var s = typeof(App).Assembly.GetManifestResourceStream("CMOptimizer.g.resources")!;
                using var reader = new System.Resources.ResourceReader(s);
                foreach (System.Collections.DictionaryEntry e in reader)
                    if ((string)e.Key == $"themes/{name}.baml")
                    {
                        using var baml = new System.Windows.Baml2006.Baml2006Reader((Stream)e.Value!);
                        var d = (System.Windows.ResourceDictionary)System.Windows.Markup.XamlReader.Load(baml);
                        return d.Keys.Cast<object>().Select(k => k + ":" + d[k].GetType().Name).OrderBy(k => k).ToList();
                    }
                throw new FileNotFoundException(name);
            }
            List<string>? full = null, compact = null;
            Exception? error = null;
            var t = new Thread(() => { try { full = Keys("full"); compact = Keys("compact"); } catch (Exception ex) { error = ex; } });
            t.SetApartmentState(ApartmentState.STA);
            t.Start(); t.Join();
            Assert.That(error, Is.Null);
            Assert.That(full, Is.Not.Empty.And.EqualTo(compact));
        }

        [Test]
        public void Cada_pagina_tem_um_icone_no_menu_compacto()
        {
            var rail = new[] { "inicio", "desempenho", "protecao", "disco", "programas", "windows", "consertos", "ferramentas", "suporte", "configuracoes" };
            foreach (var page in new[] { "pc", "turbo", "jogo", "jogo/relogio", "apps", "memoria", "backups", "aplicativos/windows", "inicio", "saude", "automatico", "processos/segundo", "inicializacao", "ajustes/jogos", "limpeza", "armazenamento/duplicados", "aplicativos", "atualizacoes", "seguranca", "rede", "reparo/sistema", "temperatura", "drivers", "virustotal", "ferramentas/sistema", "suporte", "configuracoes" })
                Assert.That(rail, Does.Contain(PageGroups.RailOf(page)), page);
            Assert.That(PageGroups.HomeOf("disco"), Is.EqualTo("grupo/disco"));
            Assert.That(PageGroups.HomeOf("suporte"), Is.EqualTo("suporte"));
            Assert.That(PageGroups.RailOf("grupo/disco"), Is.EqualTo("disco"));
            Assert.That(PageGroups.ForFull("grupo/disco"), Is.EqualTo("limpeza"));
            Assert.That(PageGroups.ForFull("armazenamento/duplicados"), Is.EqualTo("armazenamento/duplicados"));
            foreach (var g in new[] { "desempenho", "protecao", "disco", "programas", "consertos" })
                foreach (var e in PageGroups.Find(g)!.Entries)
                {
                    Assert.That(CMOptimizer.Controls.Icon.Exists(e.Icon), e.Icon);
                    Assert.That(PageGroups.RailOf(e.Address), Is.EqualTo(e.Address.StartsWith("ferramentas") ? "ferramentas" : g), e.Address);
                }
        }

        [Test]
        public void Tela_pequena_comeca_compacta_ate_a_pessoa_escolher()
        {
            var s = new AppSettings();
            Assert.That(MainWindow.WantsCompact(s, new System.Windows.Size(1920, 1040)), Is.False);
            Assert.That(MainWindow.WantsCompact(s, new System.Windows.Size(1366, 728)), Is.False);
            Assert.That(MainWindow.WantsCompact(s, new System.Windows.Size(1093, 576)), "1366 x 768 com letras a 125%");
            s.Compact = false;
            Assert.That(MainWindow.WantsCompact(s, new System.Windows.Size(1093, 576)), Is.False);
            s.Compact = true;
            Assert.That(MainWindow.WantsCompact(s, new System.Windows.Size(1920, 1040)));
        }
    }
}
