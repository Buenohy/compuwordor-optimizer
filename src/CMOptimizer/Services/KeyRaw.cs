using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>Uma tecla como o RawInput a entrega: crua, com o aparelho de origem identificado.</summary>
    internal sealed class KeyStroke
    {
        /// <summary>Scan code já normalizado: estendidas (E0) somam 0x100; 0x145 é o Pause.</summary>
        public int Scan;
        /// <summary>True = pressionou, false = soltou.</summary>
        public bool Down;
        /// <summary>Veio do teclado interno do notebook, pela heurística do caminho do aparelho?</summary>
        public bool Internal;
        public string DevicePath = "";
    }

    /// <summary>
    /// Teclado cru via RawInput, para o teste de teclado do notebook. O evento do WPF não serve
    /// aqui por dois motivos: ele não diz de QUAL teclado a tecla veio — e na bancada o técnico
    /// opera o app por um teclado USB enquanto prova o interno — e ele engole ou traduz teclas
    /// que o teste quer marcar uma a uma (Pause, as setas contra o numérico, Win).
    /// </summary>
    internal static class KeyRaw
    {
        /// <summary>
        /// O nome de um hDevice não muda enquanto ele existe, e o WM_INPUT chega a cada tecla:
        /// sem o cache seria uma consulta ao user32 por toque. Só a thread da janela mexe aqui.
        /// </summary>
        private static readonly Dictionary<IntPtr, string> Names = new();
        private static bool _readWarned;

        /// <summary>
        /// Pede ao Windows os teclados crus, mirando a janela (RIDEV_INPUTSINK recebe até sem
        /// foco: o técnico digita olhando o desenho, não um campo). False + aviso se recusar.
        /// </summary>
        public static bool Register(IntPtr hwnd)
        {
            var device = new RAWINPUTDEVICE { usUsagePage = UsagePageGeneric, usUsage = UsageKeyboard, dwFlags = RidevInputSink, hwndTarget = hwnd };
            if (RegisterRawInputDevices(new[] { device }, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>())) return true;
            Log.Warn("Teclado: o Windows recusou o RawInput (" + Win32Message() + ")");
            return false;
        }

        /// <summary>Devolve o teclado ao Windows (RIDEV_REMOVE exige alvo nulo). Falha vira aviso.</summary>
        public static void Unregister()
        {
            var device = new RAWINPUTDEVICE { usUsagePage = UsagePageGeneric, usUsage = UsageKeyboard, dwFlags = RidevRemove, hwndTarget = IntPtr.Zero };
            if (!RegisterRawInputDevices(new[] { device }, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>()))
                Log.Warn("Teclado: não deu para devolver o RawInput (" + Win32Message() + ")");
        }

        /// <summary>
        /// Traduz o lParam de um WM_INPUT (0x00FF). Nulo quando o pacote não é de teclado, não
        /// tem scan code aproveitável ou o Windows não o entregou (aí um aviso, uma vez só:
        /// isso roda a cada tecla e uma falha sistemática inundaria o registro).
        /// </summary>
        public static KeyStroke? Read(IntPtr lParam)
        {
            var headerSize = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
            uint size = 0;
            if (GetRawInputData(lParam, RidInput, IntPtr.Zero, ref size, headerSize) != 0 || size == 0)
            {
                WarnReadOnce();
                return null;
            }
            var buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                if (GetRawInputData(lParam, RidInput, buffer, ref size, headerSize) == unchecked((uint)-1))
                {
                    WarnReadOnce();
                    return null;
                }
                // dwType é o primeiro campo do header: conferir antes do PtrToStructure evita ler
                // além do buffer num pacote de mouse/HID, que pode ser menor que o nosso RAWINPUT.
                if (Marshal.ReadInt32(buffer, 0) != RimTypeKeyboard) return null;
                var raw = Marshal.PtrToStructure<RAWINPUT>(buffer);
                var scan = Normalize(raw.keyboard.MakeCode, raw.keyboard.Flags);
                if (scan == -1) return null;
                var path = DeviceName(raw.header.hDevice);
                return new KeyStroke
                {
                    Scan = scan,
                    Down = (raw.keyboard.Flags & RiKeyBreak) == 0, // o bit marca o soltar (break)
                    Internal = LooksInternal(path),
                    DevicePath = path,
                };
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        /// <summary>
        /// Heurística pura pelo caminho do aparelho: o teclado interno chega por ACPI (ou pelo
        /// i8042, o controlador PS/2); USB, Bluetooth e HID com fabricante são externos. Vazio
        /// (tecla injetada por programa) não dá para afirmar: fica externo.
        /// </summary>
        internal static bool LooksInternal(string devicePath) =>
            devicePath.IndexOf("ACPI", StringComparison.OrdinalIgnoreCase) >= 0
            || devicePath.IndexOf("8042", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>
        /// Um número por tecla física: E0 soma 0x100 (a seta deixa de colidir com o 8 do numérico);
        /// E1 só existe no Pause, que vira o sintético 0x145 (fora da faixa E0, escolhido por nós);
        /// sem scan code (teclas de mídia exóticas, overrun) devolve -1 e a tecla é descartada.
        /// </summary>
        internal static int Normalize(int makeCode, int flags)
        {
            if ((flags & RiKeyE1) != 0) return 0x145;
            if (makeCode == 0) return -1;
            return (flags & RiKeyE0) != 0 ? makeCode + 0x100 : makeCode;
        }

        /// <summary>O caminho do aparelho de um hDevice, com cache; vazio quando não há aparelho.</summary>
        private static string DeviceName(IntPtr device)
        {
            if (device == IntPtr.Zero) return ""; // tecla injetada (SendInput): não existe aparelho
            if (Names.TryGetValue(device, out var cached)) return cached;
            uint chars = 0; // para RIDI_DEVICENAME a conta é em caracteres, não em bytes
            if (GetRawInputDeviceInfo(device, RidiDeviceName, IntPtr.Zero, ref chars) != 0 || chars == 0) return "";
            var buffer = Marshal.AllocHGlobal((int)chars * 2);
            try
            {
                var got = GetRawInputDeviceInfo(device, RidiDeviceName, buffer, ref chars);
                if (got == unchecked((uint)-1) || got == 0) return ""; // falha não entra no cache: pode ser passageira
                var name = (Marshal.PtrToStringUni(buffer, (int)Math.Min(got, chars)) ?? "").TrimEnd('\0');
                Names[device] = name;
                return name;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        private static void WarnReadOnce()
        {
            if (_readWarned) return;
            _readWarned = true;
            Log.Warn("Teclado: o WM_INPUT chegou mas o Windows não entregou o pacote (" + Win32Message() + ")");
        }

        private static string Win32Message() => new Win32Exception(Marshal.GetLastWin32Error()).Message.Trim();

        // ---------- P/Invoke e structs, privados de propósito: RawInput é só daqui e não engorda o Native.cs ----------

        private const ushort UsagePageGeneric = 1; // HID: controles genéricos de mesa
        private const ushort UsageKeyboard = 6;
        private const uint RidevInputSink = 0x100;
        private const uint RidevRemove = 0x01;
        private const uint RidInput = 0x10000003;
        private const uint RidiDeviceName = 0x20000007;
        private const int RimTypeKeyboard = 1;
        private const int RiKeyBreak = 1;
        private const int RiKeyE0 = 2;
        private const int RiKeyE1 = 4;

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWINPUTDEVICE
        {
            public ushort usUsagePage;
            public ushort usUsage;
            public uint dwFlags;
            public IntPtr hwndTarget;
        }

#pragma warning disable 649 // os campos chegam prontos do Windows (PtrToStructure), nunca por atribuição nossa

        /// <summary>16 bytes no x86, 24 no x64: os dois IntPtr deixam o Marshal acertar sozinho.</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct RAWINPUTHEADER
        {
            public int dwType;
            public uint dwSize;
            public IntPtr hDevice;
            public IntPtr wParam;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWKEYBOARD
        {
            public ushort MakeCode;
            public ushort Flags;
            public ushort Reserved;
            public ushort VKey;
            public uint Message;
            public uint ExtraInformation;
        }

        /// <summary>
        /// Só o braço de teclado da união do winuser.h: o sequencial põe o RAWKEYBOARD logo após o
        /// header, no mesmo offset que o nativo usa em cada arquitetura, e os outros braços
        /// (mouse, HID) são barrados antes pelo dwType.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct RAWINPUT
        {
            public RAWINPUTHEADER header;
            public RAWKEYBOARD keyboard;
        }

#pragma warning restore 649

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetRawInputData(IntPtr rawInput, uint command, IntPtr data, ref uint size, uint headerSize);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetRawInputDeviceInfoW")]
        private static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, IntPtr data, ref uint size);
    }
}
