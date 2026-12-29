using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views.Bench
{
    /// <summary>
    /// Segunda etapa: instalar ou acionar o GLPI Agent com a TAG escolhida e, com o inventário no ar,
    /// acertar no GLPI o nome composto da bancada e o Técnico encarregado. TAG e técnico vêm de listas
    /// do próprio GLPI, para ninguém digitar um valor que não existe lá.
    /// </summary>
    internal sealed class AgentGlpiTab
    {
        private readonly BenchContext _ctx;
        private readonly TextBox _ticket = new TextBox { MinWidth = 90 };
        private readonly TextBox _person = new TextBox { MinWidth = 140 };
        private readonly TextBox _company = new TextBox { MinWidth = 140 };
        private readonly TextBox _name = new TextBox { MinWidth = 320 };
        private readonly ComboBox _tag = new ComboBox { MinWidth = 280, IsEnabled = false, ToolTip = "Carregue as listas do GLPI" };
        private readonly ComboBox _tech = new ComboBox { MinWidth = 200, IsEnabled = false, ToolTip = "Carregue as listas do GLPI" };
        private readonly Button _load = new Button { Content = "Carregar listas do GLPI" };
        private readonly Button _send = new Button { Content = "Rodar o agente e registrar no GLPI", Margin = new Thickness(8, 0, 0, 0) };
        private readonly TextBlock _status = BenchUi.Status();
        private string _autoName = "";

        public FrameworkElement Root { get; }

        public AgentGlpiTab(BenchContext ctx)
        {
            _ctx = ctx;
            _ticket.Text = ctx.Ticket;
            _person.Text = ctx.PersonName;
            _company.Text = ctx.CompanyName;
            RefreshName();
            _ticket.TextChanged += (_, _) => { _ctx.Ticket = _ticket.Text.Trim(); RefreshName(); };
            Plain(_person, v => _ctx.PersonName = v);
            Plain(_company, v => _ctx.CompanyName = v);
            _tag.SelectionChanged += (_, _) => { if (_tag.SelectedItem is TagChoice c) _ctx.Tag = c.Tag; };
            _tech.SelectionChanged += (_, _) => { if (_tech.SelectedItem is TechChoice c) _ctx.Technician = c.User; };
            _load.Click += async (_, _) => await BenchUi.Guard(LoadLists, _load, _send);
            _send.Click += async (_, _) => await BenchUi.Guard(Register, _load, _send);

            var who = new WrapPanel();
            who.Children.Add(BenchUi.Field("Nº da OS", _ticket));
            who.Children.Add(BenchUi.Field("Pessoa", _person));
            who.Children.Add(BenchUi.Field("Empresa (quando entra no nome)", _company));
            var glpi = new WrapPanel();
            glpi.Children.Add(BenchUi.Field("TAG → entidade no GLPI", _tag));
            glpi.Children.Add(BenchUi.Field("Técnico encarregado", _tech));
            glpi.Children.Add(BenchUi.Field("Nome no GLPI (dá para ajustar)", _name));
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(_load);
            buttons.Children.Add(_send);
            var root = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            root.Children.Add(who);
            root.Children.Add(glpi);
            root.Children.Add(buttons);
            root.Children.Add(_status);
            Root = root;
        }

        /// <summary>O "Tentar de novo" da página cai aqui: roda o agente e o registro de novo.</summary>
        public async void Retry() => await BenchUi.Guard(Register, _load, _send);

        /// <summary>
        /// Pessoa e empresa entram no nome composto do GLPI, que é todo minúsculo e sem acento: o campo
        /// corrige na hora e avisa, em vez de deixar passar um valor que não casa lá.
        /// </summary>
        private void Plain(TextBox box, Action<string> keep)
        {
            box.TextChanged += (_, _) =>
            {
                var antes = box.Text;
                var plain = BenchNaming.PlainLower(antes);
                if (plain != antes)
                {
                    int at = box.SelectionStart;
                    box.Text = plain; // redispara este handler já com o texto certo: keep e RefreshName rodam lá
                    // O cursor fica depois do que já foi digitado: normalizar pode mudar o TAMANHO do
                    // prefixo (ﬁ vira 2 chars), então ele é recalculado — salvo no fim, o caso comum.
                    box.SelectionStart = at == antes.Length ? plain.Length
                        : Math.Min(BenchNaming.PlainLower(antes.Substring(0, at)).Length, plain.Length);
                    _status.Text = "Aqui não pode letra maiúscula nem acento (os nomes no GLPI são minúsculos): corrigido.";
                    return;
                }
                keep(box.Text.Trim());
                RefreshName();
            };
        }

        /// <summary>
        /// A TAG que o técnico usa para cair nessa regra: o padrão dela (ou os padrões juntos, separados
        /// por espaço, quando a regra pede mais de um "contém"). Nula quando TAG nenhuma satisfaz a regra.
        /// </summary>
        internal static string? TagFor(TagRoute route)
        {
            if (route.Tests.Count == 0) return null;
            var tag = route.Tests.Count == 1 ? route.Tests[0].Pattern : string.Join(" ", route.Tests.Select(t => t.Pattern));
            return route.Matches(tag) ? tag : null;
        }

        // ---------- listas do GLPI ----------

        private async Task LoadLists()
        {
            try
            {
                _status.Text = "Entrando no GLPI...";
                var glpi = await _ctx.Glpi();
                if (glpi == null) { _status.Text = "Sem sessão no GLPI: o carregamento foi cancelado."; return; }
                _status.Text = "Carregando as regras de TAG e os técnicos...";
                var routes = await glpi.TagRoutes();
                var techs = await glpi.Technicians();

                _tag.Items.Clear();
                foreach (var route in routes)
                {
                    if (TagFor(route) is not { } tag) continue;
                    // Primeira regra que casa vence no GLPI: se outra pegaria essa TAG antes, a entrada mentiria.
                    if (GlpiSession.Match(routes, tag)?.EntityId != route.EntityId) continue;
                    _tag.Items.Add(new TagChoice(tag, route));
                }
                foreach (TagChoice c in _tag.Items)
                    if (c.Tag.Equals(_ctx.Tag, StringComparison.OrdinalIgnoreCase)) { _tag.SelectedItem = c; break; }
                _tag.IsEnabled = _tag.Items.Count > 0;
                _tag.ToolTip = null;

                _tech.Items.Clear();
                foreach (var user in techs) _tech.Items.Add(new TechChoice(user));
                foreach (TechChoice c in _tech.Items)
                    if (c.User.Id == _ctx.Technician?.Id) { _tech.SelectedItem = c; break; }
                _tech.IsEnabled = _tech.Items.Count > 0;
                _tech.ToolTip = null;

                _status.Text = $"{_tag.Items.Count} TAGs e {_tech.Items.Count} técnicos carregados do GLPI.";
            }
            catch (GlpiException ex)
            {
                _ctx.CloseIfExpired(ex);
                _status.Text = ex.Message;
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { _status.Text = ex.GetBaseException().Message; }
        }

        // ---------- agente + registro ----------

        private async Task Register()
        {
            if (_tag.SelectedItem is not TagChoice choice)
            {
                _status.Text = "Escolha a TAG primeiro (carregue as listas do GLPI).";
                return;
            }
            _ctx.Flow.Start(BenchFlow.Agent);
            try
            {
                if (!Elevation.IsAdmin) { Fail("Instalar e rodar o agente precisa do app aberto como administrador."); return; }
                var (sent, note) = await RunAgent(choice.Tag);
                if (!sent) { Fail(note.Length > 0 ? note : "O envio do inventário falhou."); return; }
                await RegisterInGlpi();
            }
            catch (GlpiException ex)
            {
                _ctx.CloseIfExpired(ex);
                Fail(ex.Message);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { Fail(ex.GetBaseException().Message); }
        }

        /// <summary>Instala ou aciona o agente com a TAG do atendimento, contando o progresso na aba.</summary>
        private async Task<(bool Sent, string Note)> RunAgent(string tag)
        {
            var step = AgentStep.Working;
            var note = "";
            var agent = new SupportAgent(news =>
            {
                if (news.Part != AgentNews.Agent) return;
                step = news.Step;
                note = news.Text;
                Root.Dispatcher.BeginInvoke(new Action(() =>
                    _status.Text = news.Text + (news.Progress is { } p ? $" ({p:P0})" : "...")));
            }, AppServices.Current.Windows, tag, addWinget: false);
            await agent.Run();
            // Installed = o serviço ainda está coletando e envia sozinho: dá para seguir ao registro.
            return (step is AgentStep.Sent or AgentStep.Installed, note);
        }

        /// <summary>Espera o inventário aparecer e acerta nome e técnico. Editar pela API trava os campos, e o próximo inventário não desfaz.</summary>
        private async Task RegisterInGlpi()
        {
            var serial = BenchMachine.Serial();
            var uuid = BenchMachine.Uuid();
            if (serial.Length == 0 && uuid.Length == 0)
            {
                Fail("Este PC não informa número de série nem UUID: acerte o nome direto no GLPI.");
                return;
            }
            var glpi = await _ctx.Glpi();
            if (glpi == null)
            {
                Fail("Os dados foram enviados, mas sem a sessão no GLPI o nome e o técnico ficaram de fora. Entre e use Tentar de novo.");
                return;
            }
            _status.Text = "Esperando o inventário aparecer no GLPI...";
            GlpiComputer? pc = null;
            for (int i = 0; i < 30 && pc == null; i++)
            {
                pc = await glpi.FindComputer(serial, uuid);
                if (pc == null) await Task.Delay(3000);
            }
            if (pc == null)
            {
                Fail("O inventário ainda não apareceu no GLPI. Espere um minuto e use Tentar de novo.");
                return;
            }
            var name = _name.Text.Trim();
            var tech = _ctx.Technician;
            await glpi.UpdateComputer(pc.Id, name is { Length: > 0 } && name != pc.Name ? name : null, tech?.Id);
            _ctx.Flow.Finish(BenchFlow.Agent);
            _status.Text = $"Computador {pc.Id} registrado como \"{(name.Length > 0 ? name : pc.Name)}\"" +
                (tech != null ? $", técnico {tech.Name}." : ".");
        }

        /// <summary>Recompõe o nome sugerido; um nome mexido à mão fica como o técnico deixou.</summary>
        private void RefreshName()
        {
            var auto = BenchNaming.Compose(_ticket.Text, _person.Text, _company.Text, BenchMachine.Hostname);
            if (_name.Text.Length == 0 || _name.Text == _autoName) _name.Text = auto;
            _autoName = auto;
        }

        private void Fail(string reason)
        {
            _ctx.Flow.Fail(BenchFlow.Agent, reason);
            _status.Text = reason;
        }

        private sealed class TagChoice
        {
            public string Tag { get; }
            public TagRoute Route { get; }
            public TagChoice(string tag, TagRoute route) { Tag = tag; Route = route; }
            public override string ToString() => $"{Tag}  →  {Route.Entity}";
        }

        private sealed class TechChoice
        {
            public GlpiUser User { get; }
            public TechChoice(GlpiUser user) { User = user; }
            public override string ToString() => User.Name;
        }
    }
}
