using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    [TestFixture]
    public class BenchRunTests
    {
        /// <summary>Disco de mentira: 8 MB que sempre leem bem e na hora.</summary>
        private sealed class FakeDisk : IBlockDevice
        {
            public long Size => 8L << 20;
            public int Read(long position, byte[] buffer, int count) => count;
            public void Dispose() { }
        }

        private static BenchContext Ctx(Sandbox box)
        {
            return new BenchContext(new BenchFlow(null), Path.Combine(box.Root, "atendimento"), Path.Combine(box.Root, "kit"), watch: false);
        }

        private static BenchRunOptions Tiny() => new BenchRunOptions
        {
            Idle = TimeSpan.FromMilliseconds(40),
            CpuTime = TimeSpan.FromMilliseconds(80),
            Cooldown = TimeSpan.FromMilliseconds(40),
            GpuTime = TimeSpan.FromMilliseconds(40),
            SelfTest = true,
            SelfTestLimit = TimeSpan.FromMilliseconds(400),
            SelfTestPoll = TimeSpan.FromMilliseconds(20),
            WriteBytes = 1 << 20,
            SampleMs = 10
        };

        private static SmartData Healthy(string selfTest)
        {
            var d = new SmartData { Model = "SSD Teste 500GB", Serial = "S1", Kind = "SSD", Hours = 123, Temp = 38, SelfTest = selfTest };
            d.Smart.Verdict = "aprovado";
            return d;
        }

        /// <summary>Sonda com um disco saudável e tudo scriptado; cada teste troca só o que importa.</summary>
        private static BenchProbe Probe()
        {
            return new BenchProbe
            {
                Identity = () => new BenchComputer { Serial = "SER1", Uuid = "U-1", Name = "PC-TESTE", Windows = "Windows 10 (19045)" },
                CpuName = () => "CPU de mentira",
                CpuTemp = () => 55,
                CpuClockPct = () => 98.5,
                Drives = () => new List<BenchDrive> { new BenchDrive { Number = 0, Model = "SSD WMI", Serial = "W1", Kind = "SSD", Size = 8L << 20 } },
                OpenDisk = _ => new FakeDisk(),
                WriteSpeed = (_, _, _) => 420.0
            };
        }

        [Test]
        public async Task Corrida_completa_preenche_o_relatorio()
        {
            using var box = new Sandbox();
            using var ctx = Ctx(box);
            ctx.Ticket = "14181";
            var p = Probe();
            bool started = false;
            int polls = 0;
            p.ReadSmart = (_, _) => Task.FromResult<SmartData?>(Healthy(!started ? "desconhecido" : ++polls >= 2 ? "ok" : "andamento"));
            p.StartSelfTest = (_, _) => { started = true; return Task.FromResult(true); };
            p.GpuName = () => "GeForce Teste";
            p.GpuTemp = () => 50;
            p.GpuLoad = (_, progress, _) => { progress?.Invoke(1); return Task.FromResult(new GpuStressResult { Ran = true, Errors = 0 }); };
            p.BlueScreens7d = () => 1;
            p.BatteryWearPct = () => 12.5;
            p.WindowsChecks = (_, _, _) =>
            {
                var dism = CheckOutcome.Of(Level.Ok, "Nenhum dano encontrado", RepairVerdict.Healthy);
                dism.Seconds = 2;
                var sfc = CheckOutcome.Of(Level.Attention, "Há arquivos do Windows diferentes do original", RepairVerdict.Repairable);
                sfc.Seconds = 3;
                return Task.FromResult<(CheckOutcome?, CheckOutcome?)>((dism, sfc));
            };

            var report = await new BenchRun().Run(ctx, p, Tiny(), CancellationToken.None);

            Assert.That(report.Phase, Is.EqualTo("entrada"));
            Assert.That(report.Ticket, Is.EqualTo("14181"));
            Assert.That(report.Computer.Serial, Is.EqualTo("SER1"));
            Assert.That(report.Cpu.Model, Is.EqualTo("CPU de mentira"));
            Assert.That(report.Cpu.IdleTemp, Is.EqualTo(55), "ocioso vem da fase de descanso");
            Assert.That(report.Cpu.MaxTemp, Is.EqualTo(55), "máxima vem do estresse");
            Assert.That(report.Cpu.ReturnTemp, Is.EqualTo(55));
            Assert.That(report.Cpu.SustainedClockPct, Is.EqualTo(98.5));
            Assert.That(report.Cpu.Aborted, Is.False);

            Assert.That(report.Gpu, Is.Not.Null);
            Assert.That(report.Gpu!.Model, Is.EqualTo("GeForce Teste"));
            Assert.That(report.Gpu.MaxTemp, Is.EqualTo(50), "a temperatura é amostrada durante o estresse da placa");

            var disk = report.Disks.Single();
            Assert.That(disk.Model, Is.EqualTo("SSD Teste 500GB"), "o smartctl conhece o disco melhor que o WMI");
            Assert.That(disk.Hours, Is.EqualTo(123));
            Assert.That(disk.ReadMBs, Is.GreaterThan(0));
            Assert.That(disk.WriteMBs, Is.EqualTo(420.0));
            Assert.That(disk.SurfaceUnreadable, Is.EqualTo(0));
            Assert.That(disk.SelfTest, Is.EqualTo("ok"), "o self-test foi acompanhado até concluir");
            Assert.That(disk.MaxTemp, Is.EqualTo(38), "veio do SMART, já que o monitor não via este disco");

            Assert.That(report.Windows.Dism, Is.EqualTo("integro"));
            Assert.That(report.Windows.Sfc, Is.EqualTo("reparavel"));
            Assert.That(report.Windows.BlueScreens7d, Is.EqualTo(1));
            Assert.That(report.Windows.DurationS, Is.EqualTo(5));
            Assert.That(report.Battery!.WearPct, Is.EqualTo(12.5));

            Assert.That(report.Verdict.Result, Is.EqualTo("atencao"), "SFC reparável e uma tela azul são ressalvas, não reprovação");
            Assert.That(report.Verdict.Reasons, Has.Count.EqualTo(2));
        }

        [Test]
        public async Task Smart_critico_pula_o_estresse_do_disco()
        {
            using var box = new Sandbox();
            using var ctx = Ctx(box);
            var p = Probe();
            var sick = Healthy("desconhecido");
            sick.Smart.Pending = 2;
            p.ReadSmart = (_, _) => Task.FromResult<SmartData?>(sick);
            bool opened = false, wrote = false, tested = false;
            p.OpenDisk = _ => { opened = true; return new FakeDisk(); };
            p.WriteSpeed = (_, _, _) => { wrote = true; return 1.0; };
            p.StartSelfTest = (_, _) => { tested = true; return Task.FromResult(true); };

            var report = await new BenchRun().Run(ctx, p, Tiny(), CancellationToken.None);

            Assert.That(opened, Is.False, "setor pendente: varredura nem abre o disco");
            Assert.That(wrote, Is.False, "nada de escrever num disco suspeito");
            Assert.That(tested, Is.False);
            var disk = report.Disks.Single();
            Assert.That(disk.ReadMBs, Is.Null);
            Assert.That(disk.SelfTest, Is.EqualTo("nao_rodou"));
            Assert.That(report.Verdict.Result, Is.EqualTo("reprovado"));
            Assert.That(report.Verdict.Reasons, Has.Some.Contains("backup"), "o motivo manda fazer backup primeiro");
        }

        [Test]
        public async Task Calor_demais_aborta_o_estresse_e_reprova()
        {
            using var box = new Sandbox();
            using var ctx = Ctx(box);
            var p = Probe();
            p.CpuLoad = (_, _, _, _, _) => Task.FromResult(new StressResult
            {
                End = StressEnd.TooHot, Threads = 4, Seconds = 1.2, MaxTemp = 99, Reason = "A CPU chegou a 99 °C (limite de segurança: 97 °C)."
            });

            var report = await new BenchRun().Run(ctx, p, Tiny(), CancellationToken.None);

            Assert.That(report.Cpu.Aborted, Is.True);
            Assert.That(report.Cpu.AbortReason, Does.Contain("99"));
            Assert.That(report.Verdict.Result, Is.EqualTo("reprovado"));
            Assert.That(report.Disks.Single().WriteMBs, Is.EqualTo(420.0), "abortar o estresse não para a corrida: os discos ainda são examinados");
        }

        [Test]
        public void Cancelar_para_a_corrida_sem_relatorio()
        {
            using var box = new Sandbox();
            using var ctx = Ctx(box);
            var o = Tiny();
            o.Idle = TimeSpan.FromSeconds(5);
            using var cts = new CancellationTokenSource(60);

            Assert.That(async () => await new BenchRun().Run(ctx, Probe(), o, cts.Token), Throws.InstanceOf<OperationCanceledException>());
            Assert.That(BenchRun.Busy, Is.False, "a vaga é devolvida mesmo cancelando");
        }

        [Test]
        public async Task Erros_de_memoria_na_placa_reprovam()
        {
            using var box = new Sandbox();
            using var ctx = Ctx(box);
            var p = Probe();
            p.GpuName = () => "Radeon Teste";
            p.GpuLoad = (_, _, _) => Task.FromResult(new GpuStressResult { Ran = true, Errors = 3 });

            var report = await new BenchRun().Run(ctx, p, Tiny(), CancellationToken.None);

            Assert.That(report.Verdict.Result, Is.EqualTo("reprovado"));
            Assert.That(report.Verdict.Reasons, Has.Some.Contains("memtest"), "o motivo diz de onde veio o erro");
        }

        [Test]
        public async Task Duas_corridas_ao_mesmo_tempo_sao_recusadas()
        {
            using var box = new Sandbox();
            using var ctx = Ctx(box);
            var o = Tiny();
            o.Idle = TimeSpan.FromSeconds(5);
            using var cts = new CancellationTokenSource();

            var first = new BenchRun().Run(ctx, Probe(), o, cts.Token);
            for (int i = 0; i < 200 && !BenchRun.Busy; i++) await Task.Delay(10);
            Assert.That(BenchRun.Busy, Is.True);

            Assert.That(async () => await new BenchRun().Run(ctx, Probe(), Tiny(), CancellationToken.None),
                Throws.InvalidOperationException, "a segunda corrida avisa em vez de atropelar a primeira");

            cts.Cancel();
            Assert.That(async () => await first, Throws.InstanceOf<OperationCanceledException>());
        }

        [Test]
        public async Task Selftest_que_nao_termina_e_abortado()
        {
            using var box = new Sandbox();
            using var ctx = Ctx(box);
            var p = Probe();
            bool started = false, aborted = false;
            p.ReadSmart = (_, _) => Task.FromResult<SmartData?>(Healthy(started ? "andamento" : "desconhecido"));
            p.StartSelfTest = (_, _) => { started = true; return Task.FromResult(true); };
            p.AbortSelfTest = (_, _) => { aborted = true; return Task.CompletedTask; };
            var o = Tiny();
            o.SelfTestLimit = TimeSpan.FromMilliseconds(100);

            var report = await new BenchRun().Run(ctx, p, o, CancellationToken.None);

            Assert.That(aborted, Is.True, "self-test preso é abortado para liberar o disco");
            Assert.That(report.Disks.Single().SelfTest, Is.EqualTo("nao_rodou"));
        }

        [Test]
        public void Sem_dism_nem_sfc_o_relatorio_diz_nao_rodou()
        {
            var w = BenchRun.MapWindows(null, null, 0);
            Assert.That(w.Dism, Is.EqualTo("nao_rodou"));
            Assert.That(w.Sfc, Is.EqualTo("nao_rodou"));
            Assert.That(w.Summary, Is.Empty);

            var done = CheckOutcome.Of(Level.Ok, "Nenhum dano encontrado", RepairVerdict.Healthy);
            done.ExitCode = 0;
            done.Seconds = 7.5;
            var mixed = BenchRun.MapWindows(done, null, 2);
            Assert.That(mixed.Dism, Is.EqualTo("integro"));
            Assert.That(mixed.Sfc, Is.EqualTo("nao_rodou"));
            Assert.That(mixed.BlueScreens7d, Is.EqualTo(2));
            Assert.That(mixed.DurationS, Is.EqualTo(7.5));
            Assert.That(mixed.Summary, Does.StartWith("DISM:"));
        }
    }
}
