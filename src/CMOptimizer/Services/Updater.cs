using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>Ficha de uma versão publicada: o arquivo versao.json (ou versao-x32.json) que acompanha cada publicação no GitHub.</summary>
    [DataContract]
    public sealed class ReleaseInfo
    {
        [DataMember(Name = "versao", Order = 0)] public string Version { get; set; } = "";
        [DataMember(Name = "arquivo", Order = 1)] public string File { get; set; } = "";
        [DataMember(Name = "tamanho", Order = 2)] public long Size { get; set; }
        [DataMember(Name = "sha256", Order = 3)] public string Sha256 { get; set; } = "";
        [DataMember(Name = "notas", Order = 4)] public string Notes { get; set; } = "";
        [DataMember(Name = "assinatura", Order = 5)] public string Signature { get; set; } = "";

        /// <summary>O texto que é assinado: mudar qualquer campo invalida a assinatura.</summary>
        internal byte[] Signed => Encoding.UTF8.GetBytes(string.Join("\n", "CMOptimizer", Version, File, Size.ToString(System.Globalization.CultureInfo.InvariantCulture), Sha256, Notes));

        internal Version Number => new(Version);

        /// <summary>Confere a assinatura e o formato de cada campo. Lança erro se algo não estiver certo.</summary>
        internal void Verify(string publicKey)
        {
            bool ok;
            try
            {
                using var rsa = new RSACryptoServiceProvider { PersistKeyInCsp = false };
                rsa.FromXmlString(publicKey);
                ok = rsa.VerifyData(Signed, Convert.FromBase64String(Signature ?? ""), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            }
            catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentNullException) { ok = false; }
            if (!ok) throw new InvalidDataException("A versão publicada não tem a assinatura da Compuword.");
            if (!Regex.IsMatch(Version, @"^\d{1,4}\.\d{1,4}\.\d{1,4}$") || !Regex.IsMatch(File, @"^[A-Za-z0-9._-]+\.exe$") || !Regex.IsMatch(Sha256, "^[0-9a-f]{64}$") || Size is <= 0 or > 200_000_000)
                throw new InvalidDataException("A ficha da versão publicada está incompleta.");
        }
    }

    public enum UpdatePhase { Idle, Checking, Downloading, NeedsAdmin, Ready, Failed }

    /// <summary>Procura versão nova no GitHub, baixa, confere e troca o programa. Quem reabre o app é a tela.</summary>
    public sealed class Updater
    {
        internal const string SwapSwitch = "--trocar-versao";
        /// <summary>Cada arquitetura tem a sua ficha. A do x64 guarda o nome que as versões até a 1.3 procuram.</summary>
        internal static string Sheet => AppPaths.Arch == "x64" ? "versao.json" : "versao-" + AppPaths.Arch + ".json";

        public UpdatePhase Phase { get; private set; }
        /// <summary>A versão nova, quando há uma.</summary>
        public ReleaseInfo? Found { get; private set; }
        public double? Progress { get; private set; }
        public string? Problem { get; private set; }
        public DateTime? LastCheck { get; private set; }
        /// <summary>Muda fora da linha da tela.</summary>
        public event Action? Changed;

        private readonly string _site, _key, _exe, _folder;
        private readonly Version _current;

        public Updater() : this(Compuword.Releases, Compuword.UpdateKey, AppPaths.Exe, AppPaths.Updates, Assembly.GetExecutingAssembly().GetName().Version) { }
        internal Updater(string site, string key, string exe, string folder, Version current) { _site = site; _key = key; _exe = exe; _folder = folder; _current = current; }

        private void Set(UpdatePhase phase, double? progress = null, string? problem = null)
        {
            Phase = phase; Progress = progress; Problem = problem;
            Changed?.Invoke();
        }

        /// <summary>Faz tudo que dá sem incomodar. No fim, Phase diz se há algo para reabrir ou autorizar.</summary>
        /// <param name="skip">Versão que já deu problema neste PC.</param>
        public async Task Run(string? skip = null)
        {
            if (Phase is UpdatePhase.Checking or UpdatePhase.Downloading or UpdatePhase.Ready) return;
            Set(UpdatePhase.Checking);
            try
            {
                ReleaseInfo info;
                using (var http = Web.Client(TimeSpan.FromSeconds(25)))
                using (var r = await http.GetAsync(_site + "/latest/download/" + Sheet).ConfigureAwait(false))
                {
                    r.EnsureSuccessStatusCode();
                    info = Json.Read<ReleaseInfo>(await r.Content.ReadAsStringAsync().ConfigureAwait(false)) ?? throw new InvalidDataException("A ficha da versão publicada está vazia.");
                }
                info.Verify(_key);
                LastCheck = DateTime.Now;
                if (info.Number <= Trim(_current) || info.Version == skip) { Found = null; Set(UpdatePhase.Idle); return; }

                Found = info;
                Set(UpdatePhase.Downloading);
                var file = await Fetch(info).ConfigureAwait(false);
                if (!SelfUpdate.CanWrite(Path.GetDirectoryName(_exe)!)) { Set(UpdatePhase.NeedsAdmin); return; }
                SelfUpdate.Swap(_exe, file);
                SelfUpdate.NoteVersion(_exe, info.Version);
                Set(UpdatePhase.Ready);
            }
            catch (Exception ex)
            {
                Log.Warn("Atualização: " + ex.GetBaseException().Message);
                Set(UpdatePhase.Failed, null, ex is InvalidDataException or UnauthorizedAccessException or IOException ? ex.Message : "Não deu para falar com o servidor de atualizações.");
            }
        }

        private async Task<string> Fetch(ReleaseInfo info)
        {
            Directory.CreateDirectory(_folder);
            var file = Path.Combine(_folder, "CMOptimizer-" + info.Version + ".exe");
            Json.Save(Path.Combine(_folder, "versao.json"), info);
            if (!File.Exists(file) || !FileHash.Sha256(file).Same(info.Sha256))
            {
                var clock = Stopwatch.StartNew();
                await Web.Download($"{_site}/download/v{info.Version}/{info.File}", file, info.Sha256, p =>
                {
                    if (clock.ElapsedMilliseconds < 120) return;
                    clock.Restart();
                    Set(UpdatePhase.Downloading, p);
                }).ConfigureAwait(false);
            }
            SelfUpdate.CheckProgram(file, info);
            return file;
        }

        /// <summary>Programa instalado para todos: a troca é feita por ele mesmo, aberto como administrador. Devolve false se a pessoa não autorizar.</summary>
        public async Task<bool> SwapAsAdmin()
        {
            if (Phase != UpdatePhase.NeedsAdmin || Found == null) return false;
            try
            {
                var code = await Task.Run(() =>
                {
                    using var p = Process.Start(new ProcessStartInfo(_exe, SwapSwitch + " " + Runner.Quote(_folder)) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden })!;
                    p.WaitForExit();
                    return p.ExitCode;
                });
                if (code == 0) { Set(UpdatePhase.Ready); return true; }
                Set(UpdatePhase.Failed, null, "A troca de versão não terminou. O Compuword Optimizer continua na versão atual.");
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { Log.Info("Atualização não autorizada agora."); }
            return false;
        }

        /// <summary>
        /// O lado administrador da troca. Não confia na pasta que recebeu, porque outros programas podem mexer nela: copia para a pasta
        /// do programa, onde só administradores gravam, e confere a cópia.
        /// </summary>
        internal static int SwapFrom(string folder, string exe, string key, Version current)
        {
            var copy = exe + ".conferir";
            try
            {
                var info = Json.Load<ReleaseInfo>(Path.Combine(folder, "versao.json")) ?? throw new FileNotFoundException("versao.json");
                info.Verify(key);
                if (info.Number <= Trim(current)) throw new InvalidDataException("A versão baixada não é mais nova que a instalada.");
                File.Copy(Path.Combine(folder, "CMOptimizer-" + info.Version + ".exe"), copy, true);
                if (!FileHash.Sha256(copy).Same(info.Sha256)) throw new InvalidDataException("O programa baixado não confere com o publicado.");
                SelfUpdate.CheckProgram(copy, info);
                SelfUpdate.Swap(exe, copy);
                SelfUpdate.NoteVersion(exe, info.Version);
                return 0;
            }
            catch (Exception ex) { Log.Error("Troca de versão", ex); return 1; }
            finally { try { File.Delete(copy); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
        }

        private static Version Trim(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));
    }

    /// <summary>Troca o arquivo do programa com ele aberto, e desfaz se a versão nova não abrir.</summary>
    internal static class SelfUpdate
    {
        private const string Old = ".antigo", New = ".novo";

        public static bool CanWrite(string folder)
        {
#if PREVIA
            if (Environment.GetEnvironmentVariable("CMO_SEM_ESCRITA") == "1") return false; // ensaio do programa instalado para todos
#endif
            var probe = Path.Combine(folder, "cmo-" + Guid.NewGuid().ToString("N") + ".tmp");
            try { using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { } return true; }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { return false; }
        }

        /// <summary>Garante que o arquivo é mesmo o CMOptimizer, na versão anunciada e na arquitetura deste.</summary>
        public static void CheckProgram(string file, ReleaseInfo info)
        {
            AssemblyName name;
            try { name = AssemblyName.GetAssemblyName(file); }
            catch (Exception ex) when (ex is BadImageFormatException or FileLoadException) { throw new InvalidDataException("O arquivo publicado não é o Compuword Optimizer.", ex); }
            if (name.Name != "CMOptimizer" || !name.Version.ToString().StartsWith(info.Version + ".", StringComparison.Ordinal)) throw new InvalidDataException("O arquivo publicado não é o Compuword Optimizer " + info.Version + ".");
            if (name.ProcessorArchitecture != (AppPaths.Arch == "x64" ? ProcessorArchitecture.Amd64 : ProcessorArchitecture.X86)) throw new InvalidDataException("O arquivo publicado não é o Compuword Optimizer " + AppPaths.Arch + ".");
        }

        /// <summary>O Windows não deixa sobrescrever um programa aberto, mas deixa renomear.</summary>
        public static void Swap(string exe, string fresh)
        {
            File.Copy(fresh, exe + New, true);
            var old = exe + Old;
            for (int i = 2; ; i++)
            {
                try { if (File.Exists(old)) File.Delete(old); break; }
                catch (Exception ex) when (i < 10 && ex is IOException or UnauthorizedAccessException) { old = exe + Old + i; } // ainda em uso por outra pessoa neste PC
            }
            File.Move(exe, old);
            try { File.Move(exe + New, exe); }
            catch { File.Move(old, exe); throw; }
            Log.Info("Programa trocado. O anterior ficou em " + old);
        }

        /// <summary>Volta para o programa anterior.</summary>
        public static bool Undo(string exe)
        {
            var old = Saved(exe).FirstOrDefault();
            if (old == null) return false;
            try
            {
                var bad = exe + ".com-problema";
                if (File.Exists(bad)) File.Delete(bad);
                File.Move(exe, bad);
                File.Move(old, exe);
                try { File.Delete(bad); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                return true;
            }
            catch (Exception ex) { Log.Error("Voltar a versão anterior", ex); return false; }
        }

        private static string[] Saved(string exe) =>
            Directory.GetFiles(Path.GetDirectoryName(exe)!, Path.GetFileName(exe) + Old + "*").OrderByDescending(File.GetLastWriteTimeUtc).ToArray();

        /// <summary>Apaga o que as trocas deixaram para trás.</summary>
        public static void Clean(string exe, string folder)
        {
            try
            {
                foreach (var f in Saved(exe).Concat(new[] { exe + New, exe + ".com-problema" }).Concat(Directory.Exists(folder) ? Directory.GetFiles(folder) : new string[0]))
                    try { File.Delete(f); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            catch (Exception ex) { Log.Warn("Limpar atualização: " + ex.Message); }
        }

        /// <summary>
        /// O programa portátil leva a versão no nome. Depois de uma atualização, o arquivo passa a se chamar como a versão que ele
        /// é. Quem deu outro nome ao arquivo fica com o que escolheu.
        /// </summary>
        /// <returns>O caminho novo, ou o mesmo se nada mudou.</returns>
        public static string TakeName(string exe, string version)
        {
            var named = Regex.Match(Path.GetFileName(exe), @"^CMOptimizer-(\d+\.\d+\.\d+)(-x(64|32)-Portable)?\.exe$", RegexOptions.IgnoreCase);
            if (!named.Success || named.Groups[1].Value == version) return exe;
            var to = Path.Combine(Path.GetDirectoryName(exe)!, $"CMOptimizer-{version}-{AppPaths.Arch}-Portable.exe");
            try
            {
                if (Saved(exe).Length > 0 || File.Exists(to)) return exe; // a versão anterior ainda está fechando: fica para a próxima abertura
                File.Move(exe, to);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Nome do programa: " + ex.Message); return exe; }
            Log.Info("O programa agora se chama " + Path.GetFileName(to));
            return to;
        }

        /// <summary>Atualiza a versão que aparece em "Aplicativos instalados", se este programa veio do instalador.</summary>
        public static void NoteVersion(string exe, string version)
        {
            const string path = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\CMOptimizer";
            foreach (var hive in new[] { Microsoft.Win32.RegistryHive.CurrentUser, Microsoft.Win32.RegistryHive.LocalMachine })
                try
                {
                    using var root = Microsoft.Win32.RegistryKey.OpenBaseKey(hive, Microsoft.Win32.RegistryView.Registry64);
                    using (var seen = root.OpenSubKey(path)) if (!((seen?.GetValue("InstallLocation") as string)?.Trim('"').TrimEnd('\\').Same(Path.GetDirectoryName(exe)) ?? false)) continue;
                    using var key = root.OpenSubKey(path, true);
                    key?.SetValue("DisplayVersion", version);
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException) { Log.Warn("Versão em Aplicativos: " + ex.Message); }
        }
    }
}
