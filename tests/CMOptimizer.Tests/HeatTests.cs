using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using CMOptimizer.Core;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    [TestFixture]
    public class HeatTests
    {
        private static byte[] Bytes(int size, params (int At, byte[] Data)[] parts) { var b = new byte[size]; foreach (var (at, data) in parts) data.CopyTo(b, at); return b; }
        private static byte[] U32(uint v) => BitConverter.GetBytes(v);
        private static byte[] I16(int v) => BitConverter.GetBytes((short)v);
        private static byte[] I32(int v) => BitConverter.GetBytes(v);

        [Test]
        public void Limites_viram_niveis()
        {
            HeatReading R(double? t) { var r = HeatReading.Of(HeatKind.Nvme, "a", "SSD"); r.Now = t; return r; }
            Assert.That(new[] { R(null).Level, R(40).Level, R(69.9).Level, R(70).Level, R(80).Level }, Is.EqualTo(new[] { Level.Unknown, Level.Ok, Level.Ok, Level.Attention, Level.Critical }));
            Assert.That(R(41.6).State, Is.EqualTo("Normal"));
            Assert.That(HeatReading.Text(41.6), Is.EqualTo("42 °C"));
            Assert.That(new double?[] { null, 0, -5, 5, 125, 255 }.Select(HeatReading.Sane), Is.All.Null, "sensor ausente devolve zero ou absurdo");
        }

        [Test]
        public void Placa_de_video_em_decimos_de_grau()
        {
            // Posições de D3DKMT_ADAPTER_PERFDATA e _PERFDATACAPS num programa de 64 bits.
            var perf = Bytes(64, (56, U32(453)));
            var caps = Bytes(40, (28, U32(930)), (32, U32(830)));
            Assert.That(GpuHeat.Parse(perf, caps), Is.EqualTo(((double?)45.3, (double?)83, (double?)93)));
            Assert.That(GpuHeat.Parse(new byte[64], new byte[40]), Is.EqualTo(((double?)null, (double?)null, (double?)null)), "vídeo integrado responde zero");
            Assert.That(GpuHeat.Parse(null, null).Now, Is.Null);
            Assert.That(Marshal.SizeOf(typeof(Native.D3DKMT_ADAPTERINFO)), Is.EqualTo(20));
        }

        [Test]
        public void Disco_pela_consulta_de_temperatura()
        {
            byte[] Reply(params (int Index, int Temp)[] sensors) => Bytes(512, new[] { (8, I16(84)), (10, I16(77)), (12, I16(sensors.Length)) }
                .Concat(sensors.SelectMany((s, i) => new[] { (24 + i * 16, I16(s.Index)), (26 + i * 16, I16(s.Temp)) })).ToArray());
            HeatReading Read(byte[] b) { var r = HeatReading.Of(HeatKind.Nvme, "d", "SSD"); DiskHeat.Fill(r, b); return r; }
            var r = Read(Reply((0, 41), (1, 52)));
            Assert.That((r.Now, r.Warn, r.Limit), Is.EqualTo(((double?)41, 77d, 84d)), "o índice zero é o valor geral, e os limites são os do disco");
            Assert.That(Read(Reply((1, 44), (2, 52))).Now, Is.EqualTo(52), "sem valor geral, o mais quente");
            Assert.That(Read(Reply((0, -32768))).Now, Is.Null, "não informado");
            Assert.That(Read(new byte[512]).Now, Is.Null);
            Assert.That(Read(new byte[512]).Warn, Is.EqualTo(70), "sem limites do disco, os usuais");
        }

        [Test]
        public void NVMe_em_kelvin_e_SATA_pelo_SMART()
        {
            var nvme = Bytes(560, (24, I32(40)), (49, I16(273 + 38)));
            Assert.That(DiskHeat.NvmeTemperature(nvme), Is.EqualTo(38));
            Assert.That(DiskHeat.NvmeTemperature(new byte[560]), Is.Null);
            var smart = new byte[528];
            void Attribute(int slot, byte id, byte raw) { smart[18 + slot * 12] = id; smart[18 + slot * 12 + 5] = raw; }
            Attribute(0, 5, 0); Attribute(3, 190, 35); Attribute(7, 194, 36);
            Assert.That(DiskHeat.SmartTemperature(smart), Is.EqualTo(36), "o 194 vale mais que o 190");
            smart[18 + 7 * 12] = 0;
            Assert.That(DiskHeat.SmartTemperature(smart), Is.EqualTo(35));
            Assert.That(DiskHeat.SmartTemperature(new byte[528]), Is.Null);
        }

        [Test]
        public void Nome_e_barramento_do_disco()
        {
            byte[] D(string vendor, string product, int bus) => Bytes(256, (12, I32(vendor.Length > 0 ? 64 : 0)), (16, I32(96)), (28, I32(bus)), (64, System.Text.Encoding.ASCII.GetBytes(vendor)), (96, System.Text.Encoding.ASCII.GetBytes(product)));
            Assert.That(DiskHeat.Describe(D("NVMe", "INTEL SSDPEKNU080TZ     ", 17)), Is.EqualTo(("INTEL SSDPEKNU080TZ", 17)));
            Assert.That(DiskHeat.Describe(D("", "WDC WD20EZBX-00AYRA0", 11)), Is.EqualTo(("WDC WD20EZBX-00AYRA0", 11)));
            Assert.That(DiskHeat.Describe(D("SanDisk ", "Ultra", 7)), Is.EqualTo(("SanDisk Ultra", 7)));
            Assert.That(DiskHeat.Describe(new byte[8]), Is.Null);
        }

        [Test]
        public void Escolhe_o_sensor_que_representa_a_peca()
        {
            double? Pick(HeatKind k, params (string, double?)[] s) => SensorLibrary.Pick(k, s);
            Assert.That(Pick(HeatKind.Cpu, ("P-Core #1", 61), ("P-Core #1 Distance to TjMax", 39), ("CPU Package", 64), ("Core Max", 66)), Is.EqualTo(64));
            Assert.That(Pick(HeatKind.Cpu, ("Core (Tctl/Tdie)", 58), ("CCD1 (Tdie)", 63)), Is.EqualTo(58));
            Assert.That(Pick(HeatKind.Cpu, ("Core #0", 51), ("Core #1", 55), ("Core #1 Distance to TjMax", 99)), Is.EqualTo(55), "sem valor geral, o núcleo mais quente");
            Assert.That(Pick(HeatKind.Memory, ("DIMM #0", 41.5), ("Thermal Sensor High Limit", 55), ("Temperature Sensor Resolution", .25)), Is.EqualTo(41.5));
            Assert.That(Pick(HeatKind.Memory, ("Thermal Sensor High Limit", 55)), Is.Null, "limite não é leitura");
            Assert.That(Pick(HeatKind.Cpu, ("CPU Package", null), ("Core Max", 0)), Is.Null);
        }

        [Test]
        public void Linha_do_auxiliar_vai_e_volta()
        {
            var line = SensorProcess.Format(HeatKind.Cpu, "/intelcpu/0", "Intel Core i7-12700K", 52.25);
            var r = SensorProcess.Parse(line)!;
            Assert.That((r.Kind, r.Key, r.Name, r.Now), Is.EqualTo((HeatKind.Cpu, "/intelcpu/0", "Intel Core i7-12700K", (double?)52.3)).Or.EqualTo((HeatKind.Cpu, "/intelcpu/0", "Intel Core i7-12700K", (double?)52.2)));
            Assert.That(SensorProcess.Parse("Cpu Intel: nenhum sensor"), Is.Null, "conversa do auxiliar vai para o registro");
            Assert.That(SensorProcess.Parse("."), Is.Null);
        }

        [Test]
        public void Bibliotecas_de_sensores_estao_dentro_do_programa()
        {
            foreach (var name in new[] { "LibreHardwareMonitorLib", "RAMSPDToolkit-NDD", "BlackSharp.Core", "System.Memory", "System.Buffers", "System.Numerics.Vectors", "System.Runtime.CompilerServices.Unsafe" })
                Assert.That(SensorProcess.Embedded(name)?.GetName().Name, Is.EqualTo(name));
            Assert.That(SensorProcess.Embedded("Outra"), Is.Null);
            Assert.That(SensorProcess.Embedded("BlackSharp.Core"), Is.SameAs(SensorProcess.Embedded("BlackSharp.Core")), "duas cópias da mesma biblioteca não se entendem");
        }

        [Test]
        public void Explica_por_que_o_processador_nao_aparece()
        {
            HeatGap Gap(int build, bool reader, bool hold = false)
            {
                var r = new MemoryRegistry();
                if (reader) r.Set(Hive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO", "DisplayVersion", RegValue.S("2.2.0"));
                var m = new HeatMonitor(r, new WindowsVersion { Build = build }) { Hold = hold };
                m.Read();
                Assert.That(m.Items.Take(2).Select(i => i.Kind), Is.EqualTo(new[] { HeatKind.Cpu, HeatKind.Memory }), "as duas linhas aparecem sempre");
                m.Close();
                return m.Gap;
            }
            if (!Environment.Is64BitOperatingSystem)
            {
                Assert.That((Gap(26200, false), Gap(26200, true)), Is.EqualTo((HeatGap.OldWindows, HeatGap.OldWindows)), "o leitor só existe para 64 bits");
                return;
            }
            Assert.That(Gap(26200, false), Is.EqualTo(HeatGap.NeedsReader));
            Assert.That(Gap(7601, false), Is.EqualTo(HeatGap.OldWindows));
            Assert.That(Gap(17134, false), Is.EqualTo(HeatGap.OldWindows), "o leitor pede o 1809");
            Assert.That(Gap(26200, true, true), Is.EqualTo(HeatGap.NeedsReader), "no meio da instalação ainda não lê");
        }

        [Test]
        public void Leitor_antigo_conta_como_falta()
        {
            bool Has(string? version)
            {
                var r = new MemoryRegistry();
                if (version != null) r.Set(Hive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO", "DisplayVersion", RegValue.S(version));
                return SensorDriver.Installed(r);
            }
            Assert.That((Has("2.2.0.0"), Has("2.0.0"), Has("1.9.0"), Has(""), Has(null)), Is.EqualTo((true, true, false, false, false)));
        }

        [Test]
        public void Resumo_para_o_Inicio()
        {
            HeatReading R(HeatKind k, double? t) { var r = HeatReading.Of(k, k.ToString() + t, "x"); r.Now = t; return r; }
            var all = new List<HeatReading> { R(HeatKind.Memory, 40), R(HeatKind.Nvme, 41), R(HeatKind.Nvme, 47), R(HeatKind.Gpu, 45), R(HeatKind.Cpu, 52), R(HeatKind.Hdd, null) };
            Assert.That(HeatMonitor.Line(all, 2), Is.EqualTo("CPU 52 °C, GPU 45 °C"));
            Assert.That(HeatMonitor.Line(all, 9), Is.EqualTo("CPU 52 °C, GPU 45 °C, NVMe 47 °C, RAM 40 °C"));
            Assert.That(HeatMonitor.Line(new List<HeatReading>()), Is.Empty);
        }
    }

    [TestFixture]
    public class SuspicionTests
    {
        private static readonly Suspicion.Places Pc = new() { Windows = @"C:\Windows", Profile = @"C:\Users\Ana", Roaming = @"C:\Users\Ana\AppData\Roaming", Local = @"C:\Users\Ana\AppData\Local", Shared = @"C:\ProgramData", Public = @"C:\Users\Public", Temp = @"C:\Users\Ana\AppData\Local\Temp" };
        private static Oddity? Of(string path, SignState s = SignState.Unsigned) => Suspicion.Of(path, new SignInfo { State = s }, Pc);

        [TestCase(@"C:\Users\Ana\AppData\Roaming\svchost.exe")]
        [TestCase(@"C:\Program Files\Coisa\lsass.exe")]
        [TestCase(@"C:\Users\Ana\AppData\Local\scvhost\scvhost.exe")]
        [TestCase(@"C:\Coisas\svch0st.exe")]
        [TestCase(@"C:\Coisas\exp1orer.exe")]
        [TestCase(@"C:\Users\Ana\Downloads\boleto.pdf.exe")]
        [TestCase(@"C:\Users\Ana\Downloads\foto.jpg   .scr")]
        [TestCase(@"C:\$Recycle.Bin\S-1-5-21\$RABC.exe")]
        public void Muito_estranho(string path)
        {
            Assert.That(Of(path)?.Level, Is.EqualTo(Level.Critical), path);
            Assert.That(Of(path)!.Strong, "continua valendo mesmo sem antivírus acusar");
        }

        [TestCase(@"C:\Users\Ana\AppData\Local\Temp\a\b.exe")]
        [TestCase(@"C:\Windows\Temp\x.exe")]
        [TestCase(@"C:\Users\Ana\AppData\Roaming\x.exe")]
        [TestCase(@"C:\ProgramData\x.exe")]
        [TestCase(@"C:\Users\Public\Music\x.exe")]
        [TestCase(@"C:\Windows\x.exe")]
        [TestCase(@"C:\x.exe")]
        public void Para_olhar(string path)
        {
            Assert.That(Of(path)?.Level, Is.EqualTo(Level.Attention), path);
            Assert.That(Of(path, SignState.Signed), Is.Null, "assinado não é estranho");
            Assert.That(Of(path, SignState.Unknown), Is.Null, "sem resposta sobre a assinatura, não acusa");
        }

        [TestCase(@"C:\Windows\System32\svchost.exe", SignState.Microsoft)]
        [TestCase(@"C:\Windows\explorer.exe", SignState.Unknown)]
        [TestCase(@"C:\Program Files\App\service.exe", SignState.Unsigned)]
        [TestCase(@"C:\Program Files\App\host.exe", SignState.Unsigned)]
        [TestCase(@"C:\Users\Ana\AppData\Local\Programs\App\app.exe", SignState.Unsigned)]
        [TestCase(@"C:\Projetos\meu\meu.exe", SignState.Unsigned)]
        [TestCase(@"C:\Program Files\Explorer++\Explorer2.exe", SignState.Signed)]
        [TestCase(@"C:\Program Files\Leitor\leitor.pdf.viewer.exe", SignState.Unsigned)]
        public void Nada_estranho(string path, SignState s) => Assert.That(Of(path, s), Is.Null, path);

        [Test]
        public void Assinatura_quebrada_sempre_chama_atencao() => Assert.That(Of(@"C:\Program Files\App\app.exe", SignState.Broken)?.Level, Is.EqualTo(Level.Attention));

        [Test]
        public void Resultado_soma_o_VirusTotal_e_o_que_ha_de_estranho()
        {
            VtProgram P(Oddity? odd, VtState state, int? hits = null, SignState sign = SignState.Unsigned) => new() { Odd = odd, State = state, Sign = new SignInfo { State = sign }, Report = state != VtState.Done ? null : new VtReport { Known = hits != null, Malicious = hits ?? 0, Engines = 70 } };
            var weak = new Oddity(Level.Attention, "pasta", false);
            var strong = new Oddity(Level.Critical, "nome", true);
            Assert.That(P(weak, VtState.Done, 0).Level, Is.EqualTo(Level.Ok), "setenta antivírus conhecem e nenhum acusa");
            Assert.That(P(weak, VtState.Done).Level, Is.EqualTo(Level.Attention), "ninguém conhece: o sinal continua");
            Assert.That(P(weak, VtState.Done, 20).Level, Is.EqualTo(Level.Critical));
            Assert.That(P(strong, VtState.Done, 0).Level, Is.EqualTo(Level.Critical));
            Assert.That(P(strong, VtState.Done, 2).Level, Is.EqualTo(Level.Critical));
            Assert.That(P(weak, VtState.Waiting).Level, Is.EqualTo(Level.Attention), "o que é estranho já aparece antes da internet");
            Assert.That((P(null, VtState.Local, null, SignState.Signed).Level, P(null, VtState.Local).Level), Is.EqualTo(((Level?)Level.Ok, (Level?)Level.Info)));
        }
    }
}
