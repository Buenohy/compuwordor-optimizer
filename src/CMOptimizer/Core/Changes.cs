using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CMOptimizer.Core
{
    /// <summary>Um passo de uma mudança: um valor ou uma chave do Registro, com o antes e o depois.</summary>
    public sealed class ChangeStep
    {
        public string Hive { get; set; } = "";
        public string Path { get; set; } = "";
        public string Name { get; set; } = "";
        public bool IsKey { get; set; }
        /// <summary>Chave mais alta que não existia antes (é removida ao desfazer, se ficar vazia).</summary>
        public string? CreatedFrom { get; set; }
        public string? OldKind { get; set; }
        public string? OldData { get; set; }
        public string? NewKind { get; set; }
        public string? NewData { get; set; }
        public bool OldKeyExisted { get; set; }
        public bool NewKeyExists { get; set; }
        /// <summary>Conteúdo completo de uma chave apagada.</summary>
        public List<KeyCopy>? Copy { get; set; }

        internal Hive HiveValue => (Hive)Enum.Parse(typeof(Hive), Hive);
        internal string Key => $"{Hive}|{Path}|{Name}|{IsKey}".ToLowerInvariant();
        internal bool NoNetChange => IsKey
            ? OldKeyExisted == NewKeyExists
            : OldKind == NewKind && OldData == NewData;
    }

    public sealed class KeyCopy
    {
        public string Path { get; set; } = "";
        public List<ValueCopy> Values { get; set; } = new();
    }

    public sealed class ValueCopy
    {
        public string Name { get; set; } = "";
        public string Kind { get; set; } = "";
        public string Data { get; set; } = "";
    }

    /// <summary>Uma mudança feita pelo CMOptimizer, com tudo que é preciso para voltar atrás.</summary>
    public sealed class ChangeRecord
    {
        public string Id { get; set; } = "";
        public string When { get; set; } = "";
        public string Source { get; set; } = "";
        public string Title { get; set; } = "";
        public List<ChangeStep> Steps { get; set; } = new();
        public string? CustomKind { get; set; }
        public string? CustomTarget { get; set; }
        public string? CustomOld { get; set; }
        public string? CustomNew { get; set; }

        public DateTime Date => DateTime.TryParse(When, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d.ToLocalTime() : DateTime.MinValue;

        public bool NeedsAdmin =>
            Steps.Any(s => ChangeHistory.PathNeedsAdmin(s.HiveValue, s.Path)) ||
            (CustomKind != null && ChangeHistory.AdminKinds.Contains(CustomKind));
    }

    /// <summary>Mudanças em andamento: grava o estado anterior antes de mexer em cada coisa.</summary>
    public sealed class ChangeTransaction
    {
        private readonly IRegistryStore _reg;
        internal ChangeRecord Record { get; }

        internal ChangeTransaction(IRegistryStore reg, ChangeRecord record) { _reg = reg; Record = record; }

        public IRegistryStore Registry => _reg;

        public void Set(Hive hive, string path, string name, RegValue value)
        {
            var step = Begin(hive, path, name);
            if (!_reg.KeyExists(hive, path)) step.CreatedFrom = FirstMissing(hive, path);
            _reg.Set(hive, path, name, value);
            step.NewKind = value.Kind.ToString();
            step.NewData = value.AsText();
            Record.Steps.Add(step);
        }

        public void Delete(Hive hive, string path, string name)
        {
            var step = Begin(hive, path, name);
            if (step.OldKind == null) return;
            _reg.DeleteValue(hive, path, name);
            Record.Steps.Add(step);
        }

        /// <summary>Grava o valor, ou apaga quando <paramref name="value"/> é nulo.</summary>
        public void Put(Hive hive, string path, string name, RegValue? value)
        {
            if (value == null) Delete(hive, path, name);
            else Set(hive, path, name, value);
        }

        public void CreateKey(Hive hive, string path)
        {
            if (_reg.KeyExists(hive, path)) return;
            var step = new ChangeStep { Hive = hive.ToString(), Path = path, IsKey = true, NewKeyExists = true, CreatedFrom = FirstMissing(hive, path) };
            _reg.CreateKey(hive, path);
            Record.Steps.Add(step);
        }

        public void DeleteKey(Hive hive, string path)
        {
            if (!_reg.KeyExists(hive, path)) return;
            var step = new ChangeStep
            {
                Hive = hive.ToString(), Path = path, IsKey = true, OldKeyExisted = true,
                Copy = CopyTree(_reg, hive, path)
            };
            _reg.DeleteKey(hive, path);
            Record.Steps.Add(step);
        }

        /// <summary>Mudança que não é no Registro (plano de energia, serviço, DNS...).</summary>
        public void Custom(string kind, string target, string oldValue, string newValue, Action apply)
        {
            if (Record.CustomKind != null) throw new InvalidOperationException("Só cabe uma mudança especial por registro.");
            apply();
            Record.CustomKind = kind;
            Record.CustomTarget = target;
            Record.CustomOld = oldValue;
            Record.CustomNew = newValue;
        }

        private ChangeStep Begin(Hive hive, string path, string name)
        {
            var old = _reg.Get(hive, path, name);
            return new ChangeStep
            {
                Hive = hive.ToString(), Path = path, Name = name,
                OldKind = old?.Kind.ToString(), OldData = old?.AsText()
            };
        }

        private string? FirstMissing(Hive hive, string path)
        {
            var parts = path.Split('\\');
            for (int i = 1; i <= parts.Length; i++)
            {
                var p = string.Join("\\", parts.Take(i));
                if (!_reg.KeyExists(hive, p)) return p;
            }
            return null;
        }

        internal static List<KeyCopy> CopyTree(IRegistryStore reg, Hive hive, string path)
        {
            var list = new List<KeyCopy>();
            void Walk(string p, int depth)
            {
                if (depth > 32 || list.Count > 5000) throw new InvalidOperationException("Chave grande demais para copiar.");
                var copy = new KeyCopy { Path = p };
                foreach (var n in reg.ValueNames(hive, p))
                {
                    var v = reg.Get(hive, p, n);
                    if (v != null) copy.Values.Add(new ValueCopy { Name = n, Kind = v.Kind.ToString(), Data = v.AsText() });
                }
                list.Add(copy);
                foreach (var s in reg.SubKeys(hive, p)) Walk(p + "\\" + s, depth + 1);
            }
            Walk(path, 0);
            return list;
        }
    }

    /// <summary>
    /// Histórico de tudo que o CMOptimizer mudou. Mantém uma linha por ajuste, sempre com o valor
    /// original (o de antes da primeira mudança), para "Desfazer" voltar exatamente ao que era.
    /// </summary>
    public sealed class ChangeHistory
    {
        private readonly IRegistryStore _reg;
        private readonly string? _file;
        private readonly object _gate = new();
        private List<ChangeRecord> _records;

        /// <summary>Como desfazer cada mudança que não é do Registro: (alvo, valor antigo).</summary>
        public Dictionary<string, Action<string, string>> CustomUndo { get; } = new();

        internal static readonly HashSet<string> AdminKinds = new() { "servico", "tarefa", "hibernacao", "dns", "atalho-todos", "compressao-memoria" };

        public event Action<ChangeRecord>? Undone;
        public event Action? Changed;

        public ChangeHistory(IRegistryStore reg, string? file)
        {
            _reg = reg;
            _file = file;
            _records = (file == null ? null : Json.Load<List<ChangeRecord>>(file)) ?? new List<ChangeRecord>();
        }

        /// <summary>HKLM e as chaves "Policies" só aceitam gravação de administrador.</summary>
        public static bool PathNeedsAdmin(Hive hive, string path) =>
            hive == Hive.LocalMachine || hive == Hive.Users ||
            ("\\" + path + "\\").IndexOf("\\Policies\\", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>Da mais nova para a mais antiga. Vale a ordem em que entraram: várias podem ter a mesma hora.</summary>
        public IReadOnlyList<ChangeRecord> Records { get { lock (_gate) return Enumerable.Reverse(_records).ToList(); } }

        /// <summary>
        /// Mudanças do Registro que alguém trocou depois, quase sempre uma atualização do Windows. O que o próprio Windows
        /// apaga de propósito ao reiniciar não conta.
        /// </summary>
        public List<ChangeRecord> Drifted()
        {
            var list = Records;
            return list.Where(r => r.Steps.Any(s => !s.IsKey && !Same(_reg.Get(s.HiveValue, s.Path, s.Name), s))).ToList();
            static bool Same(RegValue? now, ChangeStep s) => SharedText.Is(s) ? SharedText.Holds(now?.AsText(), s.OldData, s.NewData) : s.NewKind == null ? now == null : now != null && now.AsText() == (s.NewData ?? "");
        }

        public ChangeRecord? ForSource(string source) { lock (_gate) return _records.FirstOrDefault(r => r.Source == source); }

        /// <summary>
        /// Executa <paramref name="work"/> registrando o antes de cada mudança.
        /// Se algo falhar no meio, volta o que já tinha sido mudado e relança o erro.
        /// </summary>
        public ChangeRecord? Apply(string source, string title, Action<ChangeTransaction> work)
        {
            lock (_gate)
            {
                var rec = new ChangeRecord
                {
                    Id = Guid.NewGuid().ToString("N"),
                    When = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                    Source = source, Title = title
                };
                var tx = new ChangeTransaction(_reg, rec);
                try
                {
                    work(tx);
                }
                catch (Exception ex)
                {
                    Log.Error($"Falha ao aplicar \"{title}\"; voltando o que já tinha mudado", ex);
                    try { Revert(rec); } catch (Exception ex2) { Log.Error("Falha ao voltar atrás", ex2); }
                    throw;
                }

                var previous = _records.FirstOrDefault(r => r.Source == source);
                if (previous != null)
                {
                    Merge(previous, rec);
                    foreach (var s in rec.Steps) ReadNow(s);
                    _records.Remove(previous);
                    // Voltou ao original por escolha da pessoa: a chave que o app criou no caminho sai junto, se estiver vazia.
                    foreach (var s in rec.Steps.Where(s => s.NoNetChange && !s.IsKey && s.NewKind == null && s.CreatedFrom != null)) RemoveIfEmpty(s.HiveValue, s.Path, s.CreatedFrom!);
                }
                rec.Steps.RemoveAll(s => s.NoNetChange);
                if (rec.CustomKind != null && rec.CustomOld == rec.CustomNew) rec.CustomKind = null;

                bool keep = rec.Steps.Count > 0 || rec.CustomKind != null;
                if (keep) _records.Add(rec);
                Save();
                Log.Info($"Mudança aplicada: {title} ({source}, {rec.Steps.Count} passos no Registro)");
                RaiseChanged();
                return keep ? rec : null;
            }
        }

        /// <summary>Atualiza o "depois" de um passo com o que está no Registro agora.</summary>
        private void ReadNow(ChangeStep s)
        {
            if (s.IsKey)
            {
                // Uma chave recriada com outro conteúdo não é a original: continua contando como mudança.
                s.NewKeyExists = _reg.KeyExists(s.HiveValue, s.Path) && (!s.OldKeyExisted || SameTree(s));
                return;
            }
            var v = _reg.Get(s.HiveValue, s.Path, s.Name);
            s.NewKind = v?.Kind.ToString();
            s.NewData = v?.AsText();
        }

        private bool SameTree(ChangeStep s)
        {
            static string Flat(IEnumerable<KeyCopy> keys) => string.Join("\n", keys.OrderBy(k => k.Path, StringComparer.OrdinalIgnoreCase)
                .Select(k => k.Path + "|" + string.Join("|", k.Values.OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase).Select(v => $"{v.Name}={v.Kind}:{v.Data}"))));
            return s.Copy != null && string.Equals(Flat(s.Copy), Flat(ChangeTransaction.CopyTree(_reg, s.HiveValue, s.Path)), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Tira de um "antes" a troca que outro passo tinha feito no mesmo texto.</summary>
        private static void Without(ChangeStep s, ChangeStep other)
        {
            s.OldData = SharedText.Patch(s.OldData, other.NewData, other.OldData);
            if (s.OldData.Length > 0) return; // sem opção nenhuma, é como se o valor não existisse
            (s.OldKind, s.OldData) = (null, null);
            s.CreatedFrom ??= other.CreatedFrom;
        }

        private static void Merge(ChangeRecord previous, ChangeRecord current)
        {
            // Apagar uma chave que o próprio app tinha criado é voltar ao original, não uma mudança nova.
            foreach (var s in current.Steps.Where(s => s.IsKey && s.OldKeyExisted))
                if (previous.Steps.Any(p => p.CreatedFrom != null && p.Hive == s.Hive && (s.Path + "\\").StartsWith(p.CreatedFrom + "\\", StringComparison.OrdinalIgnoreCase)))
                {
                    s.OldKeyExisted = false;
                    s.Copy = null;
                }
            int first = 0; // os passos antigos entram antes: ao desfazer, são os últimos
            foreach (var old in previous.Steps)
            {
                var same = current.Steps.FirstOrDefault(s => s.Key == old.Key);
                if (same == null) { current.Steps.Insert(first++, old); continue; }
                if (SharedText.Is(old)) Without(same, old);
                else (same.OldKind, same.OldData) = (old.OldKind, old.OldData);
                same.OldKeyExisted = old.OldKeyExisted;
                same.CreatedFrom = old.CreatedFrom ?? same.CreatedFrom;
                same.Copy = old.Copy ?? (old.OldKeyExisted ? same.Copy : null);
            }
            if (previous.CustomKind == null) return;
            if (current.CustomKind == null)
            {
                current.CustomKind = previous.CustomKind;
                current.CustomTarget = previous.CustomTarget;
                current.CustomOld = previous.CustomOld;
                current.CustomNew = previous.CustomNew;
            }
            else if (current.CustomKind == previous.CustomKind && current.CustomTarget == previous.CustomTarget)
            {
                current.CustomOld = previous.CustomOld;
            }
        }

        public void Undo(string id)
        {
            ChangeRecord? rec;
            lock (_gate)
            {
                rec = _records.FirstOrDefault(r => r.Id == id);
                if (rec == null) return;
                Revert(rec);
                _records.Remove(rec);
                // Quem divide um texto com o ajuste desfeito passa a contar como se ele nunca tivesse existido.
                foreach (var s in rec.Steps.Where(SharedText.Is))
                    foreach (var x in _records.SelectMany(r => r.Steps).Where(x => x.Key == s.Key))
                    {
                        Without(x, s);
                        x.NewData = SharedText.Patch(x.NewData, s.NewData, s.OldData);
                    }
                Save();
            }
            Log.Info("Mudança desfeita: " + rec.Title);
            Undone?.Invoke(rec);
            RaiseChanged();
        }

        /// <summary>Grava outra vez os valores de uma mudança que alguém trocou depois. O "antes" guardado continua o mesmo.</summary>
        public void Reapply(string id)
        {
            ChangeRecord? rec;
            lock (_gate)
            {
                rec = _records.FirstOrDefault(r => r.Id == id);
                if (rec == null) return;
                foreach (var s in rec.Steps.Where(s => !s.IsKey))
                    if (SharedText.Is(s)) _reg.Set(s.HiveValue, s.Path, s.Name, RegValue.S(SharedText.Patch(_reg.GetText(s.HiveValue, s.Path, s.Name), s.OldData, s.NewData)));
                    else if (s.NewKind == null) _reg.DeleteValue(s.HiveValue, s.Path, s.Name);
                    else _reg.Set(s.HiveValue, s.Path, s.Name, RegValue.Parse(s.NewKind, s.NewData ?? ""));
            }
            Log.Info("Mudança aplicada de novo: " + rec.Title);
            RaiseChanged();
        }

        /// <summary>Desfaz tudo, do mais novo para o mais antigo. Devolve o que não deu para desfazer.</summary>
        public List<(ChangeRecord Record, Exception Error)> UndoAll()
        {
            var failures = new List<(ChangeRecord, Exception)>();
            foreach (var r in Records)
            {
                try { Undo(r.Id); }
                catch (Exception ex) { Log.Error("Não deu para desfazer " + r.Title, ex); failures.Add((r, ex)); }
            }
            return failures;
        }

        /// <summary>Esquece o registro sem mexer no Windows.</summary>
        public void Forget(string id)
        {
            lock (_gate) { _records.RemoveAll(r => r.Id == id); Save(); }
            RaiseChanged();
        }

        private void Revert(ChangeRecord rec)
        {
            if (rec.CustomKind != null)
            {
                if (!CustomUndo.TryGetValue(rec.CustomKind, out var undo))
                    throw new InvalidOperationException("Não sei desfazer mudanças do tipo " + rec.CustomKind);
                undo(rec.CustomTarget ?? "", rec.CustomOld ?? "");
            }
            foreach (var s in Enumerable.Reverse(rec.Steps))
            {
                var hive = s.HiveValue;
                if (s.IsKey)
                {
                    if (s.OldKeyExisted)
                    {
                        foreach (var k in s.Copy ?? new List<KeyCopy>())
                        {
                            _reg.CreateKey(hive, k.Path);
                            foreach (var v in k.Values) _reg.Set(hive, k.Path, v.Name, RegValue.Parse(v.Kind, v.Data));
                        }
                    }
                    else RemoveIfEmpty(hive, s.Path, s.CreatedFrom ?? s.Path);
                    continue;
                }
                // Outra opção do mesmo texto pode ter mudado depois: volta só a deste ajuste.
                var text = SharedText.Is(s) ? SharedText.Patch(_reg.GetText(hive, s.Path, s.Name), s.NewData, s.OldData) : null;
                if (text is { Length: > 0 }) _reg.Set(hive, s.Path, s.Name, RegValue.S(text));
                else if (text == null && s.OldKind != null) _reg.Set(hive, s.Path, s.Name, RegValue.Parse(s.OldKind, s.OldData ?? ""));
                else
                {
                    _reg.DeleteValue(hive, s.Path, s.Name);
                    if (s.CreatedFrom != null) RemoveIfEmpty(hive, s.Path, s.CreatedFrom);
                }
            }
        }

        private void RemoveIfEmpty(Hive hive, string path, string upTo)
        {
            var p = path;
            while (p.Length >= upTo.Length && p.Split('\\').Length >= 3)
            {
                if (!_reg.KeyExists(hive, p)) { }
                else if (_reg.SubKeys(hive, p).Length > 0 || _reg.ValueNames(hive, p).Any(n => n.Length > 0 || !IsBlank(hive, p))) return;
                else _reg.DeleteKey(hive, p);
                var cut = p.LastIndexOf('\\');
                if (cut < 0) return;
                p = p.Substring(0, cut);
            }
        }

        private bool IsBlank(Hive hive, string path) => _reg.Get(hive, path, "")?.AsText() is null or "";

        private void Save()
        {
            if (_file == null) return;
            try { Json.Save(_file, _records); }
            catch (Exception ex) { Log.Error("Não deu para gravar o histórico", ex); }
        }

        private void RaiseChanged()
        {
            try { Changed?.Invoke(); } catch (Exception ex) { Log.Error("Changed", ex); }
        }
    }
}
