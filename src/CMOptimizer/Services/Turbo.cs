using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>Para que a pessoa usa o PC. O Turbo escolhe o que sugerir por aqui.</summary>
    public sealed class TurboGoal
    {
        public string Id { get; }
        public string Title { get; }
        public string Text { get; }
        public string Icon { get; }
        public TurboGoal(string id, string title, string text, string icon) { Id = id; Title = title; Text = text; Icon = icon; }
    }

    /// <summary>Quanto o Turbo recomenda um item neste PC e para este objetivo.</summary>
    public enum TurboWeight { Suggested, Optional, Extra }

    public sealed class TurboItem
    {
        public string Id { get; internal set; } = "";
        public string Title { get; internal set; } = "";
        /// <summary>O que muda, em uma frase, já com as peças deste PC quando importa.</summary>
        public string Text { get; internal set; } = "";
        public TurboWeight Weight { get; internal set; }
        public bool NeedsAdmin { get; internal set; }
        public ApplyWhen When { get; internal set; }
        public bool Done { get; internal set; }
        /// <summary>Foi o CMOptimizer que mudou, então dá para voltar ao que era.</summary>
        public bool CanUndo { get; internal set; }
        internal Func<bool> Check = () => false;
        internal Action Apply = () => { };
        /// <summary>De onde vem a mudança no histórico, para desfazer.</summary>
        internal string Source = "";
    }

    public sealed class TurboGroup
    {
        public string Title { get; }
        public string Icon { get; }
        public List<TurboItem> Items { get; } = new();
        public int Done => Items.Count(i => i.Done);
        public int ToDo => Items.Count(i => !i.Done && i.Weight == TurboWeight.Suggested);
        public TurboGroup(string title, string icon) { Title = title; Icon = icon; }
    }

    /// <summary>
    /// O Turbo junta os ajustes que fazem diferença no desempenho e escolhe quais sugerir conforme o objetivo da pessoa e
    /// as peças do PC. Cada um é o mesmo ajuste da página Ajustes do Windows, com o mesmo histórico e o mesmo desfazer.
    /// </summary>
    public sealed class TurboPlan
    {
        public static readonly TurboGoal[] Goals =
        {
            new("fps", "Mais quadros por segundo", "Placa de vídeo e processador livres para o jogo", "chart-line-up"),
            new("resposta", "Resposta mais rápida", "Mouse, teclado e tela com menos atraso", "crosshair"),
            new("internet", "Internet estável", "Menos queda e menos oscilação no jogo e na chamada", "wifi-high"),
            new("tudo", "Tudo isso", "Jogo, resposta e internet juntos", "target"),
            new("trabalho", "Trabalho e estudo", "PC leve e sem travar, sem mexer em nada de jogos", "briefcase")
        };

        public static TurboGoal GoalOf(string id) => Goals.FirstOrDefault(g => g.Id == id) ?? Goals[3];

        public TurboGoal Goal { get; }
        public List<TurboGroup> Groups { get; } = new();
        public IEnumerable<TurboItem> Items => Groups.SelectMany(g => g.Items);
        public int Done => Items.Count(i => i.Done);
        public List<TurboItem> ToDo => Items.Where(i => !i.Done && i.Weight == TurboWeight.Suggested).ToList();

        private readonly AppServices _s;
        private readonly PcInfo _pc;

        /// <summary>Monta a lista. Lê o estado de cada ajuste: chame fora da linha de execução da tela.</summary>
        public TurboPlan(AppServices s, PcInfo pc, string goal)
        {
            (_s, _pc, Goal) = (s, pc, GoalOf(goal));
            bool fps = Goal.Id is "fps" or "tudo", quick = Goal.Id is "resposta" or "tudo", net = Goal.Id is "internet" or "tudo", play = Goal.Id != "trabalho", desk = !pc.IsLaptop;
            // PC simples: efeitos e apps de fundo pesam de verdade nele.
            bool weak = pc.Ram is > 0 and < 7L << 30 || (!pc.HasOwnGpu && pc.Ram < 12L << 30) || pc.Cores is > 0 and < 4;
            const TurboWeight yes = TurboWeight.Suggested, maybe = TurboWeight.Optional, extra = TurboWeight.Extra;

            Group("Processador e energia", "cpu", g =>
            {
                Tweak(g, "primeiro-plano", true, yes);
                Plan(g, desk ? yes : maybe);
                Tweak(g, "reserva-multimidia", true, play ? yes : maybe);
                Tweak(g, "economia-apps", false, extra);
                if (pc.Ram >= 15L << 30) Tweak(g, "compressao-memoria", false, extra);
                if (play) Tweak(g, "relogio-global", true, extra);
            });
            Group("Placa de vídeo e jogos", "graphics-card", g =>
            {
                if (!play) return;
                Tweak(g, "modo-jogo", true, yes);
                Tweak(g, "jogos-janela", true, yes);
                Tweak(g, "taxa-variavel", true, yes);
                Tweak(g, "gravacao-jogos", false, fps || quick ? yes : maybe);
                if (pc.HardwareQueue is { Supported: true }) Tweak(g, "hags", true, fps || quick ? yes : maybe, $"A {pc.GpuName} cuida da própria fila, e a geração de quadros do DLSS 3 exige isso.");
            });
            Group("Mouse e teclado", "mouse", g =>
            {
                if (play) Tweak(g, "precisao-ponteiro", false, quick || fps ? yes : maybe);
                Tweak(g, "teclas-aderencia", false, yes);
                if (desk) Tweak(g, "suspensao-usb", false, quick ? yes : maybe);
            });
            Group("Efeitos visuais", "monitor", g =>
            {
                Tweak(g, "transparencia", false, weak ? yes : maybe);
                Tweak(g, "animacoes", false, weak ? yes : maybe);
            });
            Group("Rede", "wifi-high", g =>
            {
                Tweak(g, "entrega-outros-pcs", false, yes);
                Tweak(g, "energia-rede", false, desk ? net || play ? yes : maybe : maybe);
                Tweak(g, "ethernet-verde", false, net ? yes : maybe);
                Tweak(g, "limite-multimidia", false, net ? yes : maybe);
                Tweak(g, "agrupar-pacotes", false, extra);
                if (play) Tweak(g, "confirmar-pacotes", true, extra);
            });
            Group("Disco", "hard-drives", g =>
            {
                if (pc.OnSsd != false) Tweak(g, "trim", true, yes);
                Tweak(g, "ultimo-acesso", false, maybe);
                if (pc.OnSsd == true) Tweak(g, "atraso-inicializacao", false, maybe, "O Windows está num SSD: os apps da inicialização podem abrir sem espera.");
            });
            Group("Segundo plano", "stack", g =>
            {
                Tweak(g, "edge-segundo-plano", false, yes);
                Tweak(g, "servico-mapas", false, yes);
                Tweak(g, "apps-segundo-plano", false, maybe);
                Tweak(g, "apps-sugeridos", false, yes);
                if (s.Windows.Is11) Tweak(g, "widgets", false, weak ? yes : maybe);
            });
            Group("Dados enviados à Microsoft", "eye-slash", g =>
            {
                foreach (var id in new[] { "diagnostico", "experiencias", "digitacao", "atividades", "anuncios-id", "opiniao" }) Tweak(g, id, false, yes);
                Tweak(g, "servico-telemetria", false, maybe);
            });
        }

        private void Group(string title, string icon, Action<TurboGroup> fill)
        {
            var g = new TurboGroup(title, icon);
            fill(g);
            if (g.Items.Count > 0) Groups.Add(g);
        }

        private void Tweak(TurboGroup g, string id, bool want, TurboWeight weight, string? text = null)
        {
            var t = _s.Tweaks.Toggle(id);
            if (t == null || !_s.Tweaks.Here(t)) return;
            var i = new TurboItem
            {
                Id = id, Title = Phrase(t, want), Text = text ?? t.Description, Weight = weight, NeedsAdmin = t.NeedsAdmin, When = t.When, Source = TweakService.Source(t),
                Check = () => t.Read(_s.Registry) == (want ? TweakState.On : TweakState.Off),
                Apply = () => _s.Tweaks.Set(t, want)
            };
            Refresh(i);
            g.Items.Add(i);
        }

        /// <summary>O ajuste dito como ação: "Desligar a gravação de jogos", e não o nome do recurso.</summary>
        internal static string Phrase(ToggleTweak t, bool want) => t.Id switch
        {
            "primeiro-plano" => "Dar prioridade ao programa em uso",
            "reserva-multimidia" => "Dar prioridade extra a jogos e som",
            "economia-apps" => "Deixar os programas de fundo sem limite de energia",
            "compressao-memoria" => "Parar de compactar a memória",
            "relogio-global" => "Relógio de precisão para todos os programas",
            "modo-jogo" => "Ligar o Modo de Jogo do Windows",
            "jogos-janela" => "Otimizar jogos em janela e sem borda",
            "taxa-variavel" => "Ligar a taxa de atualização variável",
            "gravacao-jogos" => "Desligar a gravação de jogos em segundo plano",
            "hags" => "Deixar a placa de vídeo cuidar da própria fila",
            "precisao-ponteiro" => "Desligar a aceleração do mouse",
            "teclas-aderencia" => "Tirar o aviso de apertar Shift cinco vezes",
            "suspensao-usb" => "Manter as portas USB sempre ligadas",
            "transparencia" => "Desligar os efeitos de transparência",
            "animacoes" => "Desligar as animações do Windows",
            "entrega-outros-pcs" => "Parar de enviar atualizações para outros PCs",
            "energia-rede" => "Manter a placa de rede sempre ligada",
            "ethernet-verde" => "Desligar a economia de energia do cabo de rede",
            "limite-multimidia" => "Tirar o limite da rede durante som e vídeo",
            "agrupar-pacotes" => "Avisar o processador a cada pacote",
            "confirmar-pacotes" => "Confirmar cada pacote na hora",
            "trim" => "Manter o TRIM do SSD ligado",
            "ultimo-acesso" => "Parar de anotar quando cada arquivo foi aberto",
            "atraso-inicializacao" => "Abrir os apps da inicialização sem espera",
            "edge-segundo-plano" => "Fechar o Edge de vez ao sair dele",
            "servico-mapas" => "Parar o serviço de mapas offline",
            "apps-segundo-plano" => "Parar os apps da Store em segundo plano",
            "apps-sugeridos" => "Impedir que o Windows instale apps sugeridos",
            "widgets" => "Desligar os widgets",
            "diagnostico" => "Enviar só os dados de diagnóstico obrigatórios",
            "experiencias" => "Desligar as experiências personalizadas",
            "digitacao" => "Parar de enviar o que você digita",
            "atividades" => "Desligar o histórico de atividades",
            "anuncios-id" => "Desligar o ID de anúncio",
            "opiniao" => "Parar os pedidos de opinião",
            "servico-telemetria" => "Desligar o serviço de telemetria",
            _ => (want ? "Ligar: " : "Desligar: ") + t.Title
        };

        // ---------- plano de energia ----------

        internal static readonly Guid Fast = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"), Ultimate = new("e9a42b02-d5df-448d-aa00-03f14749eb61");

        /// <summary>O plano mais rápido entre os que o PC oferece: Alto desempenho, Desempenho máximo ou o do fabricante.</summary>
        internal static Guid? FastPlan(List<(Guid Id, string Name)> plans, Guid active)
        {
            static bool Quick((Guid Id, string Name) p) => p.Id == Fast || p.Id == Ultimate || p.Name.Has("alto desempenho") || p.Name.Has("desempenho máximo") || p.Name.Has("high performance") || p.Name.Has("ultimate performance");
            if (plans.Any(p => p.Id == active && Quick(p))) return active;
            var best = plans.Where(Quick).OrderByDescending(p => p.Id == Fast).ToList();
            return best.Count > 0 ? best[0].Id : null;
        }

        private void Plan(TurboGroup g, TurboWeight weight)
        {
            if (_s.Tweaks.All.OfType<ChoiceTweak>().FirstOrDefault(x => x.Id == "plano-energia") is not { } t) return;
            var plans = TweakCatalog.PowerPlans();
            if (FastPlan(plans, TweakCatalog.ActivePlan()) is not { } fast) return; // notebooks modernos só têm o Equilibrado
            var i = new TurboItem
            {
                Id = "plano-energia", Title = "Usar o plano de energia Alto desempenho", Weight = weight, Source = TweakService.Source(t),
                Text = _pc.IsLaptop ? "O processador não diminui o ritmo. Na bateria ela acaba bem mais rápido: prefira o Modo Jogo, que troca o plano só durante a partida."
                                    : "O processador não diminui o ritmo nem desliga núcleos. O PC parado gasta mais energia.",
                Check = () => FastPlan(TweakCatalog.PowerPlans(), TweakCatalog.ActivePlan()) is { } p && p == TweakCatalog.ActivePlan(),
                Apply = () => _s.Tweaks.Set(t, Index(t, FastPlan(TweakCatalog.PowerPlans(), Guid.Empty) ?? fast))
            };
            Refresh(i);
            g.Items.Add(i);
        }

        private static int Index(ChoiceTweak t, Guid plan)
        {
            t.Options(); // relê a lista
            var i = TweakCatalog.PowerPlans().FindIndex(p => p.Item1 == plan);
            return i >= 0 ? i : throw new InvalidOperationException("Esse plano de energia não existe mais neste PC.");
        }

        // ---------- aplicar e desfazer ----------

        private void Refresh(TurboItem i)
        {
            try { i.Done = i.Check(); i.CanUndo = _s.History.ForSource(i.Source) != null; }
            catch (Exception ex) { Log.Warn("Turbo, " + i.Id + ": " + ex.Message); }
        }

        /// <summary>Aplica os escolhidos. Devolve os que o Windows recusou, com o motivo.</summary>
        public List<(TurboItem Item, string Error)> Apply(IEnumerable<TurboItem> items, Action<TurboItem>? each = null, CancellationToken ct = default)
        {
            var failed = new List<(TurboItem, string)>();
            foreach (var i in items)
            {
                ct.ThrowIfCancellationRequested();
                try { i.Apply(); }
                catch (Exception ex) { Log.Error("Turbo: " + i.Title, ex); failed.Add((i, ex.GetBaseException().Message)); }
                Refresh(i);
                each?.Invoke(i);
            }
            return failed;
        }

        /// <summary>Volta um item ao que era antes do CMOptimizer.</summary>
        public void Undo(TurboItem i)
        {
            if (_s.History.ForSource(i.Source) is { } rec) _s.History.Undo(rec.Id);
            Refresh(i);
        }
    }
}
