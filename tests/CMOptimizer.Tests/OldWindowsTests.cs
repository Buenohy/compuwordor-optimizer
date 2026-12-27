using System;
using System.Linq;
using CMOptimizer.Core;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    /// <summary>O que muda no Windows 7 e no 8.1: nada pode depender de recursos que eles não têm.</summary>
    [TestFixture]
    public class OldWindowsTests
    {
        private static readonly WindowsVersion Win7 = TweakTests.Win7, Win81 = TweakTests.Win81, Win10 = new() { Build = 19045 }, Win11 = new() { Build = 26200, Revision = 9278 };
        private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run", Kept = @"Software\CMOptimizer\InicializacaoDesligada\Run";

        [Test]
        public void Ajustes_do_Windows_7_sao_so_os_que_ele_entende()
        {
            var s = new TweakService(new MemoryRegistry(), new ChangeHistory(new MemoryRegistry(), null), Win7);
            Assert.That(s.All.Select(t => t.Id), Is.EquivalentTo(new[] { "precisao-ponteiro", "teclas-aderencia", "plano-energia", "animacoes", "hibernacao", "agrupar", "extensoes", "ocultos",
                "reserva-multimidia", "primeiro-plano", "suspensao-usb", "trim", "limite-multimidia", "energia-rede", "ethernet-verde", "agrupar-pacotes", "confirmar-pacotes" }));
            Assert.That(s.Groups.Select(g => g.Id), Is.EqualTo(new[] { "jogos", "desempenho", "conexao", "barra", "explorador" }), "grupo vazio não vira aba");
            var s81 = new TweakService(new MemoryRegistry(), new ChangeHistory(new MemoryRegistry(), null), Win81);
            Assert.That(s81.All.Select(t => t.Id), Does.Contain("inicializacao-rapida").And.Not.Contain("pesquisa-web"));
        }

        [Test]
        public void Do_Windows_10_em_diante_todos_os_grupos_continuam()
        {
            foreach (var v in new[] { Win10, Win11 })
                Assert.That(new TweakService(new MemoryRegistry(), new ChangeHistory(new MemoryRegistry(), null), v).Groups, Is.EqualTo(TweakCatalog.Groups));
        }

        [TestCase(Hive.CurrentUser)]
        [TestCase(Hive.LocalMachine)]
        public void Inicializacao_no_Windows_7_guarda_o_comando_e_devolve_igual(Hive hive)
        {
            var r = new MemoryRegistry();
            var command = RegValue.S("\"C:\\Program Files\\Meu App\\app.exe\" /min");
            r.Set(hive, Run, "Meu App", command);
            var h = new ChangeHistory(r, null);
            var s = new StartupService(r, h, Win7);
            StartupItem Mine() => s.Apps().Single(i => i.ValueName == "Meu App");

            Assert.That(Mine().Enabled);
            s.SetEnabled(Mine(), false);
            Assert.That(r.Get(hive, Run, "Meu App"), Is.Null, "o Windows 7 abre tudo que estiver em Run");
            Assert.That(r.Get(hive, Kept, "Meu App"), Is.EqualTo(command));
            Assert.That((Mine().Enabled, Mine().Command), Is.EqualTo((false, "\"C:\\Program Files\\Meu App\\app.exe\" /min")), "continua na lista, desligado");

            s.SetEnabled(Mine(), true);
            Assert.That(r.Get(hive, Run, "Meu App"), Is.EqualTo(command));
            Assert.That(r.ValueNames(hive, Kept), Is.Empty);
            Assert.That(h.Records, Is.Empty, "voltou ao original: nada para desfazer");

            s.SetEnabled(Mine(), false);
            Assert.That(h.UndoAll(), Is.Empty);
            Assert.That(r.Get(hive, Run, "Meu App"), Is.EqualTo(command));
            Assert.That(Mine().Enabled);
        }

        [Test]
        public void Programa_que_se_registra_de_novo_aparece_uma_vez_so()
        {
            var r = new MemoryRegistry();
            r.Set(Hive.CurrentUser, Run, "Teimoso", RegValue.S("C:\\a.exe"));
            var s = new StartupService(r, new ChangeHistory(r, null), Win7);
            s.SetEnabled(s.Apps().Single(i => i.ValueName == "Teimoso"), false);
            r.Set(Hive.CurrentUser, Run, "Teimoso", RegValue.S("C:\\b.exe"));
            var item = s.Apps().Single(i => i.ValueName == "Teimoso");
            Assert.That((item.Enabled, item.Command), Is.EqualTo((true, "C:\\b.exe")));
        }

        [Test]
        public void Reparos_e_verificacoes_seguem_o_que_cada_Windows_oferece()
        {
            string[] Jobs(WindowsVersion v) => RepairService.Jobs(v).Select(j => j.Id).ToArray();
            Assert.That(Jobs(Win7), Does.Contain("sfc").And.Contain("chkdsk").And.Not.Contain("dism").And.Not.Contain("loja"));
            Assert.That(Jobs(Win81), Does.Contain("dism").And.Not.Contain("loja"));
            Assert.That(Jobs(Win11), Does.Contain("dism").And.Contain("loja"));
            Assert.That(SystemChecks.For(Win7).Select(c => c.Id), Is.EqualTo(new[] { "sfc" }));
            Assert.That(SystemChecks.For(Win11).Length, Is.EqualTo(3));
        }

        [Test]
        public void Ferramentas_do_Windows_7_tem_sempre_como_abrir()
        {
            var tools = ToolCatalog.Build(Win7).SelectMany(g => g.Items).ToList();
            Assert.That(tools.Where(t => t.BuiltIn == null && t.Targets.All(x => x.StartsWith("ms-"))), Is.Empty);
            Assert.That(tools.Select(t => t.BuiltIn), Does.Not.Contain("ocr"), "o leitor de texto vem do Windows 10");
        }

        [TestCase("ms-settings:windowsupdate", "control.exe", "/name Microsoft.WindowsUpdate")]
        [TestCase("ms-settings:taskbar", "control.exe", "/name Microsoft.TaskbarAndStartMenu")]
        [TestCase("ms-settings:remotedesktop", "SystemPropertiesRemote.exe", "")]
        [TestCase("windowsdefender://network", "control.exe", "firewall.cpl")]
        [TestCase("windowsdefender://threat", "control.exe", "/name Microsoft.ActionCenter")]
        [TestCase("ms-settings:qualquer-outra", "control.exe", "")]
        public void Telas_de_Configuracoes_viram_Painel_de_Controle(string uri, string target, string args)
        {
            Assert.That(ControlPanel.Translate(uri, Win7), Is.EqualTo((target, args)));
            Assert.That(ControlPanel.Translate(uri, Win10), Is.Null);
        }

        [Test]
        public void Programas_e_sites_nao_sao_traduzidos()
        {
            foreach (var t in new[] { "https://www.compuword.com.br", "notepad.exe", @"C:\pasta" }) Assert.That(ControlPanel.Translate(t, Win7), Is.Null);
        }

        [Test]
        public void DNS_pelo_netsh_troca_e_volta_ao_automatico()
        {
            Assert.That(NetworkService.NetshDns(11, "1.1.1.1,1.0.0.1,2606:4700:4700::1111"), Is.EqualTo(new[]
            {
                "interface ipv4 set dnsservers name=11 source=dhcp",
                "interface ipv4 set dnsservers name=11 source=static address=1.1.1.1 validate=no",
                "interface ipv4 add dnsservers name=11 address=1.0.0.1 index=2 validate=no",
                "interface ipv6 set dnsservers name=11 source=dhcp",
                "interface ipv6 set dnsservers name=11 source=static address=2606:4700:4700::1111 validate=no"
            }));
            Assert.That(NetworkService.NetshDns(11, "").Count, Is.EqualTo(2));
            Assert.That(NetworkService.NetshDns(11, "1.1.1.1 & calc"), Has.Count.EqualTo(2), "só endereço IP de verdade entra no comando");
        }
    }
}
