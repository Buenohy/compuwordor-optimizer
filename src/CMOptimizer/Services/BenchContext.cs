using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>
    /// O que as abas da Bancada compartilham num atendimento: o quadro de etapas, o que o técnico
    /// escolheu (TAG, técnico encarregado, nº da OS), a sessão do GLPI, a conexão ao servidor de
    /// arquivos e os relatórios de entrada e saída. Também desliga tudo sozinho: pendrive do kit
    /// removido, 2 horas sem uso ou fim do atendimento — credencial nenhuma sobrevive fora da memória.
    /// </summary>
    internal sealed class BenchContext : IDisposable
    {
        private static readonly TimeSpan IdleLimit = TimeSpan.FromHours(2);

        private readonly Timer? _watch;
        private readonly bool _removableKit;
        private DateTime _lastUse = DateTime.Now;

        public BenchFlow Flow { get; }
        /// <summary>Pasta do atendimento dentro do kit: os relatórios ficam aqui.</summary>
        public string Folder { get; }
        /// <summary>Onde procurar smartctl e companhia antes de baixar (ferramentas-bancada do kit).</summary>
        public string ToolsFolder { get; }

        // O que o técnico preencheu na preparação; a corrida e o envio leem daqui.
        public string Ticket { get; set; } = "";
        public string PersonName { get; set; } = "";
        public string CompanyName { get; set; } = "";
        public string Tag { get; set; } = "";
        public GlpiUser? Technician { get; set; }

        /// <summary>Fase atual do atendimento (entrada ou saída), escolhida na aba da corrida.</summary>
        public string Phase { get; set; } = BenchReport.PhaseIn;
        public BenchReport? EntryReport { get; private set; }
        public BenchReport? ExitReport { get; private set; }

        /// <summary>Ficha, BitLocker, logs e afins (parte 2): um por atendimento, gravado no kit.</summary>
        public BenchExtras Extras { get; private set; }

        /// <summary>Como abrir a sessão no GLPI (pergunta a credencial ao técnico; nulo = cancelou). A página define.</summary>
        public Func<CancellationToken, Task<GlpiSession?>>? GlpiOpener { get; set; }
        public GlpiSession? GlpiOpen { get; private set; }
        /// <summary>O catálogo de marcas de pente do GLPI, buscado uma vez por sessão (morre com ela, não com o app).</summary>
        public List<string>? MakerCatalog { get; set; }
        public FsSession? Fs { get; private set; }

        /// <summary>As conexões caíram (fim do atendimento, pendrive fora ou tempo parado). Pode vir de outra linha.</summary>
        public event Action<string>? Ended;

        /// <param name="watch">Falso nos testes: sem vigia de pendrive nem de tempo parado.</param>
        public BenchContext(BenchFlow flow, string folder, string toolsFolder, bool watch = true)
        {
            Flow = flow;
            Folder = folder;
            ToolsFolder = toolsFolder;
            EntryReport = LoadReport(BenchReport.PhaseIn);
            ExitReport = LoadReport(BenchReport.PhaseOut);
            Extras = Json.Load<BenchExtras>(Path.Combine(Folder, "extras.json")) ?? new BenchExtras();
            // Retomada (religar o PC, elevação): o chamado e o técnico vivem no relatório gravado;
            // sem reaproveitá-los, o envio sairia sem OS e sem vínculo no chamado, em silêncio.
            if ((ExitReport ?? EntryReport) is { } kept)
            {
                Ticket = kept.Ticket;
                if (kept.TechnicianGlpiId > 0)
                    Technician = new GlpiUser { Id = kept.TechnicianGlpiId, Name = kept.Technician };
            }
            if (watch)
            {
                try { _removableKit = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder)) ?? "C:\\").DriveType == DriveType.Removable; }
                catch (ArgumentException) { }
                _watch = new Timer(_ => Check(), null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
            }
        }

        /// <summary>Marca que o técnico usou uma conexão agora (o vigia de 2 h conta a partir daqui).</summary>
        public void Touch() => _lastUse = DateTime.Now;

        /// <summary>A sessão do GLPI do atendimento: a aberta, ou uma nova pelo abridor da página. Nula = cancelado.</summary>
        public async Task<GlpiSession?> Glpi(CancellationToken ct = default)
        {
            Touch();
            if (GlpiOpen != null) return GlpiOpen;
            if (GlpiOpener == null) return null;
            GlpiOpen = await GlpiOpener(ct).ConfigureAwait(false);
            return GlpiOpen;
        }

        public void CloseGlpi()
        {
            GlpiOpen?.Dispose();
            GlpiOpen = null;
            MakerCatalog = null;
        }

        /// <summary>Sessão vencida: derruba a guardada para o próximo clique pedir a credencial de novo.</summary>
        public void CloseIfExpired(GlpiException ex)
        {
            if (ex.Problem == GlpiProblem.BadLogin) CloseGlpi();
        }

        /// <summary>A aba do servidor entrega a conexão nova; a antiga, se havia, cai antes.</summary>
        public void AttachFs(FsSession session)
        {
            Fs?.Disconnect();
            Fs = session;
            Touch();
        }

        public void DropFs()
        {
            Fs?.Disconnect();
            Fs = null;
        }

        /// <summary>Guarda o relatório da fase dele (e no disco, para sobreviver a fechar o app).</summary>
        public void Keep(BenchReport report)
        {
            if (report.Phase == BenchReport.PhaseOut) ExitReport = report; else EntryReport = report;
            Save("relatorio_" + report.Phase + ".json", report, "Relatório da bancada");
        }

        /// <summary>Grava a ficha e companhia no kit (extras.json), para sobreviver a fechar o app.</summary>
        public void KeepExtras() => Save("extras.json", Extras, "Extras da bancada");

        private void Save<T>(string file, T value, string what)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                Json.Save(Path.Combine(Folder, file), value);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn(what + " não gravado: " + ex.Message);
            }
        }

        /// <summary>
        /// Novo atendimento: some o que era do PC anterior. A pasta é por atendimento, então a varredura
        /// leva tudo — relatórios, extras e o HTML gravado pela prévia — sem lista para esquecer de
        /// atualizar; o quadro novo é regravado pelo Flow.Reset logo em seguida.
        /// </summary>
        public void Reset()
        {
            EndService("novo atendimento");
            Ticket = PersonName = CompanyName = "";
            Technician = null;
            Phase = BenchReport.PhaseIn;
            EntryReport = ExitReport = null;
            Extras = new BenchExtras();
            try
            {
                if (Directory.Exists(Folder))
                    foreach (var file in Directory.EnumerateFiles(Folder))
                        try { File.Delete(file); }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Registro antigo não apagado: " + ex.Message); }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Pasta do atendimento não varrida: " + ex.Message); }
            Flow.Reset();
        }

        /// <summary>Derruba o GLPI e o servidor de arquivos. Vale chamar mais de uma vez.</summary>
        public void EndService(string why)
        {
            bool had = GlpiOpen != null || Fs != null;
            CloseGlpi();
            DropFs();
            if (!had) return;
            Log.Info("Bancada: conexões encerradas (" + why + ")");
            Ended?.Invoke(why);
        }

        private BenchReport? LoadReport(string phase) => Json.Load<BenchReport>(Path.Combine(Folder, "relatorio_" + phase + ".json"));

        private void Check()
        {
            if (_removableKit)
            {
                bool gone;
                try { gone = !new DriveInfo(Path.GetPathRoot(Path.GetFullPath(Folder)) ?? "C:\\").IsReady; }
                catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { gone = true; }
                if (gone) { EndService("o pendrive do kit saiu"); return; }
            }
            if ((GlpiOpen != null || Fs != null) && DateTime.Now - _lastUse > IdleLimit) EndService("2 horas sem uso");
        }

        public void Dispose()
        {
            _watch?.Dispose();
            EndService("o app fechou");
        }
    }
}
