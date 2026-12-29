using System;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;

namespace CMOptimizer.Core
{
    /// <summary>Leitura e gravação de JSON sem bibliotecas externas.</summary>
    public static class Json
    {
        private static DataContractJsonSerializer For(Type t) =>
            new(t, new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true });

        public static string Write<T>(T value)
        {
            using var ms = new MemoryStream();
            using (var w = JsonReaderWriterFactory.CreateJsonWriter(ms, new UTF8Encoding(false), false, true, "  "))
            {
                For(typeof(T)).WriteObject(w, value);
                w.Flush();
            }
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        public static T? Read<T>(string json) where T : class
        {
            using var ms = new MemoryStream(Encoding.UTF8.GetBytes(json));
            return For(typeof(T)).ReadObject(ms) as T;
        }

        /// <summary>Grava num temporário e troca, para nunca deixar um arquivo pela metade.</summary>
        public static void Save<T>(string path, T value)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir!);
            var tmp = path + ".novo";
            File.WriteAllText(tmp, Write(value), new UTF8Encoding(false));
            if (File.Exists(path))
            {
                try { File.Replace(tmp, path, null); return; }
                catch (Exception ex) when (ex is IOException or PlatformNotSupportedException or UnauthorizedAccessException)
                {
                    // Copiar por cima, nunca apagar-e-mover: se o tmp estiver preso (antivírus), o destino continua existindo.
                    File.Copy(tmp, path, true);
                    try { File.Delete(tmp); } catch (IOException) { }
                    return;
                }
            }
            File.Move(tmp, path);
        }

        public static T? Load<T>(string path) where T : class
        {
            try
            {
                return File.Exists(path) ? Read<T>(File.ReadAllText(path, Encoding.UTF8)) : null;
            }
            catch (Exception ex)
            {
                Log.Error("Não deu para ler " + path, ex);
                try { File.Copy(path, path + ".com-erro", true); } catch { }
                return null;
            }
        }
    }
}
