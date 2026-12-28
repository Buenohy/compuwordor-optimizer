using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>
    /// Sonda do Bluetooth para o teste de bancada, SÓ LEITURA: o PC tem rádio e ele enxerga os
    /// vizinhos? Fala com a pilha clássica do Windows (bthprops.cpl) porque ela existe igual do
    /// 7 ao 11 e faz inquiry de verdade — achar um aparelho por perto prova rádio e antena.
    /// </summary>
    internal static class BluetoothProbe
    {
        /// <summary>
        /// Nulo = sem rádio Bluetooth (o PC não tem, ou o Windows não enxerga nenhum); true = tem e
        /// está ligado. Simplificação assumida: rádio desligado por software (botão do Windows ou
        /// modo avião) some da enumeração na prática, então achar já vale por "ligado" e o false
        /// fica reservado para quando algum Windows enumerar um rádio desligado.
        /// </summary>
        public static bool? RadioOn()
        {
            var find = IntPtr.Zero;
            var radio = IntPtr.Zero;
            try
            {
                var p = new BLUETOOTH_FIND_RADIO_PARAMS { dwSize = (uint)Marshal.SizeOf<BLUETOOTH_FIND_RADIO_PARAMS>() };
                find = BluetoothFindFirstRadio(ref p, out radio);
                if (find != IntPtr.Zero) return true;
                // Nenhum rádio é resposta (nulo), não falha: só outro erro merece aviso.
                if (Marshal.GetLastWin32Error() != ErrorNoMoreItems)
                    Log.Warn("Bluetooth: a procura de rádio falhou (" + Win32Message() + ")");
                return null;
            }
            catch (DllNotFoundException) { return null; }        // Windows sem a pilha Bluetooth: mesmo que sem rádio
            catch (EntryPointNotFoundException) { return null; } // bthprops.cpl sem as funções: idem
            finally
            {
                if (radio != IntPtr.Zero) CloseHandle(radio);
                if (find != IntPtr.Zero) BluetoothFindRadioClose(find);
            }
        }

        /// <summary>
        /// Os nomes dos aparelhos visíveis por perto. A inquiry BLOQUEIA a thread por ~8 s — a aba
        /// chama dentro de Task.Run, e por isso tudo (busca e laço) roda aqui dentro mesmo. O
        /// cancelamento vale entre um aparelho e outro: a inquiry em si não tem como ser interrompida.
        /// Vazio = nada achado (ou PC sem Bluetooth).
        /// </summary>
        public static List<string> Discover(CancellationToken ct)
        {
            var r = new List<string>();
            var find = IntPtr.Zero;
            try
            {
                var search = new BLUETOOTH_DEVICE_SEARCH_PARAMS
                {
                    dwSize = (uint)Marshal.SizeOf<BLUETOOTH_DEVICE_SEARCH_PARAMS>(),
                    fIssueInquiry = true,   // perguntar ao ar, não ao cadastro do Windows
                    cTimeoutMultiplier = 6, // unidades de 1,28 s: ~7,7 s de escuta
                    fReturnUnknown = true,
                    fReturnConnected = true,
                    // Lembrados e pareados fora: a lista é "o que está no ar agora", não o histórico.
                    fReturnRemembered = false,
                    fReturnAuthenticated = false,
                    hRadio = IntPtr.Zero,   // todos os rádios locais
                };
                var info = NewDeviceInfo();
                find = BluetoothFindFirstDevice(ref search, ref info);
                if (find == IntPtr.Zero)
                {
                    if (Marshal.GetLastWin32Error() != ErrorNoMoreItems)
                        Log.Warn("Bluetooth: a busca de aparelhos falhou (" + Win32Message() + ")");
                    return r;
                }
                do
                {
                    ct.ThrowIfCancellationRequested();
                    r.Add(DeviceText(info));
                    info = NewDeviceInfo();
                } while (BluetoothFindNextDevice(find, ref info));
            }
            catch (DllNotFoundException)
            {
                Log.Warn("Bluetooth: o Windows não tem a pilha clássica (bthprops.cpl).");
            }
            catch (EntryPointNotFoundException)
            {
                Log.Warn("Bluetooth: o bthprops.cpl deste Windows não sabe procurar aparelhos.");
            }
            finally
            {
                if (find != IntPtr.Zero) BluetoothFindDeviceClose(find);
            }
            return r;
        }

        /// <summary>Struct zerada com o dwSize preenchido, como a API exige antes de cada chamada.</summary>
        private static BLUETOOTH_DEVICE_INFO NewDeviceInfo() =>
            new() { dwSize = (uint)Marshal.SizeOf<BLUETOOTH_DEVICE_INFO>() };

        /// <summary>O nome que o aparelho declara; sem nome, o endereço físico identifica.</summary>
        private static string DeviceText(in BLUETOOTH_DEVICE_INFO info)
        {
            var name = (info.szName ?? "").Trim();
            return name.Length > 0 ? name : "(sem nome) " + MacText(info.Address);
        }

        /// <summary>Os 6 bytes baixos do endereço, do mais alto para o mais baixo: "AA:BB:CC:DD:EE:FF".</summary>
        private static string MacText(ulong address)
        {
            var parts = new string[6];
            for (var i = 0; i < 6; i++)
                parts[i] = ((address >> (8 * (5 - i))) & 0xFF).ToString("X2");
            return string.Join(":", parts);
        }

        private static string Win32Message() => new Win32Exception(Marshal.GetLastWin32Error()).Message.Trim();

        // ---------- P/Invoke e structs, privados de propósito: Bluetooth é só daqui e não engorda o Native.cs ----------

        private const int ErrorNoMoreItems = 259;

        [StructLayout(LayoutKind.Sequential)]
        private struct BLUETOOTH_FIND_RADIO_PARAMS
        {
            public uint dwSize;
        }

        /// <summary>Os BOOL de 4 bytes saem do bool do C# sozinhos; o IntPtr alinha como o HANDLE nativo.</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct BLUETOOTH_DEVICE_SEARCH_PARAMS
        {
            public uint dwSize;
            public bool fReturnAuthenticated;
            public bool fReturnRemembered;
            public bool fReturnUnknown;
            public bool fReturnConnected;
            public bool fIssueInquiry;
            public byte cTimeoutMultiplier;
            public IntPtr hRadio;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SYSTEMTIME
        {
            public ushort wYear, wMonth, wDayOfWeek, wDay, wHour, wMinute, wSecond, wMilliseconds;
        }

#pragma warning disable 649 // os campos chegam prontos da API, nunca por atribuição nossa

        /// <summary>
        /// Layout natural dá os 560 bytes do bthdef.h no x64 (e o mesmo no x86, porque o ULONGLONG
        /// do endereço alinha a 8 nos dois): dwSize ganha 4 de folga antes do Address, e o nome é
        /// um WCHAR[248] fixo no fim.
        /// </summary>
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct BLUETOOTH_DEVICE_INFO
        {
            public uint dwSize;
            public ulong Address; // BLUETOOTH_ADDRESS: união com os 6 bytes do endereço na parte baixa
            public uint ulClassofDevice;
            public bool fConnected;
            public bool fRemembered;
            public bool fAuthenticated;
            public SYSTEMTIME stLastSeen;
            public SYSTEMTIME stLastUsed;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)]
            public string szName;
        }

#pragma warning restore 649

        [DllImport("bthprops.cpl", SetLastError = true)]
        private static extern IntPtr BluetoothFindFirstRadio(ref BLUETOOTH_FIND_RADIO_PARAMS p, out IntPtr radio);

        [DllImport("bthprops.cpl", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool BluetoothFindRadioClose(IntPtr find);

        [DllImport("bthprops.cpl", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr BluetoothFindFirstDevice(ref BLUETOOTH_DEVICE_SEARCH_PARAMS search, ref BLUETOOTH_DEVICE_INFO info);

        [DllImport("bthprops.cpl", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool BluetoothFindNextDevice(IntPtr find, ref BLUETOOTH_DEVICE_INFO info);

        [DllImport("bthprops.cpl", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool BluetoothFindDeviceClose(IntPtr find);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr handle);
    }
}
