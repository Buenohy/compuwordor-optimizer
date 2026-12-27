using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    public sealed class UpdateItem
    {
        public string Title { get; internal set; } = "";
        public string Kb { get; internal set; } = "";
        public long Size { get; internal set; }
        public bool IsDriver { get; internal set; }
        public string Kind { get; internal set; } = "";
        public string? Info { get; internal set; }
        internal object Raw = null!;
    }

    /// <summary>Um driver oferecido pelo Windows Update.</summary>
    internal sealed class WindowsDriver
    {
        public UpdateItem Item = new();
        public string HardwareId = "";
        public DateTime? Date;
    }

    public sealed class UpdateHistoryItem
    {
        public string Title { get; internal set; } = "";
        public DateTime Date { get; internal set; }
        public bool Ok { get; internal set; }
        public string Result { get; internal set; } = "";
    }

    public sealed class UpdateStatus
    {
        public DateTime? LastSearch { get; internal set; }
        public DateTime? LastInstall { get; internal set; }
        public bool RebootRequired { get; internal set; }
        public bool Known { get; internal set; }
    }

    public sealed class InstallResult
    {
        public bool Ok { get; internal set; }
        public bool Reboot { get; internal set; }
        /// <summary>A pessoa pediu para parar antes de instalar.</summary>
        public bool Stopped { get; internal set; }
        /// <summary>O Windows aceitou o driver, mas nenhum dispositivo trocou.</summary>
        public bool Kept { get; internal set; }
        public string Message { get; internal set; } = "";
    }

    /// <summary>
    /// Conversa com o Windows Update pela API oficial (Windows Update Agent). É o mesmo motor da
    /// tela de Configurações: as atualizações vêm da Microsoft e aparecem no histórico do Windows.
    /// </summary>
    public static class WindowsUpdateService
    {
        private static object? _session;

        private static dynamic New(string progId)
        {
            var t = Type.GetTypeFromProgID(progId) ?? throw new InvalidOperationException("O Windows Update não está disponível neste PC.");
            return Activator.CreateInstance(t);
        }

        private static dynamic Session
        {
            get
            {
                if (_session != null) return _session;
                dynamic s = New("Microsoft.Update.Session");
                try { s.ClientApplicationID = "CMOptimizer"; } catch { }
                _session = s;
                return s;
            }
        }

        public static Task<UpdateStatus> Status() => Task.Run(() =>
        {
            if (Samples.UpdateStatus != null) return Samples.UpdateStatus();
            var r = new UpdateStatus { RebootRequired = PendingReboot.ForUpdates() };
            try
            {
                dynamic au = New("Microsoft.Update.AutoUpdate");
                r.LastSearch = Date(au.Results.LastSearchSuccessDate);
                r.LastInstall = Date(au.Results.LastInstallationSuccessDate);
                r.Known = true;
            }
            catch (Exception ex) { Log.Warn("Estado do Windows Update: " + ex.Message); }
            return r;
        });

        // A API devolve datas em UTC.
        private static DateTime? Date(object? v) => v is DateTime d && d.Year > 2000 ? DateTime.SpecifyKind(d, DateTimeKind.Utc).ToLocalTime() : null;

        public static Task<List<UpdateItem>> Search() => Task.Run(() =>
        {
            if (Samples.Updates != null) return Samples.Updates();
            try
            {
                dynamic searcher = Session.CreateUpdateSearcher();
                dynamic result = searcher.Search("IsInstalled=0 and IsHidden=0");
                var list = new List<UpdateItem>();
                foreach (dynamic u in result.Updates)
                {
                    var kbs = new List<string>();
                    try { foreach (object kb in u.KBArticleIDs) kbs.Add("KB" + kb); } catch { }
                    long size = 0;
                    try { size = (long)(decimal)u.MaxDownloadSize; } catch { }
                    bool driver = (int)u.Type == 2;
                    string kind = driver ? "Driver" : "Atualização";
                    try
                    {
                        foreach (dynamic c in u.Categories)
                        {
                            string id = ((string)c.CategoryID).ToLowerInvariant();
                            if (id == "0fa1201d-4330-4fa8-8ae9-b877473b6441") { kind = "Segurança"; break; }
                            if (id == "e0789628-ce08-4437-be74-2495b842f43b") { kind = "Definições de vírus"; break; }
                        }
                    }
                    catch { }
                    string? info = null;
                    try { info = (string?)u.SupportUrl; } catch { }
                    list.Add(new UpdateItem { Title = (string)u.Title, Kb = string.Join(", ", kbs), Size = size, IsDriver = driver, Kind = kind, Info = info, Raw = u });
                }
                Log.Info($"Windows Update: {list.Count} atualizações disponíveis");
                return list.OrderBy(u => u.IsDriver).ThenBy(u => u.Title).ToList();
            }
            catch (COMException ex) { throw new InvalidOperationException(Explain(ex.ErrorCode), ex); }
        });

        /// <summary>Os drivers que o Windows Update instalaria neste PC, com o identificador do dispositivo de cada um.</summary>
        internal static Task<List<WindowsDriver>> Drivers() => Task.Run(() =>
        {
            if (Samples.WindowsDrivers != null) return Samples.WindowsDrivers();
            const string basic = "IsInstalled=0 and IsHidden=0 and Type='Driver'";
            try
            {
                dynamic searcher = Session.CreateUpdateSearcher();
                dynamic result;
                // Inclui os da tela "Atualizações opcionais"; Windows antigos não conhecem esse critério.
                try { result = searcher.Search($"({basic}) or ({basic} and DeploymentAction='OptionalInstallation')"); }
                catch (COMException ex) { Log.Warn($"Drivers opcionais: 0x{ex.ErrorCode:X8}"); result = searcher.Search(basic); }
                var list = new List<WindowsDriver>();
                foreach (dynamic u in result.Updates)
                {
                    var item = new UpdateItem { Title = (string)u.Title, IsDriver = true, Kind = "Driver", Raw = u };
                    try { item.Size = (long)(decimal)u.MaxDownloadSize; } catch { }
                    var d = new WindowsDriver { Item = item };
                    try { d.HardwareId = (string)u.DriverHardwareID ?? ""; } catch (Exception ex) { Log.Warn("Driver sem identificador: " + ex.Message); }
                    try { d.Date = (DateTime)u.DriverVerDate; } catch { }
                    if (d.HardwareId.Length > 0 && list.All(x => x.Item.Title != item.Title || !x.HardwareId.Same(d.HardwareId))) list.Add(d);
                }
                Log.Info($"Windows Update: {list.Count} drivers disponíveis");
                return list;
            }
            catch (COMException ex) { throw new InvalidOperationException(Explain(ex.ErrorCode), ex); }
        });

        /// <summary>Baixa e instala uma atualização. Precisa de administrador.</summary>
        public static Task<InstallResult> Install(UpdateItem item, Action<string> step) => Task.Run(() =>
        {
            try
            {
                dynamic u = item.Raw;
                if (!(bool)u.EulaAccepted) u.AcceptEula();
                dynamic coll = New("Microsoft.Update.UpdateColl");
                coll.Add(u);

                if (!(bool)u.IsDownloaded)
                {
                    step("Baixando");
                    dynamic downloader = Session.CreateUpdateDownloader();
                    downloader.Updates = coll;
                    dynamic d = downloader.Download();
                    if ((int)d.ResultCode is not (2 or 3))
                        return new InstallResult { Message = "O download falhou. " + Explain((int)d.HResult) };
                }
                step("Instalando");
                dynamic installer = Session.CreateUpdateInstaller();
                installer.Updates = coll;
                dynamic r = installer.Install();
                bool ok = (int)r.ResultCode is 2 or 3;
                var result = new InstallResult
                {
                    Ok = ok, Reboot = (bool)r.RebootRequired,
                    Message = ok ? (bool)r.RebootRequired ? "Instalada. Reinicie para concluir." : "Instalada." : "A instalação falhou. " + Explain((int)r.GetUpdateResult(0).HResult)
                };
                Log.Info($"Atualização \"{item.Title}\": {result.Message}");
                return result;
            }
            catch (COMException ex)
            {
                Log.Error("Instalar atualização", ex);
                return new InstallResult { Message = Explain(ex.ErrorCode) };
            }
        });

        public static Task<List<UpdateHistoryItem>> History(int max = 40) => Task.Run(() =>
        {
            if (Samples.UpdateHistory != null) return Samples.UpdateHistory();
            var list = new List<UpdateHistoryItem>();
            try
            {
                dynamic searcher = Session.CreateUpdateSearcher();
                int total = (int)searcher.GetTotalHistoryCount();
                if (total == 0) return list;
                foreach (dynamic h in searcher.QueryHistory(0, Math.Min(total, max * 2)))
                {
                    string title = (string?)h.Title ?? "";
                    if (title.Length == 0) continue;
                    int code = (int)h.ResultCode;
                    list.Add(new UpdateHistoryItem
                    {
                        Title = title,
                        Date = DateTime.SpecifyKind((DateTime)h.Date, DateTimeKind.Utc).ToLocalTime(),
                        Ok = code is 2 or 3,
                        Result = code is 2 or 3 ? (int)h.Operation == 2 ? "Removida" : "Instalada" : code == 5 ? "Cancelada" : "Falhou"
                    });
                    if (list.Count >= max) break;
                }
            }
            catch (Exception ex) { Log.Warn("Histórico do Windows Update: " + ex.Message); }
            return list;
        });

        internal static string Explain(int code)
        {
            switch (unchecked((uint)code))
            {
                case 0x8024402C: case 0x80240438: case 0x8024402F: case 0x80072EE2: case 0x80072EE7: case 0x80072EFD: case 0x80072EFE: case 0x8024401C:
                    return "Sem conexão com os servidores da Microsoft. Confira a internet na página Rede.";
                case 0x80070422:
                    return "O serviço Windows Update está desativado. Use o reparo do Windows Update.";
                case 0x80240016:
                    return "Outra instalação está em andamento ou o PC precisa reiniciar. Reinicie e tente de novo.";
                case 0x80240044: case 0x80070005:
                    return "Precisa de administrador.";
                case 0x80070070:
                    return "Falta espaço em disco. Faça uma limpeza e tente de novo.";
                case 0x8024001E: case 0x8024000B: case 0x8024000C:
                    return "O Windows Update interrompeu o pedido. Tente de novo.";
                case 0x8024A005: case 0x80242014:
                    return "Falta reiniciar o PC para terminar uma atualização anterior.";
                case 0x80240017:
                    return "A atualização não serve para este PC.";
                case 0x800F0922: case 0x800F081F: case 0x80073712:
                    return "Arquivos do Windows estão danificados. Rode o reparo do sistema e tente de novo.";
                default:
                    return $"Código 0x{code:X8}.";
            }
        }
    }
}
