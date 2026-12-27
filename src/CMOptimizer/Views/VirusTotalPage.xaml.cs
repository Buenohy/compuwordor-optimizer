using CMOptimizer.Services;

namespace CMOptimizer.Views
{
    /// <summary>Processos em execução conferidos neste PC e no VirusTotal.</summary>
    public partial class VirusTotalPage : PageBase
    {
        public VirusTotalPage()
        {
            InitializeComponent();
            ShortHeader(Head);
        }

        /// <summary>"conferir": quem veio de Processos ou Segurança já pediu a conferência.</summary>
        public override void OnShow(string? argument)
        {
            if (argument == "conferir" && S.VirusTotal.Phase == VtPhase.Idle) _ = View.Start();
        }
    }
}
