using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Win32;

namespace CMOptimizer.Core
{
    public enum Hive { CurrentUser, LocalMachine, ClassesRoot, Users }

    /// <summary>Valor do Registro que sabe virar texto e voltar, para caber no histórico.</summary>
    public sealed class RegValue : IEquatable<RegValue>
    {
        public RegistryValueKind Kind { get; }
        public object Data { get; }

        public RegValue(RegistryValueKind kind, object data) { Kind = kind; Data = data; }

        public static RegValue D(int value) => new(RegistryValueKind.DWord, value);
        public static RegValue S(string value) => new(RegistryValueKind.String, value);
        public static RegValue B(byte[] value) => new(RegistryValueKind.Binary, value);

        public int? AsInt()
        {
            switch (Data)
            {
                case int i: return i;
                case long l: return unchecked((int)l);
                case string s when int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var p): return p;
                default: return null;
            }
        }

        public string AsText() => Data switch
        {
            byte[] b => string.Concat(b.Select(x => x.ToString("x2"))),
            string[] a => string.Join("\u0001", a),
            int i => unchecked((uint)i).ToString(CultureInfo.InvariantCulture),
            long l => unchecked((ulong)l).ToString(CultureInfo.InvariantCulture),
            _ => Convert.ToString(Data, CultureInfo.InvariantCulture) ?? ""
        };

        public static RegValue Parse(string kind, string text)
        {
            var k = (RegistryValueKind)Enum.Parse(typeof(RegistryValueKind), kind);
            switch (k)
            {
                case RegistryValueKind.DWord:
                    return new RegValue(k, unchecked((int)uint.Parse(text, CultureInfo.InvariantCulture)));
                case RegistryValueKind.QWord:
                    return new RegValue(k, unchecked((long)ulong.Parse(text, CultureInfo.InvariantCulture)));
                case RegistryValueKind.MultiString:
                    return new RegValue(k, text.Length == 0 ? new string[0] : text.Split('\u0001'));
                case RegistryValueKind.Binary:
                case RegistryValueKind.None:
                    var bytes = new byte[text.Length / 2];
                    for (int i = 0; i < bytes.Length; i++) bytes[i] = byte.Parse(text.Substring(i * 2, 2), NumberStyles.HexNumber);
                    return new RegValue(k, bytes);
                default:
                    return new RegValue(k, text);
            }
        }

        public bool Equals(RegValue? other) => other != null && Kind == other.Kind && AsText() == other.AsText();
        public override bool Equals(object? obj) => Equals(obj as RegValue);
        public override int GetHashCode() => AsText().GetHashCode() ^ (int)Kind;
        public override string ToString() => $"{Kind}: {AsText()}";
    }

    /// <summary>Acesso ao Registro. A interface existe para os testes usarem um Registro de mentira.</summary>
    public interface IRegistryStore
    {
        RegValue? Get(Hive hive, string path, string name);
        void Set(Hive hive, string path, string name, RegValue value);
        void DeleteValue(Hive hive, string path, string name);
        bool KeyExists(Hive hive, string path);
        void CreateKey(Hive hive, string path);
        void DeleteKey(Hive hive, string path);
        string[] SubKeys(Hive hive, string path);
        string[] ValueNames(Hive hive, string path);
    }

    public static class RegistryStoreExtensions
    {
        public static int? GetInt(this IRegistryStore r, Hive hive, string path, string name) => r.Get(hive, path, name)?.AsInt();
        public static string? GetText(this IRegistryStore r, Hive hive, string path, string name) => r.Get(hive, path, name)?.Data as string;
    }

    /// <summary>Registro real, sempre na visão de 64 bits.</summary>
    public sealed class WindowsRegistry : IRegistryStore
    {
        public static readonly WindowsRegistry Instance = new();

        private static RegistryKey Base(Hive hive) => RegistryKey.OpenBaseKey(hive switch
        {
            Hive.CurrentUser => RegistryHive.CurrentUser,
            Hive.LocalMachine => RegistryHive.LocalMachine,
            Hive.ClassesRoot => RegistryHive.ClassesRoot,
            _ => RegistryHive.Users
        }, RegistryView.Registry64);

        private static T Read<T>(Hive hive, string path, Func<RegistryKey, T> read, T fallback)
        {
            try
            {
                using var root = Base(hive);
                using var key = root.OpenSubKey(path, false);
                return key == null ? fallback : read(key);
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
            {
                return fallback;
            }
        }

        public RegValue? Get(Hive hive, string path, string name) => Read(hive, path, key =>
        {
            var data = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (data == null) return null;
            RegistryValueKind kind;
            try { kind = key.GetValueKind(name); } catch { kind = RegistryValueKind.Unknown; }
            return new RegValue(kind, data);
        }, null);

        public void Set(Hive hive, string path, string name, RegValue value)
        {
            using var root = Base(hive);
            using var key = root.CreateSubKey(path, true) ?? throw new UnauthorizedAccessException(path);
            key.SetValue(name, value.Data, value.Kind);
        }

        public void DeleteValue(Hive hive, string path, string name)
        {
            using var root = Base(hive);
            using var key = root.OpenSubKey(path, true);
            key?.DeleteValue(name, false);
        }

        public bool KeyExists(Hive hive, string path) => Read(hive, path, _ => true, false);

        public void CreateKey(Hive hive, string path)
        {
            using var root = Base(hive);
            using var key = root.CreateSubKey(path, true);
        }

        public void DeleteKey(Hive hive, string path)
        {
            // Trava: nunca apaga uma chave rasa (HKLM\SOFTWARE\Algo é o mínimo aceito).
            if (path.Split('\\').Count(p => p.Length > 0) < 3)
                throw new InvalidOperationException("Caminho do Registro raso demais para apagar: " + path);
            using var root = Base(hive);
            root.DeleteSubKeyTree(path, false);
        }

        public string[] SubKeys(Hive hive, string path) => Read(hive, path, k => k.GetSubKeyNames(), new string[0]);
        public string[] ValueNames(Hive hive, string path) => Read(hive, path, k => k.GetValueNames(), new string[0]);
    }

    /// <summary>Registro em memória para os testes e para a prévia das telas.</summary>
    public sealed class MemoryRegistry : IRegistryStore
    {
        private readonly Dictionary<string, Dictionary<string, RegValue>> _keys = new(StringComparer.OrdinalIgnoreCase);

        private static string K(Hive hive, string path) => hive + "\\" + path.Trim('\\');

        public RegValue? Get(Hive hive, string path, string name) =>
            _keys.TryGetValue(K(hive, path), out var v) && v.TryGetValue(name, out var r) ? r : null;

        public void Set(Hive hive, string path, string name, RegValue value)
        {
            CreateKey(hive, path);
            _keys[K(hive, path)][name] = value;
        }

        public void DeleteValue(Hive hive, string path, string name)
        {
            if (_keys.TryGetValue(K(hive, path), out var v)) v.Remove(name);
        }

        public bool KeyExists(Hive hive, string path) => _keys.ContainsKey(K(hive, path));

        public void CreateKey(Hive hive, string path)
        {
            var parts = path.Trim('\\').Split('\\');
            for (int i = 1; i <= parts.Length; i++)
            {
                var k = K(hive, string.Join("\\", parts.Take(i)));
                if (!_keys.ContainsKey(k)) _keys[k] = new Dictionary<string, RegValue>(StringComparer.OrdinalIgnoreCase);
            }
        }

        public void DeleteKey(Hive hive, string path)
        {
            var k = K(hive, path);
            foreach (var x in _keys.Keys.Where(x => x.Equals(k, StringComparison.OrdinalIgnoreCase) ||
                                                    x.StartsWith(k + "\\", StringComparison.OrdinalIgnoreCase)).ToList())
                _keys.Remove(x);
        }

        public string[] SubKeys(Hive hive, string path)
        {
            var k = K(hive, path) + "\\";
            return _keys.Keys.Where(x => x.StartsWith(k, StringComparison.OrdinalIgnoreCase))
                .Select(x => x.Substring(k.Length).Split('\\')[0]).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        public string[] ValueNames(Hive hive, string path) =>
            _keys.TryGetValue(K(hive, path), out var v) ? v.Keys.ToArray() : new string[0];
    }
}
