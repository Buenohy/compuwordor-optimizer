using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using CMOptimizer.Core;
using Microsoft.Win32.SafeHandles;

namespace CMOptimizer.Services
{
    /// <summary>Uma porta física de um hub USB, como o driver do hub a enxerga.</summary>
    internal sealed class UsbPort
    {
        /// <summary>Caminho do dispositivo do hub: identidade estável entre leituras.</summary>
        public string HubPath = "";
        /// <summary>1.. na ordem da enumeração.</summary>
        public int HubIndex;
        /// <summary>Número da porta dentro do hub (1..).</summary>
        public int Port;
        /// <summary>Falso só quando o Windows 8+ disser que a porta é interna; sem a IOCTL (Windows 7), verdadeiro.</summary>
        public bool UserConnectable;
        /// <summary>Conector USB-C, quando o Windows 8+ informar as propriedades do conector; senão falso.</summary>
        public bool TypeC;
        public bool Occupied;
        /// <summary>Descrição do aparelho conectado; vazia quando a porta está livre.</summary>
        public string Device = "";
        /// <summary>0 livre; 1 (low, 1,5 de verdade), 12, 480, 5000, 10000 ou 20000.</summary>
        public int SpeedMbps;
    }

    /// <summary>
    /// Mapa das portas USB físicas, hub a hub, SÓ LEITURA: quem está em qual porta e a que velocidade.
    /// Fala direto com o driver do hub (IOCTLs de usbioctl.h) porque nem o WMI nem a SetupAPI enxergam
    /// porta vazia — e porta vazia é justamente o que interessa na bancada.
    /// </summary>
    internal static class UsbTree
    {
        /// <summary>
        /// O retrato de todas as portas, na ordem dos hubs. Nunca lança: hub ou porta que falhe vira
        /// aviso no registro e a lista traz o que deu para ler.
        /// </summary>
        public static List<UsbPort> Snapshot()
        {
            var r = new List<UsbPort>();
            var set = IntPtr.Zero;
            try
            {
                var guid = HubInterfaceGuid;
                set = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, DigcfPresent | DigcfDeviceInterface);
                if (set == IntPtr.Zero || set == InvalidHandle)
                {
                    Log.Warn("USB: a SetupAPI não abriu a lista de hubs (" + Win32Message() + ")");
                    return r;
                }
                var hubIndex = 0;
                for (uint i = 0; ; i++)
                {
                    var data = new SP_DEVICE_INTERFACE_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
                    if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref data))
                    {
                        if (Marshal.GetLastWin32Error() != ErrorNoMoreItems)
                            Log.Warn("USB: a enumeração de hubs parou no " + i + " (" + Win32Message() + ")");
                        break;
                    }
                    if (InterfacePath(set, ref data) is not { } path)
                    {
                        Log.Warn("USB: um hub ficou sem caminho de dispositivo e foi pulado.");
                        continue;
                    }
                    ReadHub(path, ++hubIndex, r);
                }
            }
            catch (Exception ex) // garantia do contrato: um retrato pela metade vale mais que derrubar quem chamou
            {
                Log.Warn("USB: a enumeração parou no meio (" + ex.Message.Trim() + ")");
            }
            finally
            {
                if (set != IntPtr.Zero && set != InvalidHandle) SetupDiDestroyDeviceInfoList(set);
            }
            return r;
        }

        // ---------- mapeadores puros, para a tela e os testes ----------

        /// <summary>A velocidade em palavras: "480 Mb/s (USB 2.0)", "5 Gb/s (USB 3.x)"... Vazio para porta livre.</summary>
        public static string SpeedWord(int mbps) => mbps switch
        {
            0 => "",
            // Low e full speed viram uma frase só: para a pessoa, os dois são "USB 1.x, lento".
            1 or 12 => "1,5/12 Mb/s (USB 1.x)",
            480 => "480 Mb/s (USB 2.0)",
            5000 => "5 Gb/s (USB 3.x)",
            10000 => "10 Gb/s (USB 3.x gen 2)",
            20000 => "20 Gb/s (USB 3.x gen 2x2)",
            _ => mbps + " Mb/s", // valor que não conhecemos: melhor o número cru que esconder
        };

        /// <summary>
        /// O campo Speed do USB_NODE_CONNECTION_INFORMATION_EX em Mb/s: 0 low (1,5, representado como 1),
        /// 1 full (12), 2 high (480), 3 super (5000). Fora do mapa devolve 0: nível novo não inventa número.
        /// </summary>
        internal static int SpeedFromLevel(int level) => level switch
        {
            0 => 1,
            1 => 12,
            2 => 480,
            3 => 5000,
            _ => 0,
        };

        /// <summary>
        /// Correção do Windows 8+: o EX para em "super" (5000) e só a IOCTL V2 conta se o aparelho opera
        /// em SuperSpeedPlus (10 Gb/s). A flag sem base super é dado inconsistente e fica como está.
        /// </summary>
        internal static int SpeedFromV2(bool superSpeedPlus, int baseMbps) =>
            superSpeedPlus && baseMbps >= 5000 ? 10000 : baseMbps;

        // ---------- conversa com o driver do hub ----------

        /// <summary>Abre um hub e lê todas as portas dele. Falha vira aviso: os outros hubs continuam.</summary>
        private static void ReadHub(string path, int hubIndex, List<UsbPort> list)
        {
            using var hub = CreateFile(path, GenericWrite, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
            if (hub.IsInvalid)
            {
                Log.Warn($"USB: não deu para abrir o hub {hubIndex} ({Win32Message()})");
                return;
            }
            var ports = PortCount(hub, hubIndex);
            for (var port = 1; port <= ports; port++)
                if (ReadPort(hub, path, hubIndex, port) is { } p)
                    list.Add(p);
        }

        /// <summary>Quantas portas o hub tem, pelo descritor do próprio hub; 0 quando a consulta falha.</summary>
        private static int PortCount(SafeFileHandle hub, int hubIndex)
        {
            var size = Marshal.SizeOf<USB_NODE_INFORMATION>();
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                Zero(buffer, size);
                if (!DeviceIoControl(hub, IoctlUsbGetNodeInformation, buffer, size, buffer, size, out _, IntPtr.Zero))
                {
                    Log.Warn($"USB: o hub {hubIndex} não contou as portas ({Win32Message()})");
                    return 0;
                }
                var info = Marshal.PtrToStructure<USB_NODE_INFORMATION>(buffer);
                return info.NodeType == 0 ? info.HubDescriptor.bNumberOfPorts : 0; // 1 = nó MI, que não tem portas
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        /// <summary>Uma porta: ocupação, velocidade e descrição. Nulo só quando nem o básico respondeu.</summary>
        private static UsbPort? ReadPort(SafeFileHandle hub, string path, int hubIndex, int port)
        {
            var p = new UsbPort { HubPath = path, HubIndex = hubIndex, Port = port, UserConnectable = true };

            // Propriedades do conector existem do Windows 8 em diante. A falha é o normal no 7 e em
            // controladores antigos, por isso segue sem aviso: fica o padrão (conectável, não USB-C).
            if (ConnectorProperties(hub, port) is { } bits)
            {
                p.UserConnectable = (bits & 0x1) != 0; // PortIsUserConnectable
                p.TypeC = (bits & 0x8) != 0;           // PortConnectorIsTypeC
            }

            var headSize = Marshal.SizeOf<USB_NODE_CONNECTION_INFORMATION_EX>();
            var size = headSize + 30 * PipeInfoSize; // folga para os pipes que o driver copia junto da resposta
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                Zero(buffer, size);
                Marshal.WriteInt32(buffer, 0, port); // ConnectionIndex: a porta perguntada vai no começo do mesmo buffer
                if (!DeviceIoControl(hub, IoctlUsbGetNodeConnectionInformationEx, buffer, size, buffer, size, out _, IntPtr.Zero))
                {
                    Log.Warn($"USB: o hub {hubIndex} não respondeu pela porta {port} ({Win32Message()})");
                    return null;
                }
                var info = Marshal.PtrToStructure<USB_NODE_CONNECTION_INFORMATION_EX>(buffer);
                if (info.ConnectionStatus != DeviceConnected) return p; // livre (ou com defeito): nada para descrever
                p.Occupied = true;
                p.SpeedMbps = SpeedFromLevel(info.Speed);
                // O EX para em "super": só a V2 (Windows 8+) separa 5 de 10 Gb/s. Falhou? Fica o valor do EX.
                if (p.SpeedMbps >= 5000 && SuperSpeedPlus(hub, port) is { } plus)
                    p.SpeedMbps = SpeedFromV2(plus, p.SpeedMbps);
                p.Device = ProductString(hub, port, info.DeviceDescriptor.iProduct) ?? "aparelho USB";
                return p;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        /// <summary>Os bits de USB_PORT_CONNECTOR_PROPERTIES, ou nulo quando o Windows não tem a IOCTL (7).</summary>
        private static int? ConnectorProperties(SafeFileHandle hub, int port)
        {
            var size = Marshal.SizeOf<USB_PORT_CONNECTOR_PROPERTIES>();
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                Zero(buffer, size);
                Marshal.WriteInt32(buffer, 0, port);
                // Só o pedaço fixo: o nome do hub companheiro, que viria depois, não interessa aqui.
                if (!DeviceIoControl(hub, IoctlUsbGetPortConnectorProperties, buffer, size, buffer, size, out _, IntPtr.Zero))
                    return null;
                return Marshal.ReadInt32(buffer, 8); // UsbPortProperties
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        /// <summary>O aparelho da porta opera em SuperSpeedPlus? Nulo quando a IOCTL V2 não existe (Windows 7).</summary>
        private static bool? SuperSpeedPlus(SafeFileHandle hub, int port)
        {
            const int size = 16; // USB_NODE_CONNECTION_INFORMATION_EX_V2: quatro ULONGs, igual nas duas arquiteturas
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.WriteInt32(buffer, 0, port);  // ConnectionIndex
                Marshal.WriteInt32(buffer, 4, size);  // Length, exigido pela IOCTL
                Marshal.WriteInt32(buffer, 8, 0x7);   // SupportedUsbProtocols: declaramos entender 1.1, 2.0 e 3.x
                Marshal.WriteInt32(buffer, 12, 0);
                if (!DeviceIoControl(hub, IoctlUsbGetNodeConnectionInformationExV2, buffer, size, buffer, size, out _, IntPtr.Zero))
                    return null; // Windows 7 e drivers antigos: sem aviso, a falha aqui é o esperado
                return (Marshal.ReadInt32(buffer, 12) & 0x4) != 0; // DeviceIsOperatingAtSuperSpeedPlusOrHigher
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        /// <summary>
        /// O texto do produto que o próprio aparelho declara (string descriptor iProduct, inglês 0x0409),
        /// ou nulo quando ele não tem ou não respondeu — aí quem chamou usa o nome genérico.
        /// </summary>
        private static string? ProductString(SafeFileHandle hub, int port, byte index)
        {
            if (index == 0) return null; // o aparelho nem declara string de produto
            const int head = 12;         // USB_DESCRIPTOR_REQUEST: ConnectionIndex + SetupPacket
            const int size = head + 255; // 255 é o maior descritor possível (o tamanho dele cabe em um byte)
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                Zero(buffer, size);
                Marshal.WriteInt32(buffer, 0, port);
                // SetupPacket de GET_DESCRIPTOR: wValue = (tipo string << 8) | índice, wIndex = idioma, wLength = espaço.
                Marshal.WriteInt16(buffer, 6, unchecked((short)(0x0300 | index)));
                Marshal.WriteInt16(buffer, 8, 0x0409);
                Marshal.WriteInt16(buffer, 10, 255);
                if (!DeviceIoControl(hub, IoctlUsbGetDescriptorFromNodeConnection, buffer, size, buffer, size, out var got, IntPtr.Zero)
                    || got < head + 4)
                    return null; // aparelho mudo ou sem o idioma: sem aviso, o nome genérico resolve
                int length = Marshal.ReadByte(buffer, head);                  // bLength do descritor devolvido
                if (Marshal.ReadByte(buffer, head + 1) != 3 || length < 4)    // 3 = descritor de string
                    return null;
                length = Math.Min(length, Math.Min(got - head, 255));
                var text = Marshal.PtrToStringUni(buffer + head + 2, (length - 2) / 2).Trim('\0').Trim();
                return text.Length > 0 ? text : null;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        // ---------- miúdos ----------

        /// <summary>O caminho de dispositivo de uma interface da SetupAPI, ou nulo se o Windows não contou.</summary>
        private static string? InterfacePath(IntPtr set, ref SP_DEVICE_INTERFACE_DATA data)
        {
            SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out var needed, IntPtr.Zero);
            if (needed == 0) return null;
            var buffer = Marshal.AllocHGlobal((int)needed);
            try
            {
                // cbSize é o da struct de UMA letra, não o do buffer: 8 no x64 (alinhado), 6 no x86 (empacotado).
                Marshal.WriteInt32(buffer, 0, IntPtr.Size == 8 ? 8 : 6);
                if (!SetupDiGetDeviceInterfaceDetail(set, ref data, buffer, needed, out _, IntPtr.Zero)) return null;
                return Marshal.PtrToStringUni(buffer + 4);
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        /// <summary>Limpa o buffer antes da IOCTL: entrada e saída dividem a mesma memória e lixo confunde o driver.</summary>
        private static void Zero(IntPtr buffer, int size)
        {
            var i = 0;
            for (; i + 3 < size; i += 4) Marshal.WriteInt32(buffer, i, 0);
            for (; i < size; i++) Marshal.WriteByte(buffer, i, 0);
        }

        private static string Win32Message() => new Win32Exception(Marshal.GetLastWin32Error()).Message.Trim();

        // ---------- P/Invoke e structs, privados de propósito: USB é só daqui e não engorda o Native.cs ----------

        private static readonly Guid HubInterfaceGuid = new("F18A0E88-C30C-11D0-8815-00A0C906BED8"); // GUID_DEVINTERFACE_USB_HUB
        private static readonly IntPtr InvalidHandle = new(-1);

        private const uint DigcfPresent = 0x02, DigcfDeviceInterface = 0x10;
        private const int ErrorNoMoreItems = 259;
        private const uint GenericWrite = 0x40000000; // o que o driver do hub pede para aceitar IOCTLs
        private const uint ShareReadWrite = 0x3;
        private const uint OpenExisting = 3;
        private const int DeviceConnected = 1;        // USB_CONNECTION_STATUS
        private const int PipeInfoSize = 11;          // USB_PIPE_INFO: descritor de endpoint (7) + ULONG, tudo Pack 1

        // Códigos de usbioctl.h, já calculados: FILE_DEVICE_USB (0x22) << 16 | função << 2, METHOD_BUFFERED.
        private const uint IoctlUsbGetNodeInformation = 0x220408;
        private const uint IoctlUsbGetDescriptorFromNodeConnection = 0x220410;
        private const uint IoctlUsbGetNodeConnectionInformationEx = 0x220448;
        private const uint IoctlUsbGetPortConnectorProperties = 0x220458;       // Windows 8+
        private const uint IoctlUsbGetNodeConnectionInformationExV2 = 0x22045C; // Windows 8+

#pragma warning disable 649 // os campos chegam prontos do driver (PtrToStructure), nunca por atribuição nossa

        // TODAS as structs do usbioctl.h são Pack = 1 (o cabeçalho inteiro vive entre pshpack1/poppack).
        // Conferido ao vivo: a resposta do EX para um teclado veio com 57 bytes = 35 fixos + 2 pipes de 11,
        // com ConnectionStatus = 1 no offset 31. Declarado "natural" (36/offset 32), toda porta parecia vazia.

        /// <summary>Os descritores USB vêm do fio byte a byte: Pack = 1, como no usbspec.h.</summary>
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct USB_DEVICE_DESCRIPTOR
        {
            public byte bLength, bDescriptorType;
            public ushort bcdUSB;
            public byte bDeviceClass, bDeviceSubClass, bDeviceProtocol, bMaxPacketSize0;
            public ushort idVendor, idProduct, bcdDevice;
            public byte iManufacturer, iProduct, iSerialNumber, bNumConfigurations;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct USB_HUB_DESCRIPTOR
        {
            public byte bDescriptorLength, bDescriptorType, bNumberOfPorts;
            public ushort wHubCharacteristics;
            public byte bPowerOnToPowerGood, bHubControlCurrent;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 64)] public byte[] bRemoveAndPowerMask;
        }

        /// <summary>Só o braço de hub da união do usbioctl.h: o outro (MI) é descartado pelo NodeType.</summary>
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct USB_NODE_INFORMATION
        {
            public int NodeType; // 0 = hub, 1 = pai de interfaces compostas
            public USB_HUB_DESCRIPTOR HubDescriptor;
            public byte HubIsBusPowered;
        }

        /// <summary>
        /// Pack = 1 dá os 35 bytes fixos do usbioctl.h, sem nenhum campo de ponteiro:
        /// o layout sai idêntico no x64 e no x86.
        /// </summary>
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct USB_NODE_CONNECTION_INFORMATION_EX
        {
            public uint ConnectionIndex;
            public USB_DEVICE_DESCRIPTOR DeviceDescriptor;
            public byte CurrentConfigurationValue;
            public byte Speed; // 0 low, 1 full, 2 high, 3 super: o nível que SpeedFromLevel traduz
            public byte DeviceIsHub;
            public ushort DeviceAddress;
            public uint NumberOfOpenPipes;
            public uint ConnectionStatus; // 1 = aparelho conectado; o resto é porta livre ou com problema
        }

        /// <summary>Pedaço fixo (18 bytes): o nome do hub companheiro que viria depois não é lido.</summary>
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
        private struct USB_PORT_CONNECTOR_PROPERTIES
        {
            public uint ConnectionIndex;
            public uint ActualLength;
            public uint UsbPortProperties; // bit 0 = conectável pela pessoa, bit 3 = USB-C
            public ushort CompanionIndex;
            public ushort CompanionPortNumber;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 1)] public char[] CompanionHubSymbolicLinkName;
        }

#pragma warning restore 649

        [StructLayout(LayoutKind.Sequential)]
        private struct SP_DEVICE_INTERFACE_DATA
        {
            public uint cbSize;
            public Guid InterfaceClassGuid;
            public uint Flags;
            public IntPtr Reserved;
        }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupDiGetClassDevsW")]
        private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, IntPtr enumerator, IntPtr hwnd, uint flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr devInfo, ref Guid classGuid, uint index, ref SP_DEVICE_INTERFACE_DATA data);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupDiGetDeviceInterfaceDetailW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA data, IntPtr detail, uint detailSize, out uint needed, IntPtr deviceInfo);

        [DllImport("setupapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
        private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeviceIoControl(SafeFileHandle device, uint code, IntPtr input, int inputSize, IntPtr output, int outputSize, out int returned, IntPtr overlapped);
    }
}
