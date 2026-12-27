using System;
using System.Collections.Generic;
using System.Linq;
using CMOptimizer.Core;
using CMOptimizer.Services;
using NUnit.Framework;

namespace CMOptimizer.Tests
{
    [TestFixture]
    public class TweakTests
    {
        private static readonly WindowsVersion New = new() { Build = 26200, Revision = 9278, Release = "25H2" };
        private static readonly WindowsVersion Old11 = new() { Build = 26100, Revision = 4000, Release = "24H2" };
        private static readonly WindowsVersion Win10 = new() { Build = 19045, Revision = 5000, Release = "22H2" };
        internal static readonly WindowsVersion Win81 = new() { Build = 9600, Edition = "Windows 8.1 Pro" }, Win7 = new() { Build = 7601, Edition = "Windows 7 Professional" };
        public static readonly WindowsVersion[] Versions = { New, Old11, Win10, Win81, Win7 };

        private const string Search = @"Software\Microsoft\Windows\CurrentVersion\SearchSettings";

        private const string Nic = "{11111111-2222-3333-4444-555555555555}", NicClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";

        [TearDown] public void SoltaPlaca() => TweakCatalog.NicForTests = null;

        private static (MemoryRegistry Reg, ChangeHistory History, TweakService Service) Make(WindowsVersion v)
        {
            var r = new MemoryRegistry();
            // Uma placa de rede e os serviços que alguns ajustes procuram.
            TweakCatalog.NicForTests = () => Nic;
            r.Set(Hive.LocalMachine, NicClass + @"\0003", "NetCfgInstanceId", RegValue.S(Nic));
            r.Set(Hive.LocalMachine, NicClass + @"\0003", "*EEE", RegValue.S("1"));
            r.Set(Hive.LocalMachine, NicClass + @"\0003", "*InterruptModeration", RegValue.S("1"));
            r.Set(Hive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\DiagTrack", "Start", RegValue.D(2));
            r.Set(Hive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\MapsBroker", "Start", RegValue.D(2));
            var h = new ChangeHistory(r, null);
            return (r, h, new TweakService(r, h, v));
        }

        private static List<string> Dump(MemoryRegistry r)
        {
            var list = new List<string>();
            void Walk(Hive h, string p)
            {
                foreach (var v in r.ValueNames(h, p)) list.Add($"{h}\\{p}!{v}={r.Get(h, p, v)}");
                foreach (var s in r.SubKeys(h, p)) Walk(h, p.Length == 0 ? s : p + "\\" + s);
            }
            foreach (Hive h in Enum.GetValues(typeof(Hive)))
                foreach (var root in new[] { "Software", "SYSTEM", "Control Panel", "System", "S-1-5-20" }) Walk(h, root);
            return list.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.Ordinal).ToList();
        }

        /// <summary>Ajustes que só mexem no Registro; os outros chamam o Windows e não rodam em memória.</summary>
        private static IEnumerable<ToggleTweak> Toggles(TweakService s) =>
            s.All.OfType<ToggleTweak>().Where(t => t.Id is not ("animacoes" or "hibernacao" or "suspensao-usb" or "compressao-memoria"));

        [TestCaseSource(nameof(Versions))]
        public void Cada_ajuste_liga_desliga_e_volta_ao_original(WindowsVersion v)
        {
            var (r, h, s) = Make(v);
            foreach (var t in Toggles(s))
            {
                t.After = null; // nada de avisar o Windows durante o teste
                var before = Dump(r);
                foreach (var on in new[] { true, false, true, false })
                {
                    s.Set(t, on);
                    Assert.That(t.Read(r), Is.EqualTo(on ? TweakState.On : TweakState.Off), $"{t.Id} deveria ler {(on ? "ligado" : "desligado")}");
                }
                Assert.That(h.UndoAll(), Is.Empty);
                Assert.That(Dump(r), Is.EqualTo(before), t.Id + " não voltou ao original");
            }
        }

        [TestCaseSource(nameof(Versions))]
        public void Desfazer_devolve_valores_que_a_pessoa_ja_tinha(WindowsVersion v)
        {
            var (r, h, s) = Make(v);
            foreach (var t in Toggles(s)) { t.After = null; h.Apply("antes", "antes", tx => t.Write(tx, false)); }
            foreach (var x in h.Records) h.Forget(x.Id);
            var before = Dump(r);
            foreach (var t in Toggles(s)) s.Set(t, true);
            h.UndoAll();
            Assert.That(Dump(r), Is.EqualTo(before));
        }

        /// <summary>Alguns ajustes moram no mesmo valor do Registro: um não pode passar por mudança do outro, nem levar o outro junto ao desfazer.</summary>
        [TestCaseSource(nameof(Versions))]
        public void Desfazer_em_qualquer_ordem_volta_ao_original(WindowsVersion v)
        {
            for (int seed = 0; seed < 12; seed++)
            {
                var (r, h, s) = Make(v);
                var dice = new Random(seed);
                if (seed % 3 == 1) r.Set(Hive.CurrentUser, @"Software\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings", RegValue.S("AutoHDREnable=1;VRROptimizeEnable=0;"));
                if (seed % 3 == 2) foreach (var t in Toggles(s)) { t.After = null; h.Apply("antes", "antes", tx => t.Write(tx, dice.Next(2) == 0)); }
                foreach (var x in h.Records) h.Forget(x.Id);
                var before = Dump(r);
                var state = new Dictionary<string, TweakState>();
                foreach (var t in Toggles(s).OrderBy(_ => dice.Next()).Concat(Toggles(s).OrderBy(_ => dice.Next()).Take(12)).ToList())
                {
                    t.After = null;
                    s.Set(t, dice.Next(3) > 0);
                    state[t.Id] = t.Read(r);
                }
                Assert.That(h.Drifted().Select(x => x.Source), Is.Empty, "ninguém de fora mexeu em nada");
                foreach (var x in h.Records.OrderBy(_ => dice.Next()).ToList())
                {
                    h.Undo(x.Id);
                    state.Remove(x.Source.Substring("ajuste:".Length));
                    Assert.That(h.Drifted().Select(d => d.Source), Is.Empty, "depois de desfazer " + x.Title);
                    foreach (var left in h.Records.Select(d => d.Source.Substring("ajuste:".Length)))
                        Assert.That(s.Toggle(left)!.Read(r), Is.EqualTo(state[left]), $"{left} mudou quando {x.Title} foi desfeito (semente {seed})");
                }
                Assert.That(Dump(r), Is.EqualTo(before), "semente " + seed);
            }
        }

        [Test]
        public void Troca_de_fora_no_texto_do_DirectX_acusa_so_o_ajuste_certo()
        {
            const string key = @"Software\Microsoft\DirectX\UserGpuPreferences", name = "DirectXUserGlobalSettings";
            var (r, h, s) = Make(New);
            s.Set(s.Toggle("jogos-janela")!, true);
            s.Set(s.Toggle("taxa-variavel")!, true);
            r.Set(Hive.CurrentUser, key, name, RegValue.S("VRROptimizeEnable=0;AutoHDREnable=1;SwapEffectUpgradeEnable=1;"));
            var d = h.Drifted().Single();
            Assert.That(d.Source, Is.EqualTo("ajuste:taxa-variavel"));
            h.Reapply(d.Id);
            Assert.That(r.GetText(Hive.CurrentUser, key, name), Is.EqualTo("VRROptimizeEnable=1;AutoHDREnable=1;SwapEffectUpgradeEnable=1;"));
            h.Undo(h.Records.Single(x => x.Source == "ajuste:jogos-janela").Id);
            Assert.That(r.GetText(Hive.CurrentUser, key, name), Is.EqualTo("VRROptimizeEnable=1;AutoHDREnable=1;"));
            h.UndoAll();
            Assert.That(r.GetText(Hive.CurrentUser, key, name), Is.EqualTo("AutoHDREnable=1;"), "o que veio de fora fica");
        }

        [TestCaseSource(nameof(Versions))]
        public void Escolhas_leem_o_que_gravam(WindowsVersion v)
        {
            var (r, h, s) = Make(v);
            foreach (var t in s.All.OfType<ChoiceTweak>().Where(t => t.Id != "plano-energia"))
            {
                t.After = null;
                Assert.That(t.Read(r), Is.GreaterThanOrEqualTo(0), t.Id + " sem valor padrão");
                for (int i = 0; i < t.Options().Count; i++) { s.Set(t, i); Assert.That(t.Read(r), Is.EqualTo(i), t.Id); }
            }
        }

        [Test]
        public void Bing_usa_a_chave_nova_quando_o_Windows_tem()
        {
            var (r, _, s) = Make(New);
            var t = s.All.OfType<ToggleTweak>().Single(x => x.Id == "pesquisa-web");
            t.After = null;
            Assert.That(t.NeedsAdmin, Is.False);
            s.Set(t, false);
            Assert.That(r.GetInt(Hive.CurrentUser, Search, "IsWebSuggestionsEnabled"), Is.EqualTo(0));
            Assert.That(r.KeyExists(Hive.CurrentUser, @"Software\Policies\Microsoft\Windows\Explorer"), Is.False);
        }

        [Test]
        public void Bing_usa_a_politica_nos_Windows_mais_antigos()
        {
            foreach (var v in new[] { Old11, Win10 })
            {
                var (r, _, s) = Make(v);
                var t = s.All.OfType<ToggleTweak>().Single(x => x.Id == "pesquisa-web");
                t.After = null;
                Assert.That(t.NeedsAdmin, "chaves de política pedem administrador");
                s.Set(t, false);
                Assert.That(r.GetInt(Hive.CurrentUser, @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions"), Is.EqualTo(1));
                Assert.That(s.All.Any(x => x.Id == "pesquisa-loja"), Is.False, "a chave da Store não existe nessa versão");
            }
        }

        [TestCase(26100, 9277, false)] [TestCase(26100, 9278, true)] [TestCase(26200, 9300, true)] [TestCase(26300, 1, true)]
        [TestCase(28000, 3085, false)] [TestCase(28000, 3086, true)] [TestCase(22631, 9999, false)] [TestCase(19045, 6000, false)]
        public void Versao_com_as_chaves_da_pesquisa(int build, int rev, bool has) =>
            Assert.That(new WindowsVersion { Build = build, Revision = rev }.HasSearchSuggestionSwitches, Is.EqualTo(has));

        [Test]
        public void Jogos_em_janela_nao_apaga_as_outras_opcoes_do_DirectX()
        {
            const string key = @"Software\Microsoft\DirectX\UserGpuPreferences";
            var (r, h, s) = Make(New);
            r.Set(Hive.CurrentUser, key, "DirectXUserGlobalSettings", RegValue.S("AutoHDREnable=1;VRROptimizeEnable=0;SwapEffectUpgradeEnable=0;"));
            s.Set(s.All.OfType<ToggleTweak>().Single(t => t.Id == "jogos-janela"), true);
            var text = r.GetText(Hive.CurrentUser, key, "DirectXUserGlobalSettings");
            Assert.That(text, Is.EqualTo("AutoHDREnable=1;VRROptimizeEnable=0;SwapEffectUpgradeEnable=1;"));
            h.UndoAll();
            Assert.That(r.GetText(Hive.CurrentUser, key, "DirectXUserGlobalSettings"), Is.EqualTo("AutoHDREnable=1;VRROptimizeEnable=0;SwapEffectUpgradeEnable=0;"));
        }

        [Test]
        public void Dois_ajustes_no_mesmo_texto_do_DirectX_desfazem_em_ordem()
        {
            const string key = @"Software\Microsoft\DirectX\UserGpuPreferences";
            var (r, h, s) = Make(New);
            foreach (var id in new[] { "jogos-janela", "taxa-variavel" }) s.Set(s.All.OfType<ToggleTweak>().Single(t => t.Id == id), true);
            Assert.That(r.GetText(Hive.CurrentUser, key, "DirectXUserGlobalSettings"), Is.EqualTo("SwapEffectUpgradeEnable=1;VRROptimizeEnable=1;"));
            h.UndoAll();
            Assert.That(r.KeyExists(Hive.CurrentUser, key), Is.False);
        }

        [Test]
        public void Nenhum_ajuste_enfraquece_a_seguranca()
        {
            var words = new[] { "Defender", "SmartScreen", "EnableLUA", "ConsentPrompt", "Firewall", "DeviceGuard", "HypervisorEnforced", "SecureBoot", "DisableAntiSpyware", "wuauserv" };
            foreach (var v in Versions)
                foreach (var t in Make(v).Service.All.OfType<ToggleTweak>())
                    foreach (var x in t.Values)
                        foreach (var w in words) Assert.That((x.Path + "\\" + x.Name).IndexOf(w, StringComparison.OrdinalIgnoreCase), Is.LessThan(0), $"{t.Id}: {x.Path}");
        }

        [Test]
        public void Todo_ajuste_tem_texto_e_grupo_validos()
        {
            foreach (var v in Versions)
            {
                var all = Make(v).Service.All;
                Assert.That(all.Select(t => t.Id), Is.Unique);
                foreach (var t in all)
                {
                    Assert.That(TweakCatalog.Groups.Any(g => g.Id == t.Group), t.Id);
                    Assert.That(t.Title, Is.Not.Empty); Assert.That(t.Description, Is.Not.Empty, t.Id);
                }
            }
        }

        [Test]
        public void Barra_volta_ao_padrao_e_da_para_desfazer()
        {
            const string adv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
            var r = new MemoryRegistry();
            r.Set(Hive.CurrentUser, adv, "TaskbarAl", RegValue.D(0));
            r.Set(Hive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Search", "SearchboxTaskbarMode", RegValue.D(0));
            Assert.That(TaskbarRepair.Changed(r, New).Select(c => c.Title), Is.SupersetOf(new[] { "Posição dos ícones", "Pesquisa" }));
            var h = new ChangeHistory(r, null);
            TaskbarRepair.Restore(h, New);
            Assert.That(r.Get(Hive.CurrentUser, adv, "TaskbarAl"), Is.Null);
            h.UndoAll();
            Assert.That(r.GetInt(Hive.CurrentUser, adv, "TaskbarAl"), Is.EqualTo(0));
        }
    }
}
