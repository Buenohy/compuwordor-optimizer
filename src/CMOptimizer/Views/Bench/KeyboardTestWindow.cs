using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using CMOptimizer.Services;

namespace CMOptimizer.Views.Bench
{
    /// <summary>
    /// O teste de teclado da seção 13: a grade ABNT2 na tela e a tecla pressionada acende, via
    /// RawInput filtrando o teclado interno (ACPI/PS2) para o teclado USB da bancada não contaminar.
    /// Limites documentados: a tecla Fn em si não gera código, e os combos de Fn que o EC emite como
    /// consumer HID (volume, brilho) não passam por aqui. Esc duas vezes seguidas fecha.
    /// </summary>
    internal sealed class KeyboardTestWindow : Window
    {
        private const int WmInput = 0x00FF;

        // (código já normalizado pelo KeyRaw, rótulo, largura em unidades) — 0 = respiro entre blocos.
        private static readonly (int Scan, string Label, double W)[][] Rows =
        {
            new[] { (0x01, "Esc", 1.0), (0, "", 0.6), (0x3B, "F1", 1.0), (0x3C, "F2", 1.0), (0x3D, "F3", 1.0), (0x3E, "F4", 1.0), (0, "", 0.4), (0x3F, "F5", 1.0), (0x40, "F6", 1.0), (0x41, "F7", 1.0), (0x42, "F8", 1.0), (0, "", 0.4), (0x43, "F9", 1.0), (0x44, "F10", 1.0), (0x57, "F11", 1.0), (0x58, "F12", 1.0) },
            new[] { (0x29, "'", 1.0), (0x02, "1", 1.0), (0x03, "2", 1.0), (0x04, "3", 1.0), (0x05, "4", 1.0), (0x06, "5", 1.0), (0x07, "6", 1.0), (0x08, "7", 1.0), (0x09, "8", 1.0), (0x0A, "9", 1.0), (0x0B, "0", 1.0), (0x0C, "-", 1.0), (0x0D, "=", 1.0), (0x0E, "⌫", 2.0) },
            new[] { (0x0F, "Tab", 1.5), (0x10, "Q", 1.0), (0x11, "W", 1.0), (0x12, "E", 1.0), (0x13, "R", 1.0), (0x14, "T", 1.0), (0x15, "Y", 1.0), (0x16, "U", 1.0), (0x17, "I", 1.0), (0x18, "O", 1.0), (0x19, "P", 1.0), (0x1A, "´", 1.0), (0x1B, "[", 1.0), (0x1C, "Enter", 1.5) },
            new[] { (0x3A, "Fixa", 1.75), (0x1E, "A", 1.0), (0x1F, "S", 1.0), (0x20, "D", 1.0), (0x21, "F", 1.0), (0x22, "G", 1.0), (0x23, "H", 1.0), (0x24, "J", 1.0), (0x25, "K", 1.0), (0x26, "L", 1.0), (0x27, "Ç", 1.0), (0x28, "~", 1.0), (0x2B, "]", 1.25) },
            new[] { (0x2A, "Shift", 1.25), (0x56, "\\", 1.0), (0x2C, "Z", 1.0), (0x2D, "X", 1.0), (0x2E, "C", 1.0), (0x2F, "V", 1.0), (0x30, "B", 1.0), (0x31, "N", 1.0), (0x32, "M", 1.0), (0x33, ",", 1.0), (0x34, ".", 1.0), (0x73, "/", 1.0), (0x36, "Shift", 1.75) },
            new[] { (0x1D, "Ctrl", 1.25), (0x15B, "Win", 1.0), (0x38, "Alt", 1.0), (0x39, "Espaço", 6.0), (0x138, "AltGr", 1.0), (0x15D, "Menu", 1.0), (0x11D, "Ctrl", 1.25) },
            new[] { (0x152, "Ins", 1.0), (0x153, "Del", 1.0), (0x147, "Home", 1.0), (0x14F, "End", 1.0), (0x149, "PgUp", 1.0), (0x151, "PgDn", 1.0), (0, "", 0.6), (0x14B, "←", 1.0), (0x148, "↑", 1.0), (0x150, "↓", 1.0), (0x14D, "→", 1.0) },
            new[] { (0x45, "Num", 1.0), (0x135, "/", 1.0), (0x37, "*", 1.0), (0x4A, "-", 1.0), (0x47, "7", 1.0), (0x48, "8", 1.0), (0x49, "9", 1.0), (0x4E, "+", 1.0), (0x4B, "4", 1.0), (0x4C, "5", 1.0), (0x4D, "6", 1.0), (0x4F, "1", 1.0), (0x50, "2", 1.0), (0x51, "3", 1.0), (0x52, "0", 1.0), (0x53, ",", 1.0), (0x11C, "Enter", 1.0) }
        };

        private readonly Dictionary<int, Border> _keys = new Dictionary<int, Border>();
        private readonly HashSet<int> _pressed = new HashSet<int>();
        private readonly CheckBox _onlyInternal = new CheckBox { Content = "Só o teclado interno (ACPI/PS2)", IsChecked = true, Foreground = Brushes.Gray, Margin = new Thickness(0, 10, 0, 0) };
        private readonly TextBlock _board;
        private HwndSource? _source;
        private bool _escArmed;

        /// <summary>O resumo para o checklist: quantas acenderam e quais faltaram.</summary>
        public string Result
        {
            get
            {
                var missing = Rows.SelectMany(r => r).Where(k => k.Scan != 0 && !_pressed.Contains(k.Scan)).Select(k => k.Label).ToList();
                var total = _keys.Count;
                return missing.Count == 0
                    ? $"todas as {total} teclas da grade acionaram"
                    : $"{total - missing.Count} de {total} acionadas; sem resposta: {string.Join(" ", missing)}";
            }
        }

        public KeyboardTestWindow()
        {
            Title = "Teste do teclado";
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Brushes.Black;

            var root = new StackPanel { Margin = new Thickness(16) };
            _board = new TextBlock
            {
                Foreground = Brushes.Gray,
                FontSize = 14,
                Margin = new Thickness(0, 0, 0, 10),
                Text = "Aperte cada tecla do notebook: a certa acende. O que o teclado não tiver (numpad, por exemplo), ignore.\nEsc 2× fecha. Fn sozinha não gera código; volume/brilho por Fn não contam aqui."
            };
            root.Children.Add(_board);
            foreach (var row in Rows)
            {
                var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
                foreach (var (scan, label, w) in row)
                {
                    if (scan == 0) { line.Children.Add(new Border { Width = 46 * w }); continue; }
                    var key = new Border
                    {
                        Width = 46 * w,
                        Height = 40,
                        Margin = new Thickness(2, 0, 2, 0),
                        CornerRadius = new CornerRadius(4),
                        Background = Brushes.Transparent,
                        BorderBrush = Brushes.DimGray,
                        BorderThickness = new Thickness(1),
                        Child = new TextBlock
                        {
                            Text = label,
                            Foreground = Brushes.Gray,
                            FontSize = 12,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Center
                        }
                    };
                    line.Children.Add(key);
                    _keys[scan] = key;
                }
                root.Children.Add(line);
            }
            root.Children.Add(_onlyInternal);
            Content = root;

            SourceInitialized += (_, _) =>
            {
                _source = (HwndSource)PresentationSource.FromVisual(this)!;
                _source.AddHook(Hook);
                if (!KeyRaw.Register(_source.Handle))
                    _board.Text = "O RawInput recusou o registro: o teste não vai enxergar as teclas.";
            };
            Closed += (_, _) =>
            {
                KeyRaw.Unregister();
                _source?.RemoveHook(Hook);
            };
        }

        private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg != WmInput || KeyRaw.Read(lParam) is not { } stroke) return IntPtr.Zero;
            if (_onlyInternal.IsChecked == true && !stroke.Internal)
            {
                if (stroke.Down) _board.Text = "Essa veio de um teclado EXTERNO e foi ignorada (desmarque o filtro para aceitar).";
                return IntPtr.Zero;
            }
            if (!stroke.Down)
            {
                // Esc 2× seguidas fecha; qualquer outra tecla desarma.
                if (stroke.Scan == 0x01 && _escArmed) { Close(); return IntPtr.Zero; }
                _escArmed = stroke.Scan == 0x01;
                return IntPtr.Zero;
            }
            if (_keys.TryGetValue(stroke.Scan, out var key) && _pressed.Add(stroke.Scan))
            {
                key.Background = Brushes.SeaGreen;
                ((TextBlock)key.Child).Foreground = Brushes.White;
            }
            return IntPtr.Zero;
        }
    }
}
