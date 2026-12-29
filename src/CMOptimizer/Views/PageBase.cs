using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CMOptimizer.Core;
using CMOptimizer.Services;

namespace CMOptimizer.Views
{
    /// <summary>O que toda página tem: acesso aos serviços, avisos, confirmações e cancelamento ao sair.</summary>
    public abstract class PageBase : UserControl
    {
        protected static AppServices S => AppServices.Current;
        protected static MainWindow Shell => App.Current.Shell!;
        protected static AppSettings Settings => AppSettings.Current;

        /// <summary>A página apareceu na tela. <paramref name="argument"/> escolhe uma aba ou filtro.</summary>
        public virtual void OnShow(string? argument) { }
        public virtual void OnHide() { }

        /// <summary>Para as fotos de conferência: espera a página terminar de carregar.</summary>
        internal virtual Task Ready() => Task.CompletedTask;

        /// <summary>
        /// Na janela compacta o menu já leva direto a cada aba: a fileira de abas some e o título da página vira o nome dela.
        /// </summary>
        protected void TitleFromTabs(Controls.PageHeader head, Controls.TabStrip tabs, params string[] names)
        {
            var title = head.Title;
            void Show()
            {
                bool compact = Controls.Layout.IsCompact && tabs.Selected >= 0;
                tabs.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
                head.Title = !compact ? title : names.Length > tabs.Selected ? names[tabs.Selected] : tabs.NameOf(tabs.Selected);
            }
            tabs.Changed += _ => Show();
            WithLayout(Show);
            ShortHeader(head);
        }

        /// <summary>Na janela compacta, tira a frase embaixo do título quando o resto da página já diz a mesma coisa.</summary>
        protected void ShortHeader(Controls.PageHeader head)
        {
            var text = head.Description;
            WithLayout(() => head.Description = Controls.Layout.IsCompact ? "" : text);
        }

        /// <summary>Repete a ação a cada troca entre janela completa e compacta, enquanto a página estiver na tela.</summary>
        private void WithLayout(Action apply)
        {
            Loaded += (_, _) => { Controls.Layout.Changed -= apply; Controls.Layout.Changed += apply; apply(); };
            Unloaded += (_, _) => Controls.Layout.Changed -= apply;
        }

        protected Brush Paint(string key) => (Brush)FindResource(key);

        protected static void Toast(string text, string icon = "check-circle.fill", string brush = "Ok") => App.Current.Shell?.Toast(text, icon, brush);
        protected static void Warn(string text) => Toast(text, "warning.fill", "Attention");

        /// <summary>Executa uma ação de botão: desliga o botão, trata cancelamento e mostra o erro em português.</summary>
        protected async Task Do(UIElement? button, Func<Task> work)
        {
            if (button != null) button.IsEnabled = false;
            using var busy = Controls.BusyCursor.Show();
            try { await work(); }
            catch (OperationCanceledException) { }
            catch (UnauthorizedAccessException ex) { Log.Error("Sem permissão", ex); Warn(Elevation.IsAdmin ? "O Windows não deixou fazer isso." : "Isso precisa de administrador."); }
            catch (Exception ex) { Log.Error("Ação falhou", ex); Warn(ex.GetBaseException().Message); }
            finally { if (button != null) button.IsEnabled = true; }
        }

        /// <summary>
        /// Confere se dá para seguir com uma ação de administrador. Se não der, oferece reabrir o app elevado
        /// nesta mesma página.
        /// </summary>
        protected static Task<bool> NeedAdmin(string action, string page) => App.Current.Shell!.NeedAdmin(action, page);
    }

    internal static class Tasks
    {
        /// <summary>Um cancelamento por vez: começar de novo cancela o anterior.</summary>
        public static CancellationToken Restart(ref CancellationTokenSource? cts)
        {
            cts?.Cancel();
            cts = new CancellationTokenSource();
            return cts.Token;
        }
    }
}
