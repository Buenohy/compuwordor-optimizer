using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    public enum DriverPhase { Idle, Reading, Searching, Installing }

    /// <summary>
    /// Compara o driver de cada dispositivo com o Windows Update e com o catálogo da Microsoft na internet, pelo identificador
    /// do dispositivo. Fica fora da página para continuar enquanto a pessoa usa o resto do app.
    /// </summary>
    public sealed class DriverCheck
    {
        /// <summary>O que já se sabe de um driver, para não perguntar tudo de novo a cada abertura.</summary>
        public sealed class Known
        {
            public string Key { get; set; } = "";
            public string State { get; set; } = "";
            public DriverOffer? Offer { get; set; }
            /// <summary>Sem driver nenhum: conta como problema, não como desatualizado.</summary>
            public bool Missing { get; set; }
        }

        public sealed class Saved
        {
            public string When { get; set; } = "";
            public int Build { get; set; }
            public List<Known> Items { get; set; } = new();
        }

        private readonly string? _file;
        private readonly int _build;
        private CancellationTokenSource? _cts;
        private List<DriverDevice> _devices = new();

        internal Func<List<DriverDevice>> ReadDevices;
        internal Func<CatalogClient> NewCatalog = () => new CatalogClient();
        internal Func<Task<List<WindowsDriver>>> AskWindows = WindowsUpdateService.Drivers;
        internal Func<string, Task<string?>> MakePoint = RestorePoints.Create;
        internal Func<DriverOffer, Action<string, double?>, CancellationToken, Task<InstallResult>> InstallPackage;
        internal RemovedStore Store = new(AppPaths.RemovedDrivers);
        internal Func<string, List<DriverDevice>, Task<InstallResult>> Uninstall;
        internal Func<string, Task<InstallResult>> InstallInf;
        internal Func<IEnumerable<DriverDevice>, HashSet<string>> DiskPath = DriverReader.DiskPath;
        /// <summary>O pacote ainda está instalado no Windows?</summary>
        internal Func<string, bool> Installed = inf => File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF", inf));
        internal int Pause = 1500;

        public DriverPhase Phase { get; private set; }
        /// <summary>Drivers dos fabricantes e o que está com problema.</summary>
        public List<DriverPack> Packs { get; private set; } = new();
        /// <summary>Dispositivos com o driver do próprio Windows.</summary>
        public int WindowsDevices { get; private set; }
        private int _done;
        public int Done => _done;
        public int Total { get; private set; }
        public DateTime? Checked { get; private set; }
        /// <summary>O que não deu para consultar na última busca.</summary>
        public string? Note { get; private set; }

        public event Action? ListChanged;
        public event Action<DriverPack>? PackChanged;
        public event Action? StateChanged;

        public DriverCheck(IRegistryStore reg, int build, string? file)
        {
            _build = build;
            _file = file;
            ReadDevices = () => DriverReader.Read(reg);
            InstallPackage = FromCatalog;
            Uninstall = (inf, devices) => DriverUninstaller.Run(inf, devices, build);
            InstallInf = AddInf;
        }

        public void Stop() => _cts?.Cancel();
        public int Outdated => Packs.Count(p => p.State == DriverState.Outdated && p.Level != Level.Critical && !p.Gone);
        public int Broken => Packs.Count(p => p.Level == Level.Critical);
        /// <summary>Drivers que chegaram depois da última comparação.</summary>
        public int Waiting => Packs.Count(p => p.State == DriverState.Waiting && !p.Gone);

        /// <summary>O resultado da última busca, para o exame de saúde, sem reler os dispositivos.</summary>
        internal static (int Outdated, DateTime When)? LastResult(string file)
        {
            var s = Json.Load<Saved>(file);
            return s != null && DateTime.TryParse(s.When, null, System.Globalization.DateTimeStyles.RoundtripKind, out var d) ? (s.Items.Count(i => i.State == nameof(DriverState.Outdated) && !i.Missing), d.ToLocalTime()) : null;
        }

        /// <summary>A arquitetura deste Windows, como o catálogo a escreve.</summary>
        internal static string Architecture => RuntimeInformation.OSArchitecture switch
        {
            System.Runtime.InteropServices.Architecture.Arm64 => "ARM64", System.Runtime.InteropServices.Architecture.X86 => "X86", _ => "AMD64"
        };

        /// <summary>Lê os drivers instalados e junta com o que a última busca descobriu.</summary>
        public async Task Load()
        {
            if (Phase != DriverPhase.Idle) return;
            Set(DriverPhase.Reading);
            try { await Task.Run(() => Fill(true)); }
            catch (Exception ex) { Log.Error("Ler drivers", ex); Note = "Não deu para ler os drivers deste PC."; }
            finally { Set(DriverPhase.Idle); }
            ListChanged?.Invoke();
        }

        private void Set(DriverPhase p) { Phase = p; StateChanged?.Invoke(); }

        private void Fill(bool remember)
        {
            _devices = ReadDevices();
            var all = DriverReader.Group(_devices);
            var updated = Packs.Where(p => p.State == DriverState.Updated).ToList();
            var packs = all.Where(p => !p.Main.FromWindows || p.Level == Level.Critical).ToList();
            WindowsDevices = all.Except(packs).Sum(p => p.Devices.Count);
            AddRemoved(packs);
            var saved = remember && _file != null ? Json.Load<Saved>(_file) : null;
            if (saved != null && saved.Build == _build)
            {
                Checked = DateTime.TryParse(saved.When, null, System.Globalization.DateTimeStyles.RoundtripKind, out var d) ? d.ToLocalTime() : null;
                foreach (var k in saved.Items)
                    if (packs.FirstOrDefault(p => p.Key.Same(k.Key)) is { } p && System.Enum.TryParse(k.State, out DriverState state)) { p.State = state; p.Offer = k.Offer; }
            }
            // O motivo de uma troca que falhou continua na linha até a próxima busca.
            if (remember) foreach (var o in Packs.Where(o => o.State != DriverState.Updated && o.Result.Length > 0)) if (packs.FirstOrDefault(p => p.Key.Same(o.Key)) is { } p) p.Result = o.Result;
            foreach (var u in updated)
                if (packs.FirstOrDefault(p => p.Devices.Any(d => u.Devices.Any(x => x.Id == d.Id))) is { } p) { p.State = DriverState.Updated; p.Result = u.Result; p.Offer = null; }
            Packs = Sort(packs);
        }

        /// <summary>Liga cada cópia guardada ao dispositivo dela. O que passou a usar o driver do Windows ganha uma linha, para dar para devolver.</summary>
        private void AddRemoved(List<DriverPack> packs)
        {
            foreach (var r in Store.List())
            {
                bool Its(DriverDevice d) => r.Devices.Any(o => o.Id.Same(d.Id));
                var here = _devices.Where(Its).ToList();
                bool same = here.Any(r.Same);
                if (same && here.Any(d => Installed(d.Inf))) { if (Elevation.IsAdmin) Store.Drop(r); continue; } // já voltou: a cópia não serve mais
                var p = packs.FirstOrDefault(x => x.Devices.Any(Its));
                if (p == null)
                {
                    p = new DriverPack { Absent = here.Count == 0 };
                    p.Devices.AddRange(here.Count > 0 ? here : r.Devices.Select(d => new DriverDevice { Id = d.Id, Name = d.Name, Class = d.Class, Ids = d.Ids, Problem = 45 }));
                    packs.Add(p);
                    WindowsDevices = Math.Max(0, WindowsDevices - here.Count);
                }
                if (p.Removed != null) continue; // com duas cópias do mesmo dispositivo, vale a mais nova
                p.Removed = r;
                p.Pending = same;
            }
        }

        internal static List<DriverPack> Sort(IEnumerable<DriverPack> packs) => packs.OrderBy(p => p.Rank).ThenBy(p => p.Kind.Order).ThenBy(p => p.Title, StringComparer.CurrentCultureIgnoreCase).ToList();

        /// <summary>Busca a versão mais nova de cada driver. Só compara: nada é instalado.</summary>
        public async Task Search()
        {
            if (Phase != DriverPhase.Idle) return;
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            Note = null; _done = 0; Total = 0;
            Set(DriverPhase.Reading);
            try
            {
                await Task.Run(() => Fill(false), ct);
                foreach (var p in Packs) if (p.State != DriverState.Updated) p.State = DriverState.Waiting;
                // Quem ficou com o driver do Windows depois de uma remoção não entra: a versão do Windows não se compara com a do fabricante.
                var queue = Packs.Where(p => p.State == DriverState.Waiting && (!p.Gone || p.Missing)).ToList();
                Total = queue.Count;
                ListChanged?.Invoke();
                Set(DriverPhase.Searching);

                var windows = AskWindows();
                _ = windows.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted); // o erro é lido abaixo
                bool offline = false;
                using (var catalog = NewCatalog())
                using (var turn = new SemaphoreSlim(4)) // quatro por vez, para não pesar no site
                    await Task.WhenAll(queue.Select(async p =>
                    {
                        await turn.WaitAsync(ct);
                        try
                        {
                            if (offline) return;
                            p.State = DriverState.Checking;
                            PackChanged?.Invoke(p);
                            (p.State, p.Offer) = await catalog.Compare(p.Main, _build, Architecture, ct);
                        }
                        catch (System.Net.Http.HttpRequestException ex)
                        {
                            Log.Warn($"Catálogo, {p.Title}: {ex.GetBaseException().Message}");
                            offline = true;
                            p.State = DriverState.Waiting;
                        }
                        finally
                        {
                            if (p.State == DriverState.Checking) p.State = DriverState.Waiting;
                            Interlocked.Increment(ref _done);
                            turn.Release();
                            PackChanged?.Invoke(p);
                            StateChanged?.Invoke();
                        }
                    }));

                // O Windows Update demora mais; o que já se sabe continua na tela enquanto isso.
                string? silent = null;
                if (await Task.WhenAny(windows, Task.Delay(TimeSpan.FromSeconds(150), ct)) != windows) { ct.ThrowIfCancellationRequested(); silent = "demorou demais"; }
                else if (windows.Status == TaskStatus.RanToCompletion) Merge(windows.Result, !offline);
                else silent = windows.Exception?.GetBaseException().Message ?? "não respondeu";
                if (silent != null) Log.Warn("Drivers no Windows Update: " + silent);

                Note = offline && silent != null ? "Sem resposta da Microsoft. Confira a internet e tente de novo."
                    : offline ? "O catálogo da Microsoft não respondeu; a comparação usou só o Windows Update."
                    : silent != null ? "O Windows Update não respondeu; a comparação usou só o catálogo da Microsoft." : null;
                if (!offline || silent == null) { Checked = DateTime.Now; Save(); }
                Packs = Sort(Packs);
                Log.Info($"Drivers: {Packs.Count} de fabricantes, {Outdated} desatualizados, {Broken} com problema, {WindowsDevices} dispositivos com driver do Windows");
            }
            catch (OperationCanceledException) { Note = "Busca interrompida."; foreach (var p in Packs) if (p.State == DriverState.Checking) p.State = DriverState.Waiting; }
            catch (Exception ex) { Log.Error("Procurar drivers", ex); Note = ex.GetBaseException().Message; }
            finally { _cts?.Dispose(); _cts = null; Set(DriverPhase.Idle); }
            ListChanged?.Invoke();
        }

        /// <summary>Soma o que o Windows Update oferece. É a escolha do próprio Windows, então vale mesmo sem versão para comparar.</summary>
        internal void Merge(List<WindowsDriver> offers, bool compared)
        {
            var packs = Packs.ToList(); // a tela pode estar percorrendo a lista atual
            foreach (var w in offers)
                foreach (var d in _devices.Where(d => d.Ids.Contains(w.HardwareId, StringComparer.OrdinalIgnoreCase)))
                {
                    var pack = packs.FirstOrDefault(p => p.Devices.Contains(d));
                    if (pack == null)
                    {
                        // Usava o driver do Windows e a Microsoft tem o do fabricante.
                        pack = new DriverPack();
                        pack.Devices.Add(d);
                        packs.Add(pack);
                        WindowsDevices = Math.Max(0, WindowsDevices - 1);
                    }
                    var offer = new DriverOffer { Title = w.Item.Title, VersionText = DriverVersion.FromTitle(w.Item.Title), Date = w.Date, Size = w.Item.Size, Update = w.Item };
                    if (pack.State == DriverState.Updated) continue;
                    // O mesmo número nos dois lugares: prefere o do Windows Update, que instala sozinho.
                    if (pack.Offer?.Version is { } v && (offer.Version == null || offer.Version < v)) continue;
                    pack.Offer = offer;
                    pack.State = DriverState.Outdated;
                }
            if (!compared) foreach (var p in packs) if (p.State == DriverState.Waiting) p.State = DriverState.Current;
            Packs = packs;
        }

        private void Save()
        {
            if (_file == null) return;
            try
            {
                Json.Save(_file, new Saved
                {
                    When = DateTime.UtcNow.ToString("o"), Build = _build,
                    Items = Packs.Where(p => !p.Gone && p.State is DriverState.Current or DriverState.Outdated or DriverState.Unlisted).Select(p => new Known { Key = p.Key, State = p.State.ToString(), Offer = p.Offer, Missing = p.Level == Level.Critical }).ToList()
                });
            }
            catch (Exception ex) { Log.Error("Gravar drivers", ex); }
        }

        public string Summary()
        {
            if (Broken > 0) return Fmt.Count(Broken, "dispositivo com problema", "dispositivos com problema") + (Outdated > 0 ? $" e {Fmt.Count(Outdated, "driver desatualizado", "drivers desatualizados")}" : "");
            if (Outdated > 0) return Fmt.Count(Outdated, "driver desatualizado", "drivers desatualizados");
            if (Checked == null) return "Drivers ainda não comparados";
            return Waiting > 0 ? Fmt.Count(Waiting, "driver ainda não comparado", "drivers ainda não comparados") : "Nenhum driver desatualizado";
        }

        // ---------- atualização ----------

        /// <summary>Um ponto de restauração por sessão basta: ele guarda como estava antes da primeira troca.</summary>
        internal bool PointDone { get; set; }

        /// <summary>Cria o ponto de restauração. Devolve o motivo, se não der.</summary>
        public async Task<string?> Point()
        {
            if (PointDone) return null;
            var error = await MakePoint("Compuword Optimizer: antes de mudar drivers");
            PointDone = error == null;
            if (error != null) Log.Warn("Ponto de restauração: " + error);
            return error;
        }

        /// <summary>Baixa e instala a versão mais nova. Precisa de administrador.</summary>
        /// <param name="step">O que está fazendo e, no download, de 0 a 1.</param>
        public async Task<InstallResult> Update(DriverPack p, Action<string, double?> step, CancellationToken ct = default)
        {
            if (p.Offer is not { } offer) return new InstallResult { Message = "Não há versão mais nova." };
            if (Phase != DriverPhase.Idle) return new InstallResult { Message = "Espere a outra tarefa terminar." };
            Set(DriverPhase.Installing);
            try
            {
                var r = offer.FromUpdate ? await FromWindows(offer, step) : await InstallPackage(offer, step, ct);
                if (r.Ok && !r.Reboot && !offer.FromUpdate && !await Changed(p)) r = new InstallResult { Message = "O Windows guardou o driver novo, mas manteve o atual neste dispositivo." };
                Log.Info($"Driver \"{p.Title}\", de {p.Main.VersionText} para {offer.VersionText}: {r.Message}");
                if (r.Ok)
                {
                    p.State = DriverState.Updated;
                    p.Result = r.Reboot ? "Atualizado. Reinicie o PC para concluir." : "Atualizado.";
                    p.Offer = null;
                    await Task.Run(() => Fill(true), ct);
                    Save();
                }
                else foreach (var x in Packs.Where(x => x == p || x.Key.Same(p.Key))) x.Result = r.Message;
                return r;
            }
            catch (OperationCanceledException) { Log.Info($"Driver \"{p.Title}\": interrompido"); return new InstallResult { Stopped = true, Message = "Interrompido." }; }
            catch (Exception ex) { Log.Error("Atualizar driver", ex); return new InstallResult { Message = ex.GetBaseException().Message }; }
            finally { Set(DriverPhase.Idle); }
        }

        /// <summary>O dispositivo passou mesmo a usar outro driver? O Windows pode levar alguns segundos para anotar.</summary>
        private async Task<bool> Changed(DriverPack p)
        {
            for (int i = 0; ; i++)
            {
                var now = await Task.Run(ReadDevices);
                if (p.Devices.Any(d => now.FirstOrDefault(n => n.Id.Same(d.Id)) is not { } n || n.VersionText != d.VersionText || !n.Inf.Same(d.Inf))) return true;
                if (i == 3) return false;
                await Task.Delay(Pause);
            }
        }

        // ---------- remoção ----------

        /// <summary>O que vai acontecer se este driver sair, para perguntar antes.</summary>
        public RemovalPlan Plan(DriverPack p, bool point) => RemovalPlan.Of(p, _build, DiskPath(_devices), p.CanRemove ? Store.SizeOf(p.Main.Inf) : null, point);

        /// <summary>Guarda a cópia e tira o driver do Windows. Precisa de administrador.</summary>
        public async Task<InstallResult> Remove(DriverPack p, RemovalPlan plan, Action<string, double?> step)
        {
            if (plan.Blocked != null) return new InstallResult { Message = plan.Blocked };
            if (Phase != DriverPhase.Idle) return new InstallResult { Message = "Espere a outra tarefa terminar." };
            Set(DriverPhase.Installing);
            RemovedDriver? copy = null;
            try
            {
                if (plan.Keeps)
                {
                    step("Guardando uma cópia", null);
                    try { copy = await Task.Run(() => Store.Keep(p)); }
                    catch (Exception ex)
                    {
                        Log.Error("Cópia do driver", ex);
                        return Failed(p, "Não deu para guardar a cópia, então o driver não foi removido: " + ex.GetBaseException().Message.TrimEnd('.') + ".");
                    }
                }
                step("Removendo", null);
                var r = await Uninstall(p.Main.Inf, p.Devices);
                Log.Info($"Driver \"{p.Title}\", {p.Main.Inf} {p.Main.VersionText}: {r.Message} Cópia: {copy?.Folder ?? "não"}. Reiniciar: {r.Reboot}");
                if (!r.Ok) { if (copy != null) Store.Drop(copy); return Failed(p, r.Message); }
                if (!r.Reboot && !await Changed(p))
                {
                    if (Installed(p.Main.Inf)) { if (copy != null) Store.Drop(copy); return Failed(p, "O driver continua instalado. Reinicie o PC e tente de novo."); }
                    r.Reboot = true; // o pacote saiu, mas a peça só larga o driver ao reiniciar
                }
                p.State = DriverState.Waiting; p.Offer = null; p.Result = "";
                await Task.Run(() => Fill(true));
                Save();
                var now = _devices.FirstOrDefault(d => d.Id.Same(p.Main.Id));
                r.Message = r.Reboot ? "Driver removido. Reinicie o PC para concluir."
                    : now == null || now.Problem == 28 ? $"Driver removido. {p.Title} está sem driver agora."
                    : now.FromWindows ? $"Driver removido. {p.Title} agora usa o driver do Windows."
                    : $"Driver removido. {p.Title} voltou para a versão {now.VersionText}, que o Windows já tinha.";
                return r;
            }
            catch (Exception ex) { Log.Error("Remover driver", ex); return Failed(p, ex.GetBaseException().Message); }
            finally { Set(DriverPhase.Idle); }
        }

        /// <summary>Instala de novo o driver removido, a partir da cópia. Não precisa de internet.</summary>
        public async Task<InstallResult> Restore(DriverPack p, Action<string, double?> step)
        {
            if (p.Removed is not { } copy) return new InstallResult { Message = "Não há cópia guardada." };
            if (Phase != DriverPhase.Idle) return new InstallResult { Message = "Espere a outra tarefa terminar." };
            Set(DriverPhase.Installing);
            try
            {
                step("Devolvendo", null);
                var r = await InstallInf(Store.PathOf(copy));
                if (r.Ok && !r.Reboot && !await Changed(p)) r = new InstallResult { Message = "O Windows guardou o driver devolvido, mas prefere o que está em uso." };
                Log.Info($"Devolver \"{p.Title}\", {copy.Main.VersionText}: {r.Message}");
                bool later = !r.Ok && r.Kept && p.Absent; // o pacote voltou para o Windows, que o usa quando a peça for ligada
                if (!r.Ok && !later) return Failed(p, r.Message);
                r.Ok = true;
                r.Message = later ? "Driver devolvido. Ele entra em uso quando você ligar o dispositivo." : r.Reboot ? "Driver devolvido. Reinicie o PC para concluir." : "Driver devolvido.";
                p.State = DriverState.Updated;
                p.Result = r.Reboot ? "Devolvido. Reinicie o PC para concluir." : "Devolvido.";
                p.Offer = null;
                Store.Drop(copy);
                await Task.Run(() => Fill(true));
                Save();
                return r;
            }
            catch (Exception ex) { Log.Error("Devolver driver", ex); return Failed(p, ex.GetBaseException().Message); }
            finally { Set(DriverPhase.Idle); }
        }

        /// <summary>Apaga a cópia guardada: depois disso, só baixando de novo.</summary>
        public async Task Forget(DriverPack p)
        {
            if (p.Removed is not { } copy || Phase != DriverPhase.Idle) return;
            await Task.Run(() => { Store.Drop(copy); Fill(true); });
            ListChanged?.Invoke();
        }

        /// <summary>O motivo fica na linha do driver até a próxima busca.</summary>
        private InstallResult Failed(DriverPack p, string why)
        {
            foreach (var x in Packs.Where(x => x == p || x.Key.Same(p.Key))) x.Result = why;
            return new InstallResult { Message = why };
        }

        private async Task<InstallResult> AddInf(string inf)
        {
            var pnputil = Path.Combine(Runner.System32, "pnputil.exe");
            return Outcome((await Runner.Run(pnputil, _build >= 14393 ? $"/add-driver \"{inf}\" /install" : $"-i -a \"{inf}\"", null, default, null, null, 20 * 60_000)).ExitCode);
        }

        private async Task<InstallResult> FromWindows(DriverOffer offer, Action<string, double?> step)
        {
            if (offer.Update?.Raw == null)
            {
                // Veio da busca guardada, de antes de o app reabrir: pergunta de novo.
                step("Procurando no Windows Update", null);
                offer.Update = (await AskWindows()).FirstOrDefault(w => w.Item.Title == offer.Title)?.Item;
                if (offer.Update == null) return new InstallResult { Message = "O Windows Update não oferece mais esta versão. Procure de novo." };
            }
            return await WindowsUpdateService.Install(offer.Update, s => step(s, null));
        }

        private async Task<InstallResult> FromCatalog(DriverOffer offer, Action<string, double?> step, CancellationToken ct)
        {
            // O pacote aberto ocupa mais ou menos o dobro do baixado, e o Windows ainda guarda uma cópia.
            long need = offer.Size * 5 + (200L << 20), free = new DriveInfo(Path.GetPathRoot(Runner.System32)).AvailableFreeSpace;
            if (free < need) return new InstallResult { Message = $"Falta espaço no disco do Windows: precisa de {Fmt.Bytes(need)} livres e há {Fmt.Bytes(free)}." };
            step("Baixando", null);
            string url, sha;
            using (var c = NewCatalog()) (url, sha) = await c.Package(offer.CatalogId, ct);
            var dir = AdminFolder.Create();
            try
            {
                var cab = Path.Combine(dir, "driver.cab");
                var clock = System.Diagnostics.Stopwatch.StartNew();
                await Web.Download(url, cab, sha, f => { if (clock.ElapsedMilliseconds < 200) return; clock.Restart(); step("Baixando", f); }, ct);
                step("Abrindo o pacote", null);
                var open = Path.Combine(dir, "aberto");
                Directory.CreateDirectory(open);
                int files = await Task.Run(() => Cabinet.Extract(cab, open, ct), ct);
                File.Delete(cab); // o de uma placa de vídeo passa de 1 GB
                var infs = Directory.GetFiles(open, "*.inf", SearchOption.AllDirectories);
                Log.Info($"Pacote com {files} arquivos: {string.Join(", ", infs.Select(Path.GetFileName))}");
                if (infs.Length == 0) return new InstallResult { Message = "O pacote baixado não tem driver." };
                step("Instalando", null);
                var pnputil = Path.Combine(Runner.System32, "pnputil.exe");
                // O próprio Windows confere a assinatura e só troca se o novo for mesmo melhor para o dispositivo.
                // Daqui em diante não dá para interromper: parar no meio de uma troca deixaria a peça sem driver.
                if (_build >= 14393) return Outcome((await Runner.Run(pnputil, $"/add-driver \"{Path.Combine(open, "*.inf")}\" /subdirs /install", null, default, null, null, 20 * 60_000)).ExitCode);
                var last = new InstallResult { Message = "O Windows não aceitou o driver." };
                foreach (var inf in infs) if (Outcome((await Runner.Run(pnputil, $"-i -a \"{inf}\"", null, default, null, null, 20 * 60_000)).ExitCode) is { } r && (r.Ok || infs.Length == 1)) last = r;
                return last;
            }
            finally { AdminFolder.Delete(dir); }
        }

        /// <summary>Códigos do pnputil, da documentação da Microsoft.</summary>
        internal static InstallResult Outcome(int code) => code switch
        {
            0 => new InstallResult { Ok = true, Message = "Atualizado." },
            3010 or 1641 => new InstallResult { Ok = true, Reboot = true, Message = "Atualizado. Reinicie o PC para concluir." },
            259 => new InstallResult { Kept = true, Message = "O Windows manteve o driver atual, que ele considera melhor para este dispositivo." },
            5 => new InstallResult { Message = "Precisa de administrador." },
            _ => new InstallResult { Message = $"O Windows não aceitou o driver (código {Fmt.Code(code)})." }
        };
    }
}
