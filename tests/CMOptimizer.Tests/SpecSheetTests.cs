using System;
using System.Linq;
using System.Text;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    [TestFixture]
    public class SpecSheetTests
    {
        private static string[] Lines(string text) =>
            text.TrimEnd('\r', '\n').Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);

        private static SpecData Desktop() => new()
        {
            CpuModel = "Intel Core i5-8400",
            CpuSocket = "LGA1151",
            Gpus =
            {
                new SpecGpu { Name = "NVIDIA GeForce GTX 1660", Maker = "Gigabyte", MemoryBytes = 6L << 30, Own = true },
                new SpecGpu { Name = "Intel UHD Graphics 630", Own = false }
            },
            BoardMaker = "ASUS",
            BoardModel = "PRIME B360M-A",
            RamSlots = 4,
            Ram =
            {
                new SpecRam { Maker = "Kingston", CapacityBytes = 8L << 30, Type = "DDR4", Mhz = 2666, Serial = "12345678" },
                new SpecRam { Maker = "Crucial", CapacityBytes = 8L << 30, Type = "DDR4", Mhz = 2666, Serial = "ABCD1234" }
            },
            Disks =
            {
                new SpecDisk
                {
                    Model = "Samsung SSD 970 EVO 500GB", Maker = "Samsung", Kind = "NVMe", SizeBytes = 500107862016,
                    HealthPct = 98, HealthWord = "saudável", TempC = 38, UsedBytes = 120L << 30, FreeBytes = 346L << 30,
                    Hours = 10000, WrittenBytes = 15L << 40, WrittenApprox = false, StartStop = 1203
                }
            },
            WindowsName = "Windows 10 Pro 22H2",
            WindowsVersion = "19045.3803",
            Uefi = true,
            SecureBoot = true,
            TpmVersion = "2.0",
            Win11 = "Apto ao Windows 11",
            OemKey = "ABCDE-FGH1J-KLMN2-PQRST-UVWX3"
        };

        [Test]
        public void Ficha_completa_de_desktop_sai_linha_a_linha_como_na_ordem_de_servico()
        {
            var expected = new[]
            {
                "Check List",
                "",
                "X Processador: Intel Core i5-8400 | Socket LGA1151",
                "X Placa de Vídeo: (Marca: Gigabyte) (Modelo: NVIDIA GeForce GTX 1660) 6 GB",
                "X Placa de Vídeo Integrada: (Modelo: Intel UHD Graphics 630)",
                "X Placa Mãe: (Marca: ASUS) (Modelo: PRIME B360M-A) | 4 Slots de memória ram",
                "X Memória RAM: (Marca: Kingston) 8 GB DDR4 2666MHz Serial Number: 12345678 + (Marca: Crucial) 8 GB DDR4 2666MHz Serial Number: ABCD1234",
                "X Armazenamento NVMe: ((Marca: Samsung) (Modelo: Samsung SSD 970 EVO 500GB) 466 GB | Saúde 98% (saudável) | Temperatura 38°C | 120 GB Usados | 346 GB Livres | Tempo Ligado: 416 dias, 16 horas | Gravação na vida toda 15,0 TB | Inícios/paradas: 1.203)",
                "X Bateria 3V: _____ (medir com multímetro)",
                "X Sistema Operacional: Windows 10 Pro 22H2 | Versão 19045.3803 | UEFI, Secure Boot ligado",
                "X Fonte: (Marca: _____) | (Modelo: _____) | ____W (etiqueta)",
                "Extras: TPM 2.0 | Apto ao Windows 11 | Chave OEM na placa: sim"
            };
            Assert.That(Lines(SpecSheet.Text(Desktop())), Is.EqualTo(expected));
        }

        [Test]
        public void Modelo_de_notebook_lista_os_itens_fisicos_em_branco_e_aproveita_a_linha_da_bateria()
        {
            var d = new SpecData { IsLaptop = true, BatteryLine = "87% da capacidade de fábrica" };
            var expected = new[]
            {
                "Notebook",
                "",
                "Tela: _____",
                "Câmera: _____",
                "Som Alto-falante: _____",
                "Som Fone de ouvido P2: _____",
                "Som Microfone P2: _____",
                "USB: _____",
                "Saída de Vídeo VGA: _____",
                "Saída de Vídeo HDMI: _____",
                "Teclado: _____",
                "Touchpad: _____",
                "Saída de Cabo de Rede: _____",
                "Wi-Fi: _____",
                "Bluetooth: _____",
                "Bateria: 87% da capacidade de fábrica",
                "Bateria estufada?: _____"
            };
            Assert.That(Lines(SpecSheet.NotebookText(d)), Is.EqualTo(expected));
            Assert.That(Lines(SpecSheet.NotebookText(new SpecData())), Does.Contain("Bateria: _____"), "sem linha pronta, fica em branco");
        }

        [Test]
        public void Fabricante_da_placa_de_video_vem_do_vendor_do_subsystem()
        {
            Assert.That(SpecSheet.GpuMaker(@"PCI\VEN_10DE&DEV_1F82&SUBSYS_86C91043&REV_A1"), Is.EqualTo("ASUS"));
            Assert.That(SpecSheet.GpuMaker(@"PCI\VEN_10DE&DEV_2184&SUBSYS_37901462&REV_A1"), Is.EqualTo("MSI"));
            Assert.That(SpecSheet.GpuMaker(@"PCI\VEN_10DE&DEV_2184&SUBSYS_1234ABCD&REV_A1"), Is.EqualTo(""), "vendor fora do mapa fica vazio");
            Assert.That(SpecSheet.GpuMaker("ROOT\\BASICDISPLAY\\0000"), Is.EqualTo(""), "sem SUBSYS não tem como saber");
        }

        [Test]
        public void Fabricante_da_memoria_traduz_codigo_jedec_e_respeita_texto_de_verdade()
        {
            Assert.That(SpecSheet.RamMaker("859B"), Is.EqualTo("Crucial"));
            Assert.That(SpecSheet.RamMaker("04CD"), Is.EqualTo("G.Skill"));
            Assert.That(SpecSheet.RamMaker("00AD"), Is.EqualTo("SK Hynix"));
            Assert.That(SpecSheet.RamMaker("Kingston"), Is.EqualTo("Kingston"));
            Assert.That(SpecSheet.RamMaker("Unknown"), Is.EqualTo(""), "texto de enchimento não é marca");
        }

        [Test]
        public void Marca_do_disco_sai_do_modelo_ou_fica_a_primeira_palavra()
        {
            Assert.That(SpecSheet.DiskMaker("Samsung SSD 860 EVO 250GB"), Is.EqualTo("Samsung"));
            Assert.That(SpecSheet.DiskMaker("KINGSTON SA400S37240G"), Is.EqualTo("Kingston"));
            Assert.That(SpecSheet.DiskMaker("WDC WD10EZEX-08WN4A0"), Is.EqualTo("WD"));
            Assert.That(SpecSheet.DiskMaker("GUDGA GVY512"), Is.EqualTo("GUDGA"), "marca desconhecida fica a primeira palavra");
        }

        [Test]
        public void Veredito_do_windows_11_cobre_apto_sem_tpm_cpu_antiga_e_caso_de_conferir()
        {
            Assert.That(SpecSheet.Win11Verdict("2.0", true, true, 8L << 30, "Intel Core i5-8400"), Is.EqualTo("Apto ao Windows 11"));
            Assert.That(SpecSheet.Win11Verdict("", true, true, 8L << 30, "Intel Core i5-8400"), Is.EqualTo("Não apto ao Windows 11 (sem TPM 2.0)"));
            Assert.That(SpecSheet.Win11Verdict("1.2", true, null, 8L << 30, "Intel Core i5-8400"), Is.EqualTo("Não apto ao Windows 11 (TPM 1.2, precisa do 2.0)"));
            Assert.That(SpecSheet.Win11Verdict("2.0", true, true, 8L << 30, "Intel Core i7-7700"), Is.EqualTo("Não apto ao Windows 11 (processador fora da lista da Microsoft)"));
            Assert.That(SpecSheet.Win11Verdict("2.0", true, true, 16L << 30, "AMD Ryzen 5 1600"), Is.EqualTo("Não apto ao Windows 11 (processador fora da lista da Microsoft)"));
            Assert.That(SpecSheet.Win11Verdict("2.0", true, true, 16L << 30, "AMD Ryzen 5 2600"), Is.EqualTo("Apto ao Windows 11"));
            Assert.That(SpecSheet.Win11Verdict("2.0", true, true, 8L << 30, "Intel Xeon E5-2680 v4"), Is.EqualTo("Conferir CPU na lista da Microsoft"));
            Assert.That(SpecSheet.Win11Verdict("", null, null, 0, ""), Is.EqualTo(""), "sem dado nenhum, sem veredito");
        }

        [Test]
        public void Chave_oem_e_achada_no_meio_dos_bytes_da_tabela()
        {
            var header = Enumerable.Repeat((byte)0x01, 52).ToArray(); // cabeçalho e metadados: lixo binário
            var table = header.Concat(Encoding.ASCII.GetBytes("ABCDE-FGH1J-KLMN2-PQRST-UVWX3")).ToArray();
            Assert.That(SpecSheet.OemKeyFrom(table), Is.EqualTo("ABCDE-FGH1J-KLMN2-PQRST-UVWX3"));
            Assert.That(SpecSheet.OemKeyFrom(Encoding.ASCII.GetBytes("tabela sem chave nenhuma")), Is.EqualTo(""));
            Assert.That(SpecSheet.OemKeyFrom(new byte[0]), Is.EqualTo(""));
        }

        [Test]
        public void Linhas_por_item_somem_sem_itens_e_linhas_fixas_viram_tracos()
        {
            var d = new SpecData { CpuModel = "Intel Core i3-6100" };
            var text = SpecSheet.Text(d);
            Assert.That(text, Does.Not.Contain("Placa de Vídeo"), "sem GPU, nem dedicada nem integrada");
            Assert.That(text, Does.Not.Contain("Armazenamento"), "discos chegam de fora; sem eles, sem linha");
            Assert.That(text, Does.Not.Contain("Extras:"), "sem TPM, veredito nem chave OEM");
            Assert.That(text, Does.Not.Contain("BitLocker"));
            Assert.That(text, Does.Contain("X Processador: Intel Core i3-6100" + Environment.NewLine), "sem soquete, a linha fica só com o modelo");
            Assert.That(text, Does.Contain("X Placa Mãe: _____"));
            Assert.That(text, Does.Contain("X Memória RAM: _____"));
            Assert.That(text, Does.Contain("X Sistema Operacional: _____"));
        }

        [Test]
        public void Gpu_dedicada_sem_marca_reconhecida_omite_o_parentese_de_marca()
        {
            var d = new SpecData { Gpus = { new SpecGpu { Name = "AMD Radeon RX 550", MemoryBytes = 4L << 30, Own = true } } };
            var text = SpecSheet.Text(d);
            Assert.That(text, Does.Contain("X Placa de Vídeo: (Modelo: AMD Radeon RX 550) 4 GB"));
            Assert.That(text, Does.Not.Contain("(Marca: )"));
        }

        [Test]
        public void Disco_sem_percentual_de_saude_mostra_so_a_palavra()
        {
            var d = new SpecData { Disks = { new SpecDisk { Model = "WD Blue 1TB", Maker = "WD", Kind = "HD", SizeBytes = 1000204886016, HealthWord = "saudável" } } };
            Assert.That(SpecSheet.Text(d), Does.Contain("X Armazenamento HD: ((Marca: WD) (Modelo: WD Blue 1TB) 932 GB | Saúde: saudável)"));
        }

        [Test]
        public void Linha_do_disco_no_formato_do_hd_sentinel_com_tudo_preenchido()
        {
            var d = new SpecData
            {
                Disks =
                {
                    new SpecDisk
                    {
                        Model = "SA400S37240G", Maker = "Kingston", Kind = "SSD", SizeBytes = 240L << 30,
                        HealthPct = 94, HealthWord = "saudável", TempC = 34, UsedBytes = 120L << 30, FreeBytes = 103L << 30,
                        Hours = 123 * 24 + 7, WrittenBytes = 15L << 40, WrittenApprox = true, StartStop = 3482
                    }
                }
            };
            Assert.That(SpecSheet.Text(d), Does.Contain(
                "X Armazenamento SSD: ((Marca: Kingston) (Modelo: SA400S37240G) 240 GB | Saúde 94% (saudável) | " +
                "Temperatura 34°C | 120 GB Usados | 103 GB Livres | Tempo Ligado: 123 dias, 7 horas | " +
                "Gravação na vida toda 15,0 TB (aprox.) | Inícios/paradas: 3.482)"),
                "o % da vida restante sai uma vez só, na Saúde");
        }

        [Test]
        public void Hd_com_menos_de_um_dia_ligado_imprime_so_as_horas()
        {
            var d = new SpecData
            {
                Disks =
                {
                    new SpecDisk
                    {
                        Model = "WD10EZEX", Maker = "WD", Kind = "HD", SizeBytes = 1000204886016,
                        HealthWord = "atenção", TempC = 41, Hours = 12, StartStop = 9541
                    }
                }
            };
            Assert.That(SpecSheet.Text(d), Does.Contain(
                "X Armazenamento HD: ((Marca: WD) (Modelo: WD10EZEX) 932 GB | Saúde: atenção | Temperatura 41°C | " +
                "Tempo Ligado: 12 horas | Inícios/paradas: 9.541)"));
        }

        [Test]
        public void Disco_quase_vazio_nao_deixa_separador_orfao()
        {
            var d = new SpecData { Disks = { new SpecDisk { Model = "SSD Genérico", Kind = "SSD" } } };
            Assert.That(SpecSheet.Text(d), Does.Contain("X Armazenamento SSD: ((Modelo: SSD Genérico))" + Environment.NewLine));
            Assert.That(SpecSheet.Text(new SpecData { Disks = { new SpecDisk() } }),
                Does.Contain("X Armazenamento: _____" + Environment.NewLine), "sem dado nenhum, tracinhos sem parênteses vazios");
        }

        [Test]
        public void Linha_da_fonte_ganha_o_selo_so_quando_preenchido()
        {
            var d = new SpecData { PsuMaker = "Corsair", PsuModel = "RM650", PsuWatts = "650", PsuSeal = "80 Plus Gold" };
            Assert.That(SpecSheet.Text(d), Does.Contain(
                "X Fonte: (Marca: Corsair) | (Modelo: RM650) | 650W (etiqueta) | (Selo: 80 Plus Gold)" + Environment.NewLine));
            Assert.That(SpecSheet.Text(new SpecData()), Does.Contain(
                "X Fonte: (Marca: _____) | (Modelo: _____) | ____W (etiqueta)" + Environment.NewLine), "sem selo, a linha fica como era");
        }

        [Test]
        public void Bitlocker_e_bateria_entram_quando_preenchidas_por_fora()
        {
            var d = new SpecData { BitLockerLine = "Ligado na unidade C:", BatteryLine = "78% da capacidade de fábrica" };
            var text = SpecSheet.Text(d);
            Assert.That(text, Does.Contain("X BitLocker: Ligado na unidade C:"));
            Assert.That(text, Does.Contain("X Bateria: 78% da capacidade de fábrica"));
        }

        [Test]
        public void Sistema_legacy_sem_secure_boot_mostra_so_legacy()
        {
            var d = new SpecData { WindowsName = "Windows 7 Professional", Uefi = false };
            Assert.That(SpecSheet.Text(d), Does.Contain("X Sistema Operacional: Windows 7 Professional | Legacy" + Environment.NewLine));
        }
    }
}
