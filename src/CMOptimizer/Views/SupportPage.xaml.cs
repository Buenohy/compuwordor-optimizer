using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using CMOptimizer.Controls;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views
{
    /// <summary>Pedido de suporte: conversa no WhatsApp, dados do computador no GLPI e, quando ligado, chamado no CRM.</summary>
    public partial class SupportPage : PageBase
    {
        private readonly Row _chat, _ticket, _data, _winget;
        private readonly BlockProgress _bar = new() { Width = 120, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        private readonly Button _again = new() { Content = "Tentar de novo" };
        /// <summary>O pedido que está sendo mostrado; nulo antes do primeiro.</summary>
        private SupportRequest? _request;
        private (Level? Level, string Text) _chatState = (null, ""), _ticketState = (null, "");

        private static SupportSession Session => S.Support;

        public SupportPage()
        {
            InitializeComponent();
            Head.Description = "Peça ajuda à equipe da Compuword pelo WhatsApp " + Compuword.WhatsAppName + ".";
            if (Crm.Connected)
            {
                ContactTitle.Text = "No chamado e na conversa do WhatsApp";
                ContactText.Text = "Seu nome, telefone e tipo de atendimento, o nome deste computador e a versão do Windows. O chamado é aberto na hora; a mensagem do WhatsApp só vai quando você tocar em Enviar.";
            }
            foreach (var q in Faq.All) Questions.Children.Add(Answer(q));
            AdminNote.Visibility = Elevation.IsAdmin ? Visibility.Collapsed : Visibility.Visible;

            var open = new Button { Content = "Abrir de novo" };
            open.Click += (_, _) => OpenChat();
            var copy = new Button { Content = "Copiar mensagem", Style = (Style)FindResource("Quiet"), Margin = new Thickness(0, 0, 6, 0) };
            copy.Click += (_, _) => { try { Clipboard.SetText(_request!.Message()); Toast("Mensagem copiada."); } catch (Exception ex) { Log.Warn("Área de transferência: " + ex.Message); Warn("Outro programa está usando a área de transferência. Tente de novo."); } };
            _again.Click += async (_, _) => await Do(_again, Session.Start);

            _chat = new Row { Title = "Conversa no WhatsApp", Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { copy, open } } };
            _ticket = new Row { Title = "Chamado na Compuword" };
            _data = new Row { Title = "Dados do computador", Content = new Grid { Children = { _bar, _again } } };
            _winget = new Row { Title = "Instalador de programas da Microsoft (winget)" };
            foreach (var r in new[] { _chat, _ticket, _data, _winget }) Steps.Children.Add(r);

            Loaded += (_, _) => { Session.Changed -= Later; Session.Changed += Later; Render(); };
            Unloaded += (_, _) => Session.Changed -= Later;
        }

        private Fold Answer(Faq q)
        {
            var body = new StackPanel { Margin = new Thickness(18, 12, 18, 15) };
            body.Children.Add(new TextBlock { Style = (Style)FindResource("Body"), Foreground = Paint("Text2"), Text = q.Answer, LineHeight = 20, MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left });
            if (q.Page != null)
            {
                var go = new Button { Content = q.Action, Margin = new Thickness(0, 12, 0, 0) };
                go.Click += (_, _) => Shell.Go(q.Page);
                body.Children.Add(go);
            }
            return new Fold { Title = q.Question, Content = body };
        }

        private void Later() => Dispatcher.BeginInvoke(new Action(Render));

        public override void OnShow(string? argument)
        {
            if (NameBox.Text.Length + PhoneBox.Text.Length == 0)
            {
                NameBox.Text = Settings.SupportName;
                PhoneBox.Text = Settings.SupportPhone;
                CompanyBox.Text = Settings.SupportCompany;
                (Settings.SupportIsCompany ? CompanyChoice : PersonChoice).IsChecked = true;
            }
            Dispatcher.BeginInvoke(new Action(() => { if (NameBox.Text.Length == 0) NameBox.Focus(); }), System.Windows.Threading.DispatcherPriority.Input);
        }

        private void KindChanged(object sender, RoutedEventArgs e) => CompanyPart.Visibility = CompanyChoice.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        private void Edited(object sender, TextChangedEventArgs e) { if (Problem != null) Problem.Visibility = Visibility.Collapsed; }
        private void PhoneLeft(object sender, RoutedEventArgs e) => PhoneBox.Text = PhoneNumber.Format(PhoneBox.Text);

        private async void AskClick(object sender, RoutedEventArgs e)
        {
            var r = new SupportRequest { Name = NameBox.Text, Phone = PhoneBox.Text, IsCompany = CompanyChoice.IsChecked == true, Company = CompanyBox.Text, Windows = S.Windows.Name };
            Problem.Text = r.Problem() ?? "";
            Problem.Visibility = Problem.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (Problem.Text.Length > 0) { (r.Name.Trim().Length < 2 ? NameBox : PhoneBox).Focus(); return; }

            Settings.SupportName = r.Name.Trim();
            Settings.SupportPhone = PhoneNumber.Format(r.Phone);
            Settings.SupportIsCompany = r.IsCompany;
            Settings.SupportCompany = r.Company.Trim();
            Settings.Save();

            await Do(AskButton, async () =>
            {
                _request = r;
                _chatState = (null, "Abre assim que você responder ao aviso do Windows");
                var ticket = OpenTicket(r);
                // O aviso do Windows vem primeiro; o WhatsApp abre por último e fica na frente, esperando o Enviar.
                if (SendData.IsChecked == true) { var asked = Session.Start(); Render(); await asked; }
                OpenChat();
                await ticket;
            });
        }

        private void OpenChat()
        {
            _chatState = _request!.OpenWhatsApp()
                ? (Level.Ok, "A mensagem está pronta na conversa: toque em Enviar. Sem WhatsApp neste computador, mande pelo celular para " + Compuword.WhatsAppName)
                : (Level.Attention, "Nenhum programa abriu. Mande a mensagem pelo celular para " + Compuword.WhatsAppName);
            Render();
        }

        private async Task OpenTicket(SupportRequest r)
        {
            if (!Crm.Connected) return;
            _ticketState = (null, "Abrindo o chamado");
            Render();
            try
            {
                var number = await Crm.Open(r);
                _ticketState = (Level.Ok, (number.Length > 0 ? $"Chamado {number} aberto. " : "Chamado aberto. ") + "A equipe vai entrar em contato");
            }
            catch (Exception ex)
            {
                Log.Error("CRM", ex);
                _ticketState = (Level.Attention, "O chamado não abriu agora. A mensagem do WhatsApp chega do mesmo jeito");
            }
            Render();
        }

        private static readonly Level?[] Levels = { null, Level.Ok, Level.Ok, Level.Attention }; // na ordem de AgentStep

        internal void Render()
        {
            Progress.Visibility = _request != null || Session.Agent != null ? Visibility.Visible : Visibility.Collapsed;
            Show(_chat, _request != null, _chatState.Level, _chatState.Text);
            Show(_ticket, _request != null && Crm.Connected, _ticketState.Level, _ticketState.Text);
            var a = Session.Agent;
            Show(_data, a != null, a == null ? null : Levels[(int)a.Step], a?.Text ?? "");
            _bar.Visibility = a?.Step == AgentStep.Working ? Visibility.Visible : Visibility.Collapsed;
            _bar.Value = a?.Progress;
            _again.Visibility = a?.Step == AgentStep.Failed && !Session.Busy ? Visibility.Visible : Visibility.Collapsed;
            var w = Session.Winget;
            Show(_winget, w != null, w == null ? null : w.Step == AgentStep.Failed ? Level.Info : Levels[(int)w.Step], w?.Text ?? "");
            var shown = Steps.Children.OfType<Row>().Where(x => x.Visibility == Visibility.Visible).ToList();
            foreach (var x in shown) x.Last = x == shown.Last();
        }

        private static void Show(Row row, bool visible, Level? level, string text)
        {
            row.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            row.Description = text.Length == 0 ? "" : text.TrimEnd('.') + ".";
            row.Icon = level is { } l ? CheckStrip.IconOf(l) : "hourglass";
            if (level is { } v) row.SetResourceReference(Row.IconBrushProperty, CheckStrip.BrushOf(v)); else row.ClearValue(Row.IconBrushProperty);
        }

        /// <summary>Para as fotos de conferência.</summary>
        internal void Pretend(SupportRequest r) { _request = r; NameBox.Text = r.Name; PhoneBox.Text = r.Phone; CompanyBox.Text = r.Company; CompanyChoice.IsChecked = r.IsCompany; _chatState = (Level.Ok, "A mensagem está pronta na conversa: toque em Enviar. Sem WhatsApp neste computador, mande pelo celular para " + Compuword.WhatsAppName); Render(); }
    }
}
