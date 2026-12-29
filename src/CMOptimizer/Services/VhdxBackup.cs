using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>Um volume candidato ao backup, com o que a tela precisa para pré-marcar e estimar.</summary>
    internal sealed class BackupVolume
    {
        public string Letter = "";
        public long UsedBytes;
        public long TotalBytes;
        /// <summary>Está no mesmo disco físico do Windows (a pré-seleção padrão da seção 18).</summary>
        public bool OnSystemDisk;
    }

    internal sealed class BackupOutcome
    {
        public bool Ok;
        public string File = "";
        public long SizeBytes;
        public string Why = "";
    }

    /// <summary>
    /// A imagem VHDX do disco do cliente no servidor (seção 18): Disk2vhd da Sysinternals por baixo,
    /// baixado sob demanda e aceito só com a assinatura Authenticode da Microsoft (a Sysinternals troca
    /// os binários sem aviso, então SHA fixo não serve — exceção documentada). O VHDX fica no \\fs,
    /// nunca no GLPI; ao GLPI vai só a linha com caminho, tamanho e data.
    /// </summary>
    internal static class VhdxBackup
    {
        public const string DownloadUrl = "https://download.sysinternals.com/files/Disk2vhd.zip";

        /// <summary>Margem da seção 18: o destino precisa de usado × 1,1 livre.</summary>
        public const double SpaceMargin = 1.1;

        public static string? Locate(string toolsFolder) =>
            Environment.Is64BitOperatingSystem
                ? BenchTools.Find(toolsFolder, "disk2vhd64.exe") ?? BenchTools.Find(toolsFolder, "disk2vhd.exe")
                : BenchTools.Find(toolsFolder, "disk2vhd.exe");

        /// <summary>Baixa o zip oficial, confere a assinatura e deixa o executável no kit. Devolve o caminho dele.</summary>
        public static async Task<string> Download(string toolsFolder, CancellationToken ct = default)
        {
            Directory.CreateDirectory(toolsFolder);
            var zip = Path.Combine(Path.GetTempPath(), "cmo-disk2vhd.zip");
            using (var http = Web.Client(TimeSpan.FromMinutes(5)))
            using (var from = await http.GetStreamAsync(DownloadUrl).ConfigureAwait(false))
            using (var to = File.Create(zip))
                await from.CopyToAsync(to, 1 << 16, ct).ConfigureAwait(false);
            try
            {
                using var open = ZipFile.OpenRead(zip);
                foreach (var entry in open.Entries)
                {
                    var name = entry.Name.ToLowerInvariant();
                    if (name is not ("disk2vhd.exe" or "disk2vhd64.exe" or "eula.txt")) continue;
                    var dest = Path.Combine(toolsFolder, entry.Name);
                    entry.ExtractToFile(dest, overwrite: true);
                    if (name.EndsWith(".exe", StringComparison.Ordinal) && !SignedByMicrosoft(dest))
                    {
                        File.Delete(dest);
                        throw new InvalidOperationException(
                            "O Disk2vhd baixado não tem a assinatura da Microsoft: não vai ser usado. Baixe à mão do site da Sysinternals e ponha em ferramentas-bancada.");
                    }
                }
            }
            finally
            {
                try { File.Delete(zip); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Zip do Disk2vhd ficou no temporário: " + ex.Message); }
            }
            return Locate(toolsFolder)
                ?? throw new InvalidOperationException("O zip da Sysinternals veio sem o executável do Disk2vhd.");
        }

        /// <summary>Assinatura Authenticode válida (WinVerifyTrust) e da Microsoft (assunto do certificado).</summary>
        internal static bool SignedByMicrosoft(string file)
        {
            try
            {
                if (!Native.TrustedSignature(file)) return false;
                using var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(file));
                return cert.Subject.Contains("O=Microsoft Corporation");
            }
            catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or IOException)
            {
                Log.Warn("Assinatura do Disk2vhd: " + ex.Message);
                return false;
            }
        }

        /// <summary>Os volumes fixos com letra. No Windows 7 (sem MSFT_Partition) ninguém se diz do disco
        /// do sistema e a tela pré-marca só o C:.</summary>
        public static List<BackupVolume> Volumes()
        {
            int? systemDisk = DiskOf(Environment.GetFolderPath(Environment.SpecialFolder.Windows).Substring(0, 1));
            var list = new List<BackupVolume>();
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                    var letter = d.Name.Substring(0, 2);
                    list.Add(new BackupVolume
                    {
                        Letter = letter,
                        UsedBytes = d.TotalSize - d.TotalFreeSpace,
                        TotalBytes = d.TotalSize,
                        OnSystemDisk = systemDisk != null && DiskOf(letter.Substring(0, 1)) == systemDisk
                    });
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Backup, volume " + d.Name + ": " + ex.Message); }
            }
            return list;
        }

        private static int? DiskOf(string letter) => (int?)Wmi.Query(@"root\Microsoft\Windows\Storage",
            $"SELECT DiskNumber FROM MSFT_Partition WHERE DriveLetter = '{letter}'").FirstOrDefault()?.Num("DiskNumber");

        /// <summary>os_14181_adriana_DESKTOP-OS15EOH.vhdx — a nomenclatura da OS, sem acento nem caractere estranho.</summary>
        public static string SuggestName(string ticket, string person, string host)
        {
            var parts = new[]
            {
                Clean(ticket).Length > 0 ? "os_" + Clean(ticket) : "",
                Clean(person.Trim().Split(' ')[0]).ToLowerInvariant(),
                Clean(host)
            }.Where(p => p.Length > 0);
            var name = string.Join("_", parts);
            return (name.Length > 0 ? name : "backup") + ".vhdx";
        }

        private static string Clean(string s)
        {
            var plain = new string(s.Trim().Normalize(NormalizationForm.FormD)
                .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
            return Regex.Replace(plain, "[^A-Za-z0-9-]+", "_").Trim('_');
        }

        /// <summary>Espaço livre no destino; aceita \\fs\..., que o DriveInfo recusa. Nulo = nem isso deu.</summary>
        public static long? FreeAt(string folder)
        {
            try { return Native.GetDiskFreeSpaceEx(folder.TrimEnd('\\') + "\\", out var free, out _, out _) ? (long)free : null; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Backup, espaço em " + folder + ": " + ex.Message); return null; }
        }

        /// <summary>O serviço de Cópias de Sombra dá para usar? Frase de aviso quando não; nulo quando sim.</summary>
        public static string? VssWarning()
        {
            try
            {
                using var vss = new System.ServiceProcess.ServiceController("VSS");
                return vss.StartType == System.ServiceProcess.ServiceStartMode.Disabled
                    ? "O serviço de Cópias de Sombra (VSS) está desativado: a foto a quente não vai sair. Reative-o em services.msc antes."
                    : null;
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                Log.Warn("Backup, serviço VSS: " + ex.Message);
                return null;
            }
        }

        /// <summary>
        /// As pré-checagens da seção 18, puras para os testes: impedimento para o fluxo, aviso só conta.
        /// freeBytes/vssWarning vêm de <see cref="FreeAt"/> e <see cref="VssWarning"/> na tela.
        /// </summary>
        public static (List<string> Errors, List<string> Warnings) Preflight(
            IReadOnlyList<BackupVolume> chosen, string destFolder, string? bitLocker, long? freeBytes, string? vssWarning)
        {
            var errors = new List<string>();
            var warnings = new List<string>();
            long used = chosen.Sum(v => v.UsedBytes);
            if (chosen.Count == 0) errors.Add("Marque pelo menos um volume para copiar.");
            if (destFolder.Trim().Length == 0) errors.Add("Diga a pasta de destino no servidor.");
            else if (freeBytes == null) errors.Add($"Não deu para medir o espaço livre em {destFolder}. A pasta existe? A sessão da aba Servidor está de pé?");
            else if (used > 0 && freeBytes < (long)(used * SpaceMargin))
                errors.Add($"Falta espaço no destino: {Fmt.Bytes(freeBytes.Value)} livres para {Fmt.Bytes(used)} usados (precisa de {Fmt.Bytes((long)(used * SpaceMargin))}).");
            if (bitLocker is { } bl && (bl.Contains("ativo") || bl.Contains("criptografando")))
                warnings.Add("Tem volume com BitLocker: a imagem sai EM CLARO (destravada). A restauração não terá BitLocker — religar depois, se o cliente usa.");
            if (vssWarning is { } vss) warnings.Add(vss);
            return (errors, warnings);
        }

        /// <summary>
        /// Roda o Disk2vhd e acompanha pelo crescimento do arquivo no destino. O formato sai do nome
        /// (.vhdx); -accepteula evita a janela da licença no primeiro uso.
        /// </summary>
        public static async Task<BackupOutcome> Run(string exe, IReadOnlyList<string> letters, string destFile,
            long targetBytes, IProgress<(long Done, long Target)>? progress, CancellationToken ct = default)
        {
            var args = "-accepteula " + string.Join(" ", letters) + " \"" + destFile + "\"";
            Log.Info("Backup: disk2vhd " + args);
            var running = Runner.Run(exe, args, null, ct);
            // O cancelamento fica por conta do Runner: ele vê o ct, mata o disk2vhd e lança. Só sair
            // do laço quando o processo acabou garante o arquivo solto para quem apaga o parcial.
            while (!running.IsCompleted)
            {
                await Task.WhenAny(running, Task.Delay(2000)).ConfigureAwait(false);
                progress?.Report((SizeOf(destFile), targetBytes));
            }
            var r = await running.ConfigureAwait(false);
            var size = SizeOf(destFile);
            if (r.ExitCode == 0 && Plausible(size, targetBytes))
                return new BackupOutcome { Ok = true, File = destFile, SizeBytes = size };
            return new BackupOutcome
            {
                Ok = false,
                File = destFile,
                SizeBytes = size,
                Why = r.ExitCode != 0
                    ? $"O disk2vhd terminou com o código {r.ExitCode}. Confira o VSS e o espaço no destino."
                    : $"O arquivo ficou pequeno demais ({Fmt.Bytes(size)} para {Fmt.Bytes(targetBytes)} usados): a cópia não é confiável."
            };
        }

        private static long SizeOf(string file)
        {
            try { return new FileInfo(file).Length; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
        }

        /// <summary>Um VHDX dinâmico comprime o vazio, mas não some com o usado: menos de ~3% é falha.</summary>
        internal static bool Plausible(long sizeBytes, long usedBytes) =>
            sizeBytes > 0 && (usedBytes <= 0 || sizeBytes >= usedBytes / 33);

        /// <summary>A linha do campo "Bancada backup", da ficha e do relatório: caminho, tamanho e data.</summary>
        public static string Line(string file, long sizeBytes) =>
            $"{file} ({Fmt.Bytes(sizeBytes)}) em {DateTime.Now.ToString("dd/MM/yyyy HH:mm", Fmt.Culture)}";
    }
}
