using System;
using System.IO;
using System.Text;

namespace CMOptimizer.Tests
{
    /// <summary>Pasta temporária só do teste, apagada no fim.</summary>
    internal sealed class Sandbox : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "cmo-teste-" + Guid.NewGuid().ToString("N"), "area");
        public Sandbox() => Directory.CreateDirectory(Root);

        public string File(string name, int size = 100, double ageHours = 48, byte fill = 7)
        {
            var bytes = new byte[size];
            for (int i = 0; i < size; i++) bytes[i] = (byte)(fill + i % 13);
            return Put(name, bytes, ageHours);
        }

        public string Text(string name, string text, double ageHours = 48) => Put(name, Encoding.UTF8.GetBytes(text), ageHours);

        private string Put(string name, byte[] data, double ageHours)
        {
            var p = Path.Combine(Root, name);
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            System.IO.File.WriteAllBytes(p, data);
            var when = DateTime.Now.AddHours(-ageHours);
            System.IO.File.SetCreationTime(p, when);
            System.IO.File.SetLastWriteTime(p, when);
            return p;
        }

        public void Dispose() { try { Directory.Delete(Path.GetDirectoryName(Root)!, true); } catch { } }
    }
}
