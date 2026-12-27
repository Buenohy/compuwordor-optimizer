using System;
using System.Collections.Generic;
using System.Linq;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    public enum TweakState { On, Off, Mixed }

    /// <summary>Quando a mudança aparece.</summary>
    public enum ApplyWhen { Now, NextOpen, Explorer, SignOut, Restart }

    /// <summary>Um valor do Registro nos dois estados. Nulo significa "apagar o valor".</summary>
    public sealed class ValueSpec
    {
        public Hive Hive { get; }
        public string Path { get; }
        public string Name { get; }
        public RegValue? On { get; }
        public RegValue? Off { get; }
        /// <summary>Como o Windows se comporta quando o valor não existe.</summary>
        public bool MissingIsOn { get; }
        /// <summary>Entra na conta do estado mostrado na tela.</summary>
        public bool Counts { get; }

        public ValueSpec(Hive hive, string path, string name, RegValue? on, RegValue? off, bool missingIsOn, bool counts = true)
        {
            Hive = hive; Path = path; Name = name; On = on; Off = off; MissingIsOn = missingIsOn; Counts = counts;
        }

        public static ValueSpec User(string path, string name, int on, int off, bool missingIsOn, bool counts = true) =>
            new(Hive.CurrentUser, path, name, RegValue.D(on), RegValue.D(off), missingIsOn, counts);

        public static ValueSpec Machine(string path, string name, int on, int off, bool missingIsOn, bool counts = true) =>
            new(Hive.LocalMachine, path, name, RegValue.D(on), RegValue.D(off), missingIsOn, counts);

        /// <summary>Política: existe só quando desligada; ligar apaga o valor.</summary>
        public static ValueSpec Policy(Hive hive, string path, string name, int off, bool counts = true) =>
            new(hive, path, name, null, RegValue.D(off), true, counts);

        internal bool IsOn(IRegistryStore reg)
        {
            var v = reg.Get(Hive, Path, Name);
            if (v == null) return MissingIsOn;
            if (Same(v, Off)) return false;
            if (Same(v, On)) return true;
            // Valor diferente dos dois: numa política, qualquer outra coisa é "não desligado".
            return On == null || (Off != null && MissingIsOn);
        }

        private static bool Same(RegValue v, RegValue? other) =>
            other != null && (v.Equals(other) || (v.AsInt() is { } a && other.AsInt() is { } b && a == b));

        internal bool Missing(IRegistryStore reg) => reg.Get(Hive, Path, Name) == null;
    }

    public abstract class Tweak
    {
        public string Id { get; set; } = "";
        public string Group { get; set; } = "";
        public string Title { get; set; } = "";
        public string Description { get; set; } = "";
        /// <summary>Tela do Windows onde a mesma opção fica.</summary>
        public string? SettingsUri { get; set; }
        public ApplyWhen When { get; set; }
        public Func<WindowsVersion, bool> Supported { get; set; } = _ => true;
        /// <summary>Depende de uma peça ou serviço que este PC pode não ter. Nulo: vale para todos.</summary>
        public Func<IRegistryStore, bool>? Present { get; set; }
        /// <summary>Para quem sabe o que está fazendo: ganha pouco e pode piorar outra coisa. Nunca entra nas sugestões.</summary>
        public bool Extra { get; set; }
        /// <summary>Roda depois de mudar ou desfazer, para o Windows perceber na hora.</summary>
        public Action<IRegistryStore>? After { get; set; }
        public virtual bool NeedsAdmin { get; set; }

        public static string WhenText(ApplyWhen w) => w switch
        {
            ApplyWhen.NextOpen => "Vale para o que você abrir a partir de agora",
            ApplyWhen.Explorer => "Aparece depois de reiniciar o Explorador",
            ApplyWhen.SignOut => "Aparece depois de sair e entrar na conta",
            ApplyWhen.Restart => "Aparece depois de reiniciar o PC",
            _ => ""
        };
    }

    /// <summary>Liga e desliga.</summary>
    public sealed class ToggleTweak : Tweak
    {
        /// <summary>O estado que o CMOptimizer sugere, ou nulo quando depende de gosto.</summary>
        public bool? Recommended { get; set; }
        /// <summary>A sugestão numa frase curta, quando "ligar/desligar + título" soa estranho.</summary>
        public string? Advice { get; set; }
        public List<ValueSpec> Values { get; set; } = new();
        /// <summary>Basta um dos valores estar desligado para o recurso estar desligado.</summary>
        public bool AnyOffIsOff { get; set; }
        public Func<IRegistryStore, bool>? CustomRead { get; set; }
        public Action<ChangeTransaction, bool>? CustomWrite { get; set; }

        private bool? _needsAdmin;
        public override bool NeedsAdmin
        {
            get => _needsAdmin ?? Values.Any(v => ChangeHistory.PathNeedsAdmin(v.Hive, v.Path));
            set => _needsAdmin = value;
        }

        public TweakState Read(IRegistryStore reg)
        {
            if (CustomRead != null) return CustomRead(reg) ? TweakState.On : TweakState.Off;
            var states = Values.Where(v => v.Counts).Select(v => v.IsOn(reg)).ToList();
            if (AnyOffIsOff) return states.All(s => s) ? TweakState.On : TweakState.Off;
            return states.All(s => s) ? TweakState.On : states.All(s => !s) ? TweakState.Off : TweakState.Mixed;
        }

        /// <summary>Nada foi gravado: o Windows está usando o padrão dele.</summary>
        public bool IsDefault(IRegistryStore reg) => CustomRead == null && Values.Where(v => v.Counts).All(v => v.Missing(reg));

        public void Write(ChangeTransaction tx, bool on)
        {
            foreach (var v in Values) tx.Put(v.Hive, v.Path, v.Name, on ? v.On : v.Off);
            CustomWrite?.Invoke(tx, on);
        }

        public bool FollowsAdvice(IRegistryStore reg) => Recommended == null || Read(reg) == (Recommended.Value ? TweakState.On : TweakState.Off);
    }

    /// <summary>Escolha entre várias opções.</summary>
    public sealed class ChoiceTweak : Tweak
    {
        public Func<IReadOnlyList<string>> Options { get; set; } = () => new string[0];
        public Func<IRegistryStore, int> Read { get; set; } = _ => -1;
        public Action<ChangeTransaction, int> Write { get; set; } = (_, _) => { };
    }

    public sealed class TweakGroup
    {
        public string Id { get; }
        public string Title { get; }
        public string Icon { get; }
        public string Summary { get; }
        public TweakGroup(string id, string title, string icon, string summary) { Id = id; Title = title; Icon = icon; Summary = summary; }
    }

    /// <summary>Aplica ajustes sempre passando pelo histórico.</summary>
    public sealed class TweakService
    {
        private readonly IRegistryStore _reg;
        private readonly ChangeHistory _history;
        public IReadOnlyList<Tweak> All { get; }
        /// <summary>Só os grupos que têm algum ajuste neste Windows.</summary>
        public TweakGroup[] Groups { get; }
        public WindowsVersion Version { get; }

        /// <summary>Mudanças que só aparecem depois de reiniciar o Explorador, sair da conta ou reiniciar o PC.</summary>
        public ApplyWhen Pending { get; private set; }
        public event Action? PendingChanged;

        public TweakService(IRegistryStore reg, ChangeHistory history, WindowsVersion version)
        {
            _reg = reg; _history = history; Version = version;
            TweakCatalog.RegisterUndo(history);
            All = TweakCatalog.Build(version).Where(t => t.Supported(version)).ToList();
            Groups = TweakCatalog.Groups.Where(g => All.Any(t => t.Group == g.Id)).ToArray();
            history.Undone += r =>
            {
                var t = All.FirstOrDefault(x => Source(x) == r.Source);
                if (t == null) return;
                RunAfter(t);
                Raise(t.When);
            };
        }

        internal static string Source(Tweak t) => "ajuste:" + t.Id;

        public ToggleTweak? Toggle(string id) => All.OfType<ToggleTweak>().FirstOrDefault(t => t.Id == id);

        /// <summary>Existe neste PC, e não só nesta versão do Windows.</summary>
        public bool Here(Tweak t)
        {
            try { return t.Present == null || t.Present(_reg); }
            catch (Exception ex) { Log.Warn(t.Id + ": " + ex.Message); return false; }
        }

        public void Set(ToggleTweak t, bool on)
        {
            _history.Apply(Source(t), t.Title + (on ? ": ligado" : ": desligado"), tx => t.Write(tx, on));
            RunAfter(t);
            Raise(t.When);
        }

        public void Set(ChoiceTweak t, int option)
        {
            _history.Apply(Source(t), t.Title + ": " + t.Options()[option], tx => t.Write(tx, option));
            RunAfter(t);
            Raise(t.When);
        }

        /// <summary>Ajustes que estão diferentes do sugerido.</summary>
        public List<ToggleTweak> Suggestions(string? group = null) =>
            All.OfType<ToggleTweak>().Where(t => (group == null || t.Group == group) && !t.Extra && !t.FollowsAdvice(_reg) && Here(t)).ToList();

        private void RunAfter(Tweak t)
        {
            try { t.After?.Invoke(_reg); } catch (Exception ex) { Log.Error("Depois do ajuste " + t.Id, ex); }
        }

        private void Raise(ApplyWhen when)
        {
            if (when < ApplyWhen.Explorer || when <= Pending) return;
            Pending = when;
            PendingChanged?.Invoke();
        }

        public void ClearPending(ApplyWhen upTo)
        {
            if (Pending > upTo) return;
            Pending = ApplyWhen.Now;
            PendingChanged?.Invoke();
        }
    }
}
