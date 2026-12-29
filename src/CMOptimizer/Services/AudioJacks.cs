using System;
using System.Collections.Generic;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Threading;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>Um conector físico de áudio (jack), já traduzido em palavras para a tela da bancada.</summary>
    internal sealed class AudioJack
    {
        /// <summary>Nome amigável do endpoint ("Alto-falantes (Realtek...)").</summary>
        public string Device = "";
        /// <summary>Verdadeiro para saída; falso para entrada (microfone/line-in).</summary>
        public bool Render;
        /// <summary>"frontal", "traseiro", "lateral", "em cima", "embaixo", "interno" ou "" quando o driver não diz.</summary>
        public string Location = "";
        /// <summary>Cor nomeada mais próxima do RGB do jack ("verde", "rosa"...), ou "" sem a ficha do driver.</summary>
        public string Color = "";
        /// <summary>Presence detect do codec: há plugue inserido? Nulo quando ele não detecta.</summary>
        public bool? Connected;
        /// <summary>O IKsJackDescription2 disse que o codec detecta a inserção.</summary>
        public bool PresenceSupported;
    }

    /// <summary>
    /// Os jacks de áudio do PC, SÓ LEITURA, para a bancada conferir posição, cor e cabo.
    /// Fala com o Core Audio por COM declarado aqui embaixo, porque o .NET Framework não o expõe:
    /// endpoint → IDeviceTopology → conector do lado da placa → IKsJackDescription(2) do driver.
    /// </summary>
    internal static class AudioJacks
    {
        private const uint DeviceStateActive = 0x1;
        private const uint ClsCtxAll = 0x17;
        private const uint StgmRead = 0;
        private const ushort VtLpwstr = 31;
        /// <summary>Bit de JackCapabilities: o codec sabe dizer se há plugue no jack.</summary>
        private const uint PresenceDetectCapability = 0x2;

        /// <summary>Todos os endpoints ativos (saída e entrada). Erro de COM nunca sobe: vira lista do que deu + aviso.</summary>
        public static List<AudioJack> Read()
        {
            var jacks = new List<AudioJack>();
            object? enumerator = null;
            try
            {
                enumerator = new MMDeviceEnumeratorComObject();
                var mm = (IMMDeviceEnumerator)enumerator;
                Collect(mm, render: true, jacks);
                Collect(mm, render: false, jacks);
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                Log.Warn("Jacks de áudio: " + ex.Message.Trim());
            }
            finally { if (enumerator != null) Marshal.ReleaseComObject(enumerator); }
            return jacks;
        }

        /// <summary>Um sentido por vez (render ou capture): o tropeço de um não apaga a lista do outro.</summary>
        private static void Collect(IMMDeviceEnumerator enumerator, bool render, List<AudioJack> jacks)
        {
            IMMDeviceCollection? devices = null;
            try
            {
                enumerator.EnumAudioEndpoints(render ? 0 : 1, DeviceStateActive, out devices);
                devices.GetCount(out var count);
                for (uint i = 0; i < count; i++)
                {
                    IMMDevice? device = null;
                    try
                    {
                        devices.Item(i, out device);
                        Describe(device, render, jacks);
                    }
                    catch (Exception ex) when (ex is COMException or InvalidCastException)
                    {
                        Log.Warn("Jacks de áudio, endpoint " + i + ": " + ex.Message.Trim());
                    }
                    finally { if (device != null) Marshal.ReleaseComObject(device); }
                }
            }
            catch (COMException ex) { Log.Warn("Jacks de áudio (" + (render ? "saída" : "entrada") + "): " + ex.Message.Trim()); }
            finally { if (devices != null) Marshal.ReleaseComObject(devices); }
        }

        /// <summary>Um endpoint vira 1..N jacks. Sem ficha do driver (HDMI, USB), entra mesmo assim, sem posição nem cor.</summary>
        private static void Describe(IMMDevice device, bool render, List<AudioJack> jacks)
        {
            var name = FriendlyName(device);
            var found = new List<AudioJack>();
            try { ReadJacks(device, render, name, found); }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                found.Clear(); // ficha pela metade engana: melhor o endpoint entrar "pelado"
                Log.Warn($"Jacks de áudio, {name}: {ex.Message.Trim()}");
            }
            if (found.Count == 0) found.Add(new AudioJack { Device = name, Render = render });
            jacks.AddRange(found);
        }

        private static void ReadJacks(IMMDevice device, bool render, string name, List<AudioJack> found)
        {
            var iidTopology = typeof(IDeviceTopology).GUID;
            // Endpoint de software sem topologia responde E_NOINTERFACE: é resposta, não erro.
            if (device.Activate(ref iidTopology, ClsCtxAll, IntPtr.Zero, out var topologyObj) != 0 || topologyObj == null) return;
            try
            {
                var topology = (IDeviceTopology)topologyObj;
                topology.GetConnectorCount(out var connectors);
                if (connectors == 0) return;
                // A topologia de um endpoint tem sempre um conector só (o 0); ele aponta para o da placa de som.
                topology.GetConnector(0, out var endpointSide);
                try
                {
                    if (endpointSide.GetConnectedTo(out var adapterSide) != 0 || adapterSide == null) return; // solto: virtual
                    try
                    {
                        // O conector da placa também é IPart (mesmo objeto COM: libera uma vez só); a ficha do jack mora nele.
                        var part = (IPart)adapterSide;
                        var iidJack = typeof(IKsJackDescription).GUID;
                        if (part.Activate(ClsCtxAll, ref iidJack, out var descriptionObj) != 0 || descriptionObj == null) return;
                        try { Fill((IKsJackDescription)descriptionObj, part, name, render, found); }
                        finally { Marshal.ReleaseComObject(descriptionObj); }
                    }
                    finally { Marshal.ReleaseComObject(adapterSide); }
                }
                finally { Marshal.ReleaseComObject(endpointSide); }
            }
            finally { Marshal.ReleaseComObject(topologyObj); }
        }

        /// <summary>Um KSJACK_DESCRIPTION por índice: o mesmo endpoint pode ter vários jacks (frontal + traseiro).</summary>
        private static void Fill(IKsJackDescription description, IPart part, string name, bool render, List<AudioJack> found)
        {
            var iidModern = typeof(IKsJackDescription2).GUID;
            // O irmão novo é opcional: sem ele (driver antigo), segue sem detecção de inserção.
            object? modernObj = null;
            IKsJackDescription2? modern = null;
            if (part.Activate(ClsCtxAll, ref iidModern, out modernObj) == 0 && modernObj != null)
                modern = modernObj as IKsJackDescription2;
            try
            {
                description.GetJackCount(out var count);
                for (uint i = 0; i < count; i++)
                {
                    description.GetJackDescription(i, out var raw);
                    var jack = new AudioJack
                    {
                        Device = name,
                        Render = render,
                        Location = LocationWord(raw.GeoLocation),
                        Color = ColorWord(raw.Color),
                    };
                    if (modern != null)
                        try
                        {
                            modern.GetJackDescription2(i, out var raw2);
                            jack.PresenceSupported = (raw2.JackCapabilities & PresenceDetectCapability) != 0;
                        }
                        catch (COMException) { } // índice que o driver não cobre: fica sem detecção
                    // Sem presence detect, muitos codecs devolvem IsConnected sempre ligado; isso enganaria a bancada.
                    jack.Connected = jack.PresenceSupported ? raw.IsConnected != 0 : (bool?)null;
                    found.Add(jack);
                }
            }
            finally { if (modernObj != null) Marshal.ReleaseComObject(modernObj); }
        }

        private static string FriendlyName(IMMDevice device)
        {
            IPropertyStore? store = null;
            try
            {
                device.OpenPropertyStore(StgmRead, out store);
                // PKEY_Device_FriendlyName: o mesmo nome que o painel de som do Windows mostra.
                var key = new PropertyKey { FormatId = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), PropertyId = 14 };
                store.GetValue(ref key, out var value);
                try { return value.Type == VtLpwstr && value.Pointer != IntPtr.Zero ? Marshal.PtrToStringUni(value.Pointer) ?? "" : ""; }
                finally { PropVariantClear(ref value); }
            }
            catch (COMException ex)
            {
                Log.Warn("Jacks de áudio, nome do endpoint: " + ex.Message.Trim());
                return "";
            }
            finally { if (store != null) Marshal.ReleaseComObject(store); }
        }

        // ---------- mapeadores puros, para a tela e os testes ----------

        /// <summary>
        /// EPcxGeoLocation (ksmedia.h) em palavra. Left e Right viram "lateral": na bancada ninguém sabe
        /// que lado o fabricante chamou de esquerdo. Código sem palavra útil fica vazio: melhor calar que chutar.
        /// </summary>
        internal static string LocationWord(uint geoLocation) => geoLocation switch
        {
            1 => "traseiro",     // eGeoLocRear
            2 => "frontal",      // eGeoLocFront
            3 or 4 => "lateral", // eGeoLocLeft / eGeoLocRight
            5 => "em cima",      // eGeoLocTop
            6 => "embaixo",      // eGeoLocBottom
            7 => "traseiro",     // eGeoLocRearPanel (painel traseiro deslizante)
            9 => "interno",      // eGeoLocInsideMobileLid
            0x0A => "traseiro",  // eGeoLocDrivebay (baia/slot de unidade)
            0x0C => "interno",   // eGeoLocOutsideMobileLid
            _ => "",             // 8 riser, 0x0B HDMI, 0x0D ATAPI, 0x0E não se aplica, e códigos novos
        };

        /// <summary>
        /// A cor nomeada mais próxima (distância RGB simples). KSJACK_DESCRIPTION.Color é COLORREF
        /// 0x00BBGGRR — azul no byte alto, vermelho no baixo —, e cada driver manda um tom seu da tabela clássica.
        /// </summary>
        internal static string ColorWord(uint color)
        {
            int r = (int)(color & 0xFF), g = (int)((color >> 8) & 0xFF), b = (int)((color >> 16) & 0xFF);
            var best = "";
            var bestDistance = int.MaxValue;
            foreach (var (name, nr, ng, nb) in NamedColors)
            {
                var distance = (r - nr) * (r - nr) + (g - ng) * (g - ng) + (b - nb) * (b - nb);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = name;
                }
            }
            return best;
        }

        /// <summary>As cores clássicas dos jacks (guia PC System Design): verde saída, rosa microfone, azul line-in...</summary>
        private static readonly (string Name, int R, int G, int B)[] NamedColors =
        {
            ("verde", 0, 255, 0),
            ("rosa", 255, 128, 192),
            ("azul", 0, 128, 255),
            ("preto", 0, 0, 0),
            ("laranja", 255, 165, 0),
            ("cinza", 128, 128, 128),
            ("amarelo", 255, 255, 0),
            ("branco", 255, 255, 255),
            ("vermelho", 255, 0, 0),
        };

        // ---------- COM do Core Audio (mmdeviceapi.h e devicetopology.h), só o que este arquivo usa ----------
        // Métodos na ordem exata da vtable: um fora do lugar chama a função errada sem aviso nenhum.
        // Os marcados "nunca chamado" existem só para segurar a posição (IntPtr onde o tipo não importa).

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumeratorComObject { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
        private interface IMMDeviceEnumerator
        {
            void EnumAudioEndpoints(int dataFlow, uint stateMask, out IMMDeviceCollection devices);
            void GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);   // nunca chamado
            void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device); // nunca chamado
            void RegisterEndpointNotificationCallback(IntPtr client);                       // nunca chamado
            void UnregisterEndpointNotificationCallback(IntPtr client);                     // nunca chamado
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
        private interface IMMDeviceCollection
        {
            void GetCount(out uint count);
            void Item(uint index, out IMMDevice device);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("D666063F-1587-4E43-81F1-B948E807363F")]
        private interface IMMDevice
        {
            // PreserveSig: endpoint sem a interface pedida responde E_NOINTERFACE, que aqui é resposta normal.
            [PreserveSig]
            int Activate(ref Guid iid, uint clsCtx, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object? activated);
            void OpenPropertyStore(uint access, out IPropertyStore store);
            void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);                    // nunca chamado
            void GetState(out uint state);                                                  // nunca chamado
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
        private interface IPropertyStore
        {
            void GetCount(out uint count);                                                  // nunca chamado
            void GetAt(uint index, out PropertyKey key);                                    // nunca chamado
            void GetValue(ref PropertyKey key, out PropVariant value);
            void SetValue(ref PropertyKey key, ref PropVariant value);                      // nunca chamado: só leitura
            void Commit();                                                                  // nunca chamado
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("2A07407E-6497-4A18-9787-32F79BD0D98F")]
        private interface IDeviceTopology
        {
            void GetConnectorCount(out uint count);
            void GetConnector(uint index, out IConnector connector);
            void GetSubunitCount(out uint count);                                           // nunca chamado
            void GetSubunit(uint index, out IntPtr subunit);                                // nunca chamado
            void GetPartById(uint id, out IntPtr part);                                     // nunca chamado
            void GetDeviceId([MarshalAs(UnmanagedType.LPWStr)] out string id);              // nunca chamado
            void GetSignalPath(IntPtr from, IntPtr to, [MarshalAs(UnmanagedType.Bool)] bool rejectMixedPaths, out IntPtr parts); // nunca chamado
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("9C2C4058-23F5-41DE-877A-DF3AF236A09E")]
        private interface IConnector
        {
            void GetConnectorType(out int type); // "GetType" na API, renomeado para não esconder object.GetType: só a posição conta
            void GetDataFlow(out int flow);                                                 // nunca chamado
            void ConnectTo(IntPtr other);                                                   // nunca chamado
            void Disconnect();                                                              // nunca chamado
            void IsConnected([MarshalAs(UnmanagedType.Bool)] out bool connected);           // nunca chamado (é o elo da topologia, não o plugue)
            // PreserveSig: conector solto responde E_NOTFOUND, normal em endpoint de software.
            [PreserveSig]
            int GetConnectedTo(out IConnector? other);
            void GetConnectorIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id); // nunca chamado
            void GetDeviceIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);    // nunca chamado
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("AE2DE0E4-5BCA-4F2D-AA46-5D13F8FDB3A9")]
        private interface IPart
        {
            void GetName([MarshalAs(UnmanagedType.LPWStr)] out string name);                // nunca chamado
            void GetLocalId(out uint id);                                                   // nunca chamado
            void GetGlobalId([MarshalAs(UnmanagedType.LPWStr)] out string id);              // nunca chamado
            void GetPartType(out int type);                                                 // nunca chamado
            void GetSubType(out Guid subType);                                              // nunca chamado
            void GetControlInterfaceCount(out uint count);                                  // nunca chamado
            void GetControlInterface(uint index, out IntPtr description);                   // nunca chamado
            void EnumPartsIncoming(out IntPtr parts);                                       // nunca chamado
            void EnumPartsOutgoing(out IntPtr parts);                                       // nunca chamado
            void GetTopologyObject(out IntPtr topology);                                    // nunca chamado
            // PreserveSig: parte sem a interface pedida responde E_NOINTERFACE (HDMI e USB não têm ficha de jack).
            [PreserveSig]
            int Activate(uint clsContext, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object? activated);
            void RegisterControlChangeCallback(ref Guid iid, IntPtr notify);                // nunca chamado
            void UnregisterControlChangeCallback(IntPtr notify);                            // nunca chamado
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("4509F757-2D46-4637-8E62-CE7DB944F57B")]
        private interface IKsJackDescription
        {
            void GetJackCount(out uint count);
            void GetJackDescription(uint index, out KsJackDescription description);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("478F3A9B-E0C9-4827-9228-6F5505FFE76A")]
        private interface IKsJackDescription2
        {
            void GetJackCount(out uint count);                                              // nunca chamado (vale o do irmão velho)
            void GetJackDescription2(uint index, out KsJackDescription2 description);
        }

        /// <summary>KSJACK_DESCRIPTION do ksmedia.h: 7 DWORDs seguidos.</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct KsJackDescription
        {
            public uint ChannelMapping;
            public uint Color;       // COLORREF 0x00BBGGRR
            public uint ConnectionType;
            public uint GeoLocation; // EPcxGeoLocation
            public uint GenLocation;
            public uint PortConnection;
            public int IsConnected;  // BOOL; só vale quando o jack tem presence detect
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KsJackDescription2
        {
            public uint DeviceStateInfo;
            public uint JackCapabilities; // bit 0x2 = detecta inserção
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PropertyKey
        {
            public Guid FormatId;
            public uint PropertyId;
        }

        /// <summary>PROPVARIANT reduzido: aqui só sai texto (VT_LPWSTR); o resto é espaço reservado do layout.</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct PropVariant
        {
            public ushort Type;
            public ushort Reserved1;
            public ushort Reserved2;
            public ushort Reserved3;
            public IntPtr Pointer;
            public IntPtr Reserved4;
        }

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PropVariant value);
    }

    /// <summary>Tom de teste por canal, para fone e alto-falante: WAV estéreo gerado em memória.</summary>
    internal static class SpeakerTone
    {
        private const int SampleRate = 44100;
        /// <summary>-8 dB: alto o bastante para o teste, sem susto no fone.</summary>
        private const double Amplitude = 0.4 * short.MaxValue;
        private static readonly object Gate = new();
        // Enquanto toca, as referências moram aqui: sem elas o GC recolheria o SoundPlayer e cortaria o som no meio.
        private static SoundPlayer? _player;
        private static MemoryStream? _stream;

        /// <summary>WAV PCM 16 bits, 44100 Hz, estéreo; canal desligado = silêncio. Rampa de 10 ms nas pontas evita o estalo.</summary>
        internal static byte[] Wav(bool left, bool right, int seconds, int hz)
        {
            // É um tom de teste, não um sintetizador: pedido fora do razoável é encolhido, não vira erro.
            seconds = Math.Max(1, Math.Min(60, seconds));
            hz = Math.Max(20, Math.Min(20000, hz));
            var samples = seconds * SampleRate;
            var wav = new byte[44 + samples * 4];
            WriteAscii(wav, 0, "RIFF");
            WriteInt(wav, 4, wav.Length - 8);
            WriteAscii(wav, 8, "WAVE");
            WriteAscii(wav, 12, "fmt ");
            WriteInt(wav, 16, 16);             // tamanho do bloco fmt
            WriteShort(wav, 20, 1);            // PCM
            WriteShort(wav, 22, 2);            // canais
            WriteInt(wav, 24, SampleRate);
            WriteInt(wav, 28, SampleRate * 4); // bytes por segundo
            WriteShort(wav, 32, 4);            // bytes por quadro (2 canais x 16 bits)
            WriteShort(wav, 34, 16);           // bits por amostra
            WriteAscii(wav, 36, "data");
            WriteInt(wav, 40, samples * 4);
            var fade = SampleRate / 100; // 10 ms
            for (var i = 0; i < samples; i++)
            {
                var gain = 1.0;
                if (i < fade) gain = i / (double)fade;
                else if (i > samples - fade) gain = (samples - i) / (double)fade;
                var sample = (short)Math.Round(Amplitude * gain * Math.Sin(2 * Math.PI * hz * i / SampleRate));
                var at = 44 + i * 4;
                if (left) { wav[at] = (byte)sample; wav[at + 1] = (byte)(sample >> 8); }
                if (right) { wav[at + 2] = (byte)sample; wav[at + 3] = (byte)(sample >> 8); }
            }
            return wav;
        }

        /// <summary>Toca no endpoint padrão, num fio próprio do SoundPlayer: a tela não espera o som acabar.</summary>
        public static void Play(bool left, bool right, int seconds = 2, int hz = 440)
        {
            try
            {
                var stream = new MemoryStream(Wav(left, right, seconds, hz), writable: false);
                var player = new SoundPlayer(stream);
                lock (Gate)
                {
                    _player?.Stop(); // clique novo cala o tom anterior em vez de sobrepor
                    _player?.Dispose();
                    _stream?.Dispose();
                    _player = player;
                    _stream = stream;
                }
                player.Play();
            }
            catch (Exception ex) when (ex is InvalidOperationException or ExternalException or IOException)
            {
                Log.Warn("Tom de teste: " + ex.Message.Trim());
            }
        }

        private static void WriteAscii(byte[] wav, int at, string text)
        {
            for (var i = 0; i < text.Length; i++) wav[at + i] = (byte)text[i];
        }

        private static void WriteInt(byte[] wav, int at, int value)
        {
            wav[at] = (byte)value;
            wav[at + 1] = (byte)(value >> 8);
            wav[at + 2] = (byte)(value >> 16);
            wav[at + 3] = (byte)(value >> 24);
        }

        private static void WriteShort(byte[] wav, int at, short value)
        {
            wav[at] = (byte)value;
            wav[at + 1] = (byte)(value >> 8);
        }
    }

    /// <summary>
    /// VU do microfone padrão (winmm waveIn): nível de pico 0..1 enquanto aberto, lido pela tela num timer.
    /// SÓ o nível — nenhuma amostra é guardada nem vai para arquivo, por privacidade.
    /// </summary>
    internal sealed class MicMeter : IDisposable
    {
        private const int SampleRate = 44100;
        private const int BufferCount = 3;
        /// <summary>~50 ms de áudio mono 16 bits por buffer: VU vivo sem pesar.</summary>
        private const int BufferBytes = SampleRate / 20 * 2;
        private const uint WaveMapper = 0xFFFFFFFF;
        private const uint CallbackFunction = 0x30000;
        private const uint WimData = 0x3C0;
        private const int StillPlaying = 33; // WAVERR_STILLPLAYING
        private static readonly int HeaderSize = Marshal.SizeOf<WaveHeader>();

        // O driver chama OnWave por um fio do sistema sem o GC saber: o delegate mora num campo e a instância
        // aberta fica presa em _active, para nenhum dos dois ser recolhido com callback nativo pendente.
        private static MicMeter? _active;
        private readonly WaveInProc _callback;
        // WAVEHDR + dados em memória não gerenciada: o driver escreve lá, e o GC não pode mover nada disso.
        private readonly IntPtr[] _headers = new IntPtr[BufferCount];
        private readonly short[] _samples = new short[BufferBytes / 2];
        private IntPtr _handle;
        private volatile bool _closing;
        private int _inCallback; // quantos OnWave estão executando agora: o Dispose espera zerar antes do FreeHGlobal
        private volatile float _level;

        private MicMeter() => _callback = OnWave;

        /// <summary>Pico recente, 0..1, com decaimento suave para o ponteiro não tremer.</summary>
        public float Level => _level;

        /// <summary>Abre o microfone padrão. Sem microfone, ou o winmm recusou: nulo + aviso.</summary>
        public static MicMeter? Start()
        {
            if (waveInGetNumDevs() == 0)
            {
                Log.Warn("VU do microfone: nenhum aparelho de captura.");
                return null;
            }
            var meter = new MicMeter();
            if (meter.Open())
            {
                _active = meter;
                return meter;
            }
            meter.Dispose(); // desfaz o que tiver aberto pela metade
            return null;
        }

        private bool Open()
        {
            var format = new WaveFormatEx
            {
                FormatTag = 1, // PCM
                Channels = 1,
                SamplesPerSec = SampleRate,
                AvgBytesPerSec = SampleRate * 2,
                BlockAlign = 2,
                BitsPerSample = 16,
            };
            var code = waveInOpen(out _handle, WaveMapper, ref format, _callback, IntPtr.Zero, CallbackFunction);
            if (code != 0)
            {
                _handle = IntPtr.Zero;
                Log.Warn("VU do microfone: waveInOpen devolveu " + code);
                return false;
            }
            for (var i = 0; i < BufferCount; i++)
            {
                var memory = Marshal.AllocHGlobal(HeaderSize + BufferBytes);
                _headers[i] = memory;
                var header = new WaveHeader { Data = IntPtr.Add(memory, HeaderSize), BufferLength = BufferBytes };
                Marshal.StructureToPtr(header, memory, false);
                if (waveInPrepareHeader(_handle, memory, HeaderSize) != 0 || waveInAddBuffer(_handle, memory, HeaderSize) != 0)
                {
                    Log.Warn("VU do microfone: não deu para enfileirar os buffers.");
                    return false;
                }
            }
            if (waveInStart(_handle) != 0)
            {
                Log.Warn("VU do microfone: waveInStart recusou.");
                return false;
            }
            return true;
        }

        /// <summary>WIM_DATA: mede o pico do buffer cheio e o devolve ao driver — o áudio em si é descartado.</summary>
        private void OnWave(IntPtr handle, uint message, IntPtr instance, IntPtr header, IntPtr reserved)
        {
            if (message != WimData) return;
            // O contador segura o FreeHGlobal do Dispose enquanto este callback lê os buffers: sem ele,
            // um WIM_DATA atrasado leria memória já liberada (queda do app no fio de áudio).
            Interlocked.Increment(ref _inCallback);
            try
            {
                if (_closing) return;
                var done = Marshal.PtrToStructure<WaveHeader>(header);
                var count = Math.Min((int)(done.BytesRecorded / 2), _samples.Length);
                Marshal.Copy(done.Data, _samples, 0, count);
                var peak = 0;
                for (var i = 0; i < count; i++)
                {
                    int sample = _samples[i];
                    if (sample < 0) sample = -sample;
                    if (sample > peak) peak = sample;
                }
                // Pico novo sobe na hora; no silêncio, o nível escorrega para baixo aos poucos (80% por buffer).
                _level = Math.Max(peak / 32768f, _level * 0.8f);
                if (!_closing) waveInAddBuffer(handle, header, HeaderSize);
            }
            finally { Interlocked.Decrement(ref _inCallback); }
        }

        /// <summary>Para, desprepara e fecha o waveIn; libera a memória dos buffers. Chamar duas vezes não faz mal.</summary>
        public void Dispose()
        {
            _closing = true; // o callback vê antes do reset e para de re-enfileirar
            if (_handle != IntPtr.Zero)
            {
                waveInStop(_handle);
                waveInReset(_handle); // devolve os buffers pendentes (dispara os últimos WIM_DATA)
                foreach (var header in _headers)
                    if (header != IntPtr.Zero && waveInUnprepareHeader(_handle, header, HeaderSize) == StillPlaying)
                    {
                        // Um callback atrasado re-enfileirou na janelinha entre o aviso e o reset: devolve e solta de novo.
                        waveInReset(_handle);
                        waveInUnprepareHeader(_handle, header, HeaderSize);
                    }
                waveInClose(_handle);
                _handle = IntPtr.Zero;
            }
            // Um callback que já tinha passado da checagem de _closing termina antes de a memória sumir.
            SpinWait.SpinUntil(() => Volatile.Read(ref _inCallback) == 0);
            for (var i = 0; i < _headers.Length; i++)
                if (_headers[i] != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(_headers[i]);
                    _headers[i] = IntPtr.Zero;
                }
            if (_active == this) _active = null;
            _level = 0;
        }

        // ---------- winmm, direto: todo Windows daqui para cima o tem ----------

        private delegate void WaveInProc(IntPtr handle, uint message, IntPtr instance, IntPtr param1, IntPtr param2);

        [StructLayout(LayoutKind.Sequential)]
        private struct WaveFormatEx
        {
            public ushort FormatTag;
            public ushort Channels;
            public uint SamplesPerSec;
            public uint AvgBytesPerSec;
            public ushort BlockAlign;
            public ushort BitsPerSample;
            public ushort Size;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WaveHeader
        {
            public IntPtr Data;
            public uint BufferLength;
            public uint BytesRecorded;
            public IntPtr User;
            public uint Flags;
            public uint Loops;
            public IntPtr Next;
            public IntPtr Reserved;
        }

        [DllImport("winmm.dll")] private static extern uint waveInGetNumDevs();
        [DllImport("winmm.dll")] private static extern int waveInOpen(out IntPtr handle, uint device, ref WaveFormatEx format, WaveInProc callback, IntPtr instance, uint flags);
        [DllImport("winmm.dll")] private static extern int waveInPrepareHeader(IntPtr handle, IntPtr header, int size);
        [DllImport("winmm.dll")] private static extern int waveInUnprepareHeader(IntPtr handle, IntPtr header, int size);
        [DllImport("winmm.dll")] private static extern int waveInAddBuffer(IntPtr handle, IntPtr header, int size);
        [DllImport("winmm.dll")] private static extern int waveInStart(IntPtr handle);
        [DllImport("winmm.dll")] private static extern int waveInStop(IntPtr handle);
        [DllImport("winmm.dll")] private static extern int waveInReset(IntPtr handle);
        [DllImport("winmm.dll")] private static extern int waveInClose(IntPtr handle);
    }
}
