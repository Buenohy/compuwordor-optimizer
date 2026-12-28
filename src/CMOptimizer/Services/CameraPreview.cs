using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>Uma câmera de vídeo que o Media Foundation enxerga.</summary>
    internal sealed class CameraDevice
    {
        /// <summary>Nome amigável ("Integrated Camera", "USB Camera"...).</summary>
        public string Name = "";
        /// <summary>Symbolic link do aparelho: é com ele que Open abre.</summary>
        public string Id = "";
    }

    /// <summary>
    /// Preview ao vivo das câmeras, SÓ EXIBIÇÃO (regra de privacidade do projeto): cada quadro vai do
    /// aparelho direto para um WriteableBitmap em memória e morre ali — nenhum arquivo de imagem ou
    /// vídeo é criado, nem temporário. Fala com o Media Foundation (existe desde o Vista/7) por COM
    /// declarado aqui embaixo, porque o .NET Framework não o expõe.
    /// </summary>
    internal static class CameraPreview
    {
        /// <summary>Maior lado do preview: 1280 chega para conferir a imagem sem pesar; 4K não ajuda ninguém aqui.</summary>
        private const int MaxSide = 1280;

        private static readonly object StartGate = new();
        private static bool _started;
        private static bool _startFailed;

        /// <summary>As câmeras de vídeo presentes. Sem câmera, sem MF (Windows N) ou com erro: lista vazia, nunca exceção.</summary>
        public static List<CameraDevice> List()
        {
            var cameras = new List<CameraDevice>();
            if (!EnsureStartup()) return cameras;
            IMFAttributes? attributes = null;
            var array = IntPtr.Zero;
            var count = 0;
            try
            {
                if (Mf.MFCreateAttributes(out attributes, 1) < 0 || attributes == null)
                {
                    Log.Warn("Câmera: o MFCreateAttributes recusou.");
                    return cameras;
                }
                var typeKey = Mf.SourceType;
                var vidcap = Mf.SourceTypeVidcap;
                if (attributes.SetGUID(ref typeKey, ref vidcap) < 0)
                {
                    Log.Warn("Câmera: não deu para pedir só as fontes de vídeo.");
                    return cameras;
                }
                var hr = Mf.MFEnumDeviceSources(attributes, out array, out count);
                if (hr < 0)
                {
                    Log.Warn("Câmera: a enumeração falhou (0x" + hr.ToString("X8") + ")");
                    return cameras;
                }
                for (var i = 0; i < count; i++)
                    ReadDevice(array, i, cameras);
            }
            catch (Exception ex) // garantia do contrato: lista do que deu vale mais que derrubar quem chamou
            {
                Log.Warn("Câmera: a enumeração parou no meio (" + ex.Message.Trim() + ")");
            }
            finally
            {
                if (attributes != null) Marshal.ReleaseComObject(attributes);
                if (array != IntPtr.Zero) Marshal.FreeCoTaskMem(array);
            }
            return cameras;
        }

        /// <summary>
        /// Abre a câmera pelo symbolic link e começa a ler. Nulo quando não abriu (ocupada por outro
        /// programa, removida, sem MF), sempre com aviso no registro. Recebe o Dispatcher porque o
        /// WriteableBitmap só nasce — e só aceita escrita — na linha da UI.
        /// </summary>
        public static CameraSession? Open(string id, Dispatcher ui)
        {
            if (string.IsNullOrEmpty(id))
            {
                Log.Warn("Câmera: pedido de abrir sem symbolic link.");
                return null;
            }
            if (!EnsureStartup()) return null;
            IMFMediaSource? source = null;
            IMFSourceReader? reader = null;
            try
            {
                source = CreateSource(id);
                if (source == null) return null;
                reader = CreateReader(source);
                if (reader == null) return Abort(reader, source);
                // O próprio reader converte o que a câmera mandar (YUY2, NV12, MJPG...) para RGB32.
                if (!RequestRgb32(reader, 0, 0))
                {
                    Log.Warn("Câmera: o aparelho não negociou RGB32.");
                    return Abort(reader, source);
                }
                if (CurrentFormat(reader) is not { } format) return Abort(reader, source);
                var (w, h, stride) = format;
                var (cw, ch) = ClampSize(w, h);
                if (cw != w || ch != h)
                {
                    // Pede a versão encolhida. O redimensionador do reader veio no Windows 8:
                    // no 7 a recusa é o normal e o preview segue no tamanho cheio do stream.
                    if (RequestRgb32(reader, cw, ch))
                    {
                        if (CurrentFormat(reader) is not { } resized) return Abort(reader, source);
                        (w, h, stride) = resized;
                    }
                }
                WriteableBitmap surface;
                try
                {
                    int bw = w, bh = h;
                    surface = ui.Invoke(() => new WriteableBitmap(bw, bh, 96, 96, PixelFormats.Bgr32, null));
                }
                catch (Exception ex) when (ex is InvalidOperationException or TaskCanceledException)
                {
                    Log.Warn("Câmera: a linha da UI não criou o bitmap (" + ex.Message.Trim() + ")");
                    return Abort(reader, source);
                }
                var session = new CameraSession(surface, ui, reader, source, w, h, stride);
                reader = null; // daqui em diante os objetos são da sessão: o Dispose dela é quem solta
                source = null;
                return session;
            }
            catch (Exception ex) // garantia do contrato: quem chamou recebe nulo e um aviso, nunca a exceção
            {
                Log.Warn("Câmera: não deu para abrir (" + ex.Message.Trim() + ")");
                return Abort(reader, source);
            }
        }

        // ---------- mapeadores puros, para a tela e os testes ----------

        /// <summary>
        /// Teto de 1280 no maior lado, mantendo a proporção (preview é para conferir a imagem, não 4K).
        /// Medida inválida (zero ou negativa) vira o VGA padrão.
        /// </summary>
        internal static (int W, int H) ClampSize(int w, int h)
        {
            if (w <= 0 || h <= 0) return (640, 480);
            var longest = Math.Max(w, h);
            if (longest <= MaxSide) return (w, h);
            var scale = (double)MaxSide / longest;
            return (Math.Max(1, (int)Math.Round(w * scale)), Math.Max(1, (int)Math.Round(h * scale)));
        }

        /// <summary>
        /// Desvira um quadro bottom-up: com MF_MT_DEFAULT_STRIDE negativo o buffer começa pela linha de
        /// BAIXO da imagem (o DIB clássico). Copia linha a linha na ordem inversa; o sinal do stride não
        /// importa, só o tamanho da linha. src e dst precisam de height × |stride| bytes.
        /// </summary>
        internal static void CopyFlipped(byte[] src, int stride, int height, byte[] dst)
        {
            var row = Math.Abs(stride);
            for (var y = 0; y < height; y++)
                Buffer.BlockCopy(src, (height - 1 - y) * row, dst, y * row, row);
        }

        // ---------- conversa com o Media Foundation ----------

        /// <summary>
        /// MFStartup(MFSTARTUP_LITE) uma vez por processo. O MFShutdown nunca é chamado, de propósito:
        /// listas e sessões podem se cruzar em linhas diferentes, e o fim do processo limpa o Media
        /// Foundation de qualquer jeito — contagem de referência aqui só compraria uma corrida.
        /// </summary>
        private static bool EnsureStartup()
        {
            lock (StartGate)
            {
                if (_started) return true;
                if (_startFailed) return false; // já avisado uma vez: sem eco no registro
                try
                {
                    var hr = Mf.MFStartup(Mf.Version, Mf.StartupLite);
                    if (hr >= 0)
                    {
                        _started = true;
                        return true;
                    }
                    Log.Warn("Câmera: MFStartup devolveu 0x" + hr.ToString("X8"));
                }
                catch (DllNotFoundException)
                {
                    // Windows "N" sem o Media Feature Pack: não há mfplat.dll. Sem câmera, sem drama.
                    Log.Warn("Câmera: este Windows está sem o Media Foundation (edição N sem o Media Feature Pack?).");
                }
                catch (EntryPointNotFoundException)
                {
                    Log.Warn("Câmera: o mfplat.dll daqui não tem o MFStartup.");
                }
                _startFailed = true;
                return false;
            }
        }

        /// <summary>Um IMFActivate da enumeração vira CameraDevice. Aparelho que falhe é pulado com aviso.</summary>
        private static void ReadDevice(IntPtr array, int index, List<CameraDevice> cameras)
        {
            var unknown = Marshal.ReadIntPtr(array, index * IntPtr.Size);
            if (unknown == IntPtr.Zero) return;
            object? activate = null;
            try
            {
                activate = Marshal.GetObjectForIUnknown(unknown);
                // IMFActivate herda IMFAttributes: o QI do cast é legítimo e poupa declarar a interface inteira.
                var attributes = (IMFAttributes)activate;
                if (AllocatedString(attributes, Mf.SymbolicLink) is not { } id)
                {
                    Log.Warn("Câmera: um aparelho veio sem symbolic link e foi pulado.");
                    return;
                }
                cameras.Add(new CameraDevice
                {
                    Name = AllocatedString(attributes, Mf.FriendlyName) ?? "Câmera",
                    Id = id,
                });
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                Log.Warn("Câmera: o aparelho " + index + " não respondeu (" + ex.Message.Trim() + ")");
            }
            finally
            {
                if (activate != null) Marshal.ReleaseComObject(activate);
                // A enumeração entregou cada IMFActivate com uma referência nossa; o RCW criou outra.
                Marshal.Release(unknown);
            }
        }

        /// <summary>Texto de um atributo (GetAllocatedString), liberando o CoTaskMem; nulo quando não há.</summary>
        private static string? AllocatedString(IMFAttributes attributes, Guid key)
        {
            if (attributes.GetAllocatedString(ref key, out var value, out var length) < 0 || value == IntPtr.Zero)
                return null;
            try
            {
                var text = Marshal.PtrToStringUni(value, (int)length).Trim('\0').Trim();
                return text.Length > 0 ? text : null;
            }
            finally { Marshal.FreeCoTaskMem(value); }
        }

        /// <summary>O IMFMediaSource do aparelho, pelos atributos SOURCE_TYPE + SYMBOLIC_LINK; nulo com aviso.</summary>
        private static IMFMediaSource? CreateSource(string id)
        {
            IMFAttributes? attributes = null;
            try
            {
                if (Mf.MFCreateAttributes(out attributes, 2) < 0 || attributes == null)
                {
                    Log.Warn("Câmera: o MFCreateAttributes recusou.");
                    return null;
                }
                var typeKey = Mf.SourceType;
                var vidcap = Mf.SourceTypeVidcap;
                var linkKey = Mf.SymbolicLink;
                if (attributes.SetGUID(ref typeKey, ref vidcap) < 0 || attributes.SetString(ref linkKey, id) < 0)
                {
                    Log.Warn("Câmera: não deu para montar os atributos do aparelho.");
                    return null;
                }
                var hr = Mf.MFCreateDeviceSource(attributes, out var source);
                if (hr < 0 || source == null)
                {
                    Log.Warn("Câmera: não abriu (0x" + hr.ToString("X8") + ") — em uso por outro programa ou removida?");
                    return null;
                }
                return source;
            }
            finally { if (attributes != null) Marshal.ReleaseComObject(attributes); }
        }

        /// <summary>O source reader síncrono com ENABLE_VIDEO_PROCESSING (conversão para RGB32); nulo com aviso.</summary>
        private static IMFSourceReader? CreateReader(IMFMediaSource source)
        {
            IMFAttributes? attributes = null;
            try
            {
                if (Mf.MFCreateAttributes(out attributes, 1) < 0 || attributes == null)
                {
                    Log.Warn("Câmera: o MFCreateAttributes recusou.");
                    return null;
                }
                var key = Mf.EnableVideoProcessing;
                if (attributes.SetUINT32(ref key, 1) < 0)
                {
                    Log.Warn("Câmera: não deu para ligar a conversão de vídeo do leitor.");
                    return null;
                }
                var hr = Mf.MFCreateSourceReaderFromMediaSource(source, attributes, out var reader);
                if (hr < 0 || reader == null)
                {
                    Log.Warn("Câmera: o leitor não abriu (0x" + hr.ToString("X8") + ")");
                    return null;
                }
                return reader;
            }
            finally { if (attributes != null) Marshal.ReleaseComObject(attributes); }
        }

        /// <summary>
        /// Pede RGB32 no primeiro stream de vídeo; com w e h &gt; 0 pede também o tamanho. A recusa do
        /// tamanho não ganha aviso aqui: quem chama sabe que redimensionar é luxo do Windows 8+.
        /// </summary>
        private static bool RequestRgb32(IMFSourceReader reader, int w, int h)
        {
            IMFMediaType? type = null;
            try
            {
                if (Mf.MFCreateMediaType(out type) < 0 || type == null) return false;
                var majorKey = Mf.MajorType;
                var video = Mf.MediaTypeVideo;
                var subKey = Mf.Subtype;
                var rgb32 = Mf.VideoFormatRgb32;
                if (type.SetGUID(ref majorKey, ref video) < 0 || type.SetGUID(ref subKey, ref rgb32) < 0) return false;
                if (w > 0 && h > 0)
                {
                    var sizeKey = Mf.FrameSize;
                    // MF_MT_FRAME_SIZE é um UINT64: largura nos 32 bits altos, altura nos baixos.
                    if (type.SetUINT64(ref sizeKey, ((ulong)(uint)w << 32) | (uint)h) < 0) return false;
                }
                return reader.SetCurrentMediaType(Mf.FirstVideoStream, IntPtr.Zero, type) >= 0;
            }
            finally { if (type != null) Marshal.ReleaseComObject(type); }
        }

        /// <summary>Largura, altura e stride do tipo negociado. O stride pode ser negativo (imagem de cabeça para baixo).</summary>
        private static (int W, int H, int Stride)? CurrentFormat(IMFSourceReader reader)
        {
            IMFMediaType? type = null;
            try
            {
                if (reader.GetCurrentMediaType(Mf.FirstVideoStream, out type) < 0 || type == null)
                {
                    Log.Warn("Câmera: o leitor não contou o formato atual.");
                    return null;
                }
                var sizeKey = Mf.FrameSize;
                if (type.GetUINT64(ref sizeKey, out var packed) < 0)
                {
                    Log.Warn("Câmera: o formato veio sem tamanho de quadro.");
                    return null;
                }
                var w = (int)(packed >> 32);
                var h = (int)(packed & 0xFFFFFFFF);
                if (w <= 0 || h <= 0)
                {
                    Log.Warn($"Câmera: tamanho de quadro sem sentido ({w}×{h}).");
                    return null;
                }
                // MF_MT_DEFAULT_STRIDE é guardado como UINT32, mas é um INT32 disfarçado: negativo = bottom-up.
                var strideKey = Mf.DefaultStride;
                var stride = type.GetUINT32(ref strideKey, out var raw) >= 0 ? unchecked((int)raw) : w * 4;
                // Sem o atributo, ou com linha menor que os pixels, vale o stride natural do RGB32 (positivo).
                if (Math.Abs(stride) < w * 4) stride = w * 4;
                return (w, h, stride);
            }
            finally { if (type != null) Marshal.ReleaseComObject(type); }
        }

        /// <summary>Desfaz uma abertura pela metade: solta o que existir e devolve nulo para encadear no return.</summary>
        private static CameraSession? Abort(IMFSourceReader? reader, IMFMediaSource? source)
        {
            if (reader != null) Marshal.ReleaseComObject(reader);
            if (source != null)
            {
                try { source.Shutdown(); } // apaga a luz mesmo quando a abertura morreu no meio
                catch (Exception ex) when (ex is COMException or InvalidComObjectException) { }
                Marshal.ReleaseComObject(source);
            }
            return null;
        }
    }

    /// <summary>
    /// Sessão de preview: quadros RGB chegando num WriteableBitmap, SÓ em memória — nada vai a disco.
    /// Descartar fecha a câmera (a luz apaga). FrameArrived dispara na linha do leitor: o que mexer na
    /// tela, a aba agenda no Dispatcher (a pintura do Surface a sessão já agenda sozinha).
    /// </summary>
    internal sealed class CameraSession : IDisposable
    {
        private readonly Dispatcher _ui;
        private readonly IMFSourceReader _reader;
        private readonly IMFMediaSource _source;
        private readonly Thread _thread;
        private readonly object _gate = new();
        /// <summary>O último quadro completo, já de cabeça para cima; o leitor escreve e a UI lê, sob o _gate.</summary>
        private readonly byte[] _shared;
        /// <summary>Só existe com stride negativo: o quadro como veio do MF, antes de desvirar. Só o leitor toca.</summary>
        private readonly byte[]? _upsideDown;
        private readonly int _height;
        private readonly int _rowBytes;
        private readonly bool _bottomUp;
        private readonly Int32Rect _rect;
        private volatile bool _stop;
        private bool _disposed;
        private int _paintPending;

        /// <summary>O quadro vivo, no tamanho negociado com o aparelho: a aba põe num Image e pronto.</summary>
        public WriteableBitmap Surface { get; }

        /// <summary>Quadro novo copiado. Disparado na LINHA DO LEITOR, nunca na da UI.</summary>
        public event Action? FrameArrived;

        internal CameraSession(WriteableBitmap surface, Dispatcher ui, IMFSourceReader reader, IMFMediaSource source, int width, int height, int stride)
        {
            Surface = surface;
            _ui = ui;
            _reader = reader;
            _source = source;
            _height = height;
            _bottomUp = stride < 0;
            _rowBytes = Math.Abs(stride); // WritePixels aceita stride maior que width×4: padding fica como veio
            _rect = new Int32Rect(0, 0, width, height);
            _shared = new byte[_rowBytes * height];
            _upsideDown = _bottomUp ? new byte[_rowBytes * height] : null;
            // Prioridade abaixo do normal: o preview flui, mas não briga com a UI nem esquenta o PC.
            _thread = new Thread(ReadLoop) { IsBackground = true, Name = "camera-preview", Priority = ThreadPriority.BelowNormal };
            _thread.Start();
        }

        /// <summary>Fecha a câmera: para o leitor e solta o aparelho — a luz TEM de apagar. Chamar duas vezes não faz mal.</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _stop = true;
            // O Shutdown da fonte destrava um ReadSample pendente (vira MF_E_SHUTDOWN) e já solta o aparelho.
            try { _source.Shutdown(); }
            catch (Exception ex) when (ex is COMException or InvalidComObjectException) { }
            if (_thread.IsAlive && !_thread.Join(1000))
                Log.Warn("Câmera: o leitor não parou em 1 s; os objetos serão soltos assim mesmo.");
            // Com os RCWs soltos, uma chamada atrasada do leitor vira InvalidComObjectException, que ele trata.
            Marshal.ReleaseComObject(_reader);
            Marshal.ReleaseComObject(_source);
        }

        /// <summary>O fio "camera-preview": um estouro aqui derrubaria o app inteiro, então nada escapa.</summary>
        private void ReadLoop()
        {
            try { Pump(); }
            catch (Exception ex)
            {
                if (!_stop) Log.Warn("Câmera: o leitor caiu (" + ex.Message.Trim() + ")");
            }
        }

        /// <summary>Lê quadros em laço síncrono até o Dispose, o fim do stream ou um HRESULT de erro.</summary>
        private void Pump()
        {
            while (!_stop)
            {
                IMFSample? sample = null;
                int hr;
                uint flags;
                try
                {
                    hr = _reader.ReadSample(Mf.FirstVideoStream, 0, out _, out flags, out _, out sample);
                }
                catch (InvalidComObjectException) { break; } // o Dispose soltou o leitor embaixo de nós
                try
                {
                    if (_stop) break;
                    if (hr < 0)
                    {
                        Log.Warn("Câmera: a leitura parou (0x" + hr.ToString("X8") + ")");
                        break;
                    }
                    if ((flags & Mf.EndOfStream) != 0)
                    {
                        Log.Warn("Câmera: o fluxo terminou (aparelho desligado ou removido).");
                        break;
                    }
                    if (sample == null) continue; // tick ou gap do stream: sem quadro, sem drama
                    if (!CopyFrame(sample)) continue;
                }
                finally { if (sample != null) Marshal.ReleaseComObject(sample); }
                SchedulePaint();
                FrameArrived?.Invoke();
            }
        }

        /// <summary>Sample → bytes do buffer compartilhado. O quadro só existe em memória: nada vai a arquivo.</summary>
        private bool CopyFrame(IMFSample sample)
        {
            IMFMediaBuffer? buffer = null;
            try
            {
                var hr = sample.ConvertToContiguousBuffer(out buffer);
                if (hr < 0 || buffer == null)
                {
                    Log.Warn("Câmera: o quadro não virou buffer contíguo (0x" + hr.ToString("X8") + ")");
                    _stop = true; // isso não melhora sozinho: encerra o laço
                    return false;
                }
                hr = buffer.Lock(out var data, out _, out var length);
                if (hr < 0)
                {
                    Log.Warn("Câmera: o buffer do quadro não abriu (0x" + hr.ToString("X8") + ")");
                    _stop = true;
                    return false;
                }
                try
                {
                    if (length < (uint)_shared.Length) return false; // quadro mais curto que o formato: descarta
                    if (_bottomUp)
                    {
                        Marshal.Copy(data, _upsideDown!, 0, _shared.Length);
                        lock (_gate) CameraPreview.CopyFlipped(_upsideDown!, -_rowBytes, _height, _shared);
                    }
                    else
                    {
                        lock (_gate) Marshal.Copy(data, _shared, 0, _shared.Length);
                    }
                    return true;
                }
                finally { buffer.Unlock(); }
            }
            catch (Exception ex) when (ex is COMException or InvalidComObjectException)
            {
                if (!_stop) Log.Warn("Câmera: quadro perdido (" + ex.Message.Trim() + ")");
                return false;
            }
            finally { if (buffer != null) Marshal.ReleaseComObject(buffer); }
        }

        /// <summary>Uma pintura agendada por vez: se a UI está atrasada, o quadro novo entra no lugar do velho.</summary>
        private void SchedulePaint()
        {
            if (Interlocked.Exchange(ref _paintPending, 1) != 0) return;
            try { _ui.BeginInvoke(DispatcherPriority.Render, new Action(Paint)); }
            catch (InvalidOperationException) { } // o Dispatcher já desligou junto com a janela
        }

        /// <summary>Na linha da UI: o quadro compartilhado vira pixels do Surface.</summary>
        private void Paint()
        {
            Interlocked.Exchange(ref _paintPending, 0); // antes de ler: quadro que chegar durante a pintura agenda outra
            if (_disposed) return;
            lock (_gate) Surface.WritePixels(_rect, _shared, _rowBytes, 0);
        }
    }

    // ---------- COM e P/Invoke do Media Foundation (mfplat/mf/mfreadwrite), só o que a câmera usa ----------
    // Privado deste arquivo de propósito, como no UsbTree: não engorda o Native.cs. Métodos na ordem
    // exata da vtable; os "nunca chamado" existem só para segurar a posição. O interop COM do .NET não
    // herda slots: interfaces derivadas (IMFMediaType, IMFSample) repetem os 30 métodos de IMFAttributes.

    internal static class Mf
    {
        /// <summary>MF_VERSION do SDK: MF_SDK_VERSION (2) nos 16 bits altos, MF_API_VERSION (0x70) nos baixos.</summary>
        internal const uint Version = 0x20070;
        /// <summary>MFSTARTUP_LITE: sem a camada de sockets, que um preview local nunca usa.</summary>
        internal const uint StartupLite = 1;
        /// <summary>MF_SOURCE_READER_FIRST_VIDEO_STREAM.</summary>
        internal const uint FirstVideoStream = 0xFFFFFFFC;
        /// <summary>MF_SOURCE_READERF_ENDOFSTREAM nos stream flags do ReadSample.</summary>
        internal const uint EndOfStream = 0x2;

        internal static readonly Guid SourceType = new("C60AC5FE-252A-478F-A0EF-BC8FA5F7CAD3");            // MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE
        internal static readonly Guid SourceTypeVidcap = new("8AC3587A-4AE7-42D8-99E0-0A6013EEF90F");      // ..._SOURCE_TYPE_VIDCAP_GUID
        internal static readonly Guid FriendlyName = new("60D0E559-52F8-4FA2-BBCE-ACDB34A8EC01");          // ..._FRIENDLY_NAME
        internal static readonly Guid SymbolicLink = new("58F0AAD8-22BF-4F8A-BB3D-D2C4978C6E2F");          // ..._VIDCAP_SYMBOLIC_LINK
        internal static readonly Guid EnableVideoProcessing = new("FB394F3D-CCF1-42EE-BBB3-F9B845D5681D"); // MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING
        internal static readonly Guid MajorType = new("48EBA18E-F8C9-4687-BF11-0A74C9F96A8F");             // MF_MT_MAJOR_TYPE
        internal static readonly Guid Subtype = new("F7E34C9A-42E8-4714-B74B-CB29D72C35E5");               // MF_MT_SUBTYPE
        internal static readonly Guid FrameSize = new("1652C33D-D6B2-4012-B834-72030849A37D");             // MF_MT_FRAME_SIZE
        internal static readonly Guid DefaultStride = new("644B4E48-1E02-4516-B0EB-C01CA9D49AC6");         // MF_MT_DEFAULT_STRIDE
        internal static readonly Guid MediaTypeVideo = new("73646976-0000-0010-8000-00AA00389B71");        // MFMediaType_Video ('vids')
        /// <summary>MFVideoFormat_RGB32 (D3DFMT_X8R8G8B8 = 22): na memória little-endian é B,G,R,X — PixelFormats.Bgr32 casa direto.</summary>
        internal static readonly Guid VideoFormatRgb32 = new("00000016-0000-0010-8000-00AA00389B71");

        [DllImport("mfplat.dll")]
        internal static extern int MFStartup(uint version, uint flags);

        [DllImport("mfplat.dll")]
        internal static extern int MFCreateAttributes(out IMFAttributes? attributes, uint initialSize);

        [DllImport("mfplat.dll")]
        internal static extern int MFCreateMediaType(out IMFMediaType? type);

        /// <summary>Devolve um array CoTaskMem de ponteiros IMFActivate, cada um com uma referência nossa.</summary>
        [DllImport("mf.dll")]
        internal static extern int MFEnumDeviceSources(IMFAttributes attributes, out IntPtr activates, out int count);

        [DllImport("mf.dll")]
        internal static extern int MFCreateDeviceSource(IMFAttributes attributes, out IMFMediaSource? source);

        [DllImport("mfreadwrite.dll")]
        internal static extern int MFCreateSourceReaderFromMediaSource(IMFMediaSource source, IMFAttributes attributes, out IMFSourceReader? reader);
    }

    /// <summary>mfobjects.h. Também serve para os IMFActivate da enumeração (herdam esta interface).</summary>
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("2CD2D921-C447-44A7-A13C-4ADABFC247E3")]
    internal interface IMFAttributes
    {
        [PreserveSig] int GetItem(ref Guid key, IntPtr value);                                   // nunca chamado
        [PreserveSig] int GetItemType(ref Guid key, out int type);                               // nunca chamado
        [PreserveSig] int CompareItem(ref Guid key, IntPtr value, out int result);               // nunca chamado
        [PreserveSig] int Compare(IntPtr other, int matchType, out int result);                  // nunca chamado
        [PreserveSig] int GetUINT32(ref Guid key, out uint value);
        [PreserveSig] int GetUINT64(ref Guid key, out ulong value);
        [PreserveSig] int GetDouble(ref Guid key, out double value);                             // nunca chamado
        [PreserveSig] int GetGUID(ref Guid key, out Guid value);                                 // nunca chamado
        [PreserveSig] int GetStringLength(ref Guid key, out uint length);                        // nunca chamado
        [PreserveSig] int GetString(ref Guid key, IntPtr value, uint size, out uint length);     // nunca chamado
        [PreserveSig] int GetAllocatedString(ref Guid key, out IntPtr value, out uint length);
        [PreserveSig] int GetBlobSize(ref Guid key, out uint size);                              // nunca chamado
        [PreserveSig] int GetBlob(ref Guid key, IntPtr buffer, uint size, out uint used);        // nunca chamado
        [PreserveSig] int GetAllocatedBlob(ref Guid key, out IntPtr buffer, out uint size);      // nunca chamado
        [PreserveSig] int GetUnknown(ref Guid key, ref Guid iid, out IntPtr value);              // nunca chamado
        [PreserveSig] int SetItem(ref Guid key, IntPtr value);                                   // nunca chamado
        [PreserveSig] int DeleteItem(ref Guid key);                                              // nunca chamado
        [PreserveSig] int DeleteAllItems();                                                      // nunca chamado
        [PreserveSig] int SetUINT32(ref Guid key, uint value);
        [PreserveSig] int SetUINT64(ref Guid key, ulong value);
        [PreserveSig] int SetDouble(ref Guid key, double value);                                 // nunca chamado
        [PreserveSig] int SetGUID(ref Guid key, ref Guid value);
        [PreserveSig] int SetString(ref Guid key, [MarshalAs(UnmanagedType.LPWStr)] string value);
        [PreserveSig] int SetBlob(ref Guid key, IntPtr buffer, uint size);                       // nunca chamado
        [PreserveSig] int SetUnknown(ref Guid key, IntPtr value);                                // nunca chamado
        [PreserveSig] int LockStore();                                                           // nunca chamado
        [PreserveSig] int UnlockStore();                                                         // nunca chamado
        [PreserveSig] int GetCount(out uint count);                                              // nunca chamado
        [PreserveSig] int GetItemByIndex(uint index, out Guid key, IntPtr value);                // nunca chamado
        [PreserveSig] int CopyAllItems(IntPtr destination);                                      // nunca chamado
    }

    /// <summary>mfobjects.h: os 30 slots de IMFAttributes repetidos + 5 próprios.</summary>
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("44AE0FA8-EA31-4109-8D2E-4CAE4997C555")]
    internal interface IMFMediaType
    {
        [PreserveSig] int GetItem(ref Guid key, IntPtr value);                                   // nunca chamado
        [PreserveSig] int GetItemType(ref Guid key, out int type);                               // nunca chamado
        [PreserveSig] int CompareItem(ref Guid key, IntPtr value, out int result);               // nunca chamado
        [PreserveSig] int Compare(IntPtr other, int matchType, out int result);                  // nunca chamado
        [PreserveSig] int GetUINT32(ref Guid key, out uint value);
        [PreserveSig] int GetUINT64(ref Guid key, out ulong value);
        [PreserveSig] int GetDouble(ref Guid key, out double value);                             // nunca chamado
        [PreserveSig] int GetGUID(ref Guid key, out Guid value);                                 // nunca chamado
        [PreserveSig] int GetStringLength(ref Guid key, out uint length);                        // nunca chamado
        [PreserveSig] int GetString(ref Guid key, IntPtr value, uint size, out uint length);     // nunca chamado
        [PreserveSig] int GetAllocatedString(ref Guid key, out IntPtr value, out uint length);   // nunca chamado
        [PreserveSig] int GetBlobSize(ref Guid key, out uint size);                              // nunca chamado
        [PreserveSig] int GetBlob(ref Guid key, IntPtr buffer, uint size, out uint used);        // nunca chamado
        [PreserveSig] int GetAllocatedBlob(ref Guid key, out IntPtr buffer, out uint size);      // nunca chamado
        [PreserveSig] int GetUnknown(ref Guid key, ref Guid iid, out IntPtr value);              // nunca chamado
        [PreserveSig] int SetItem(ref Guid key, IntPtr value);                                   // nunca chamado
        [PreserveSig] int DeleteItem(ref Guid key);                                              // nunca chamado
        [PreserveSig] int DeleteAllItems();                                                      // nunca chamado
        [PreserveSig] int SetUINT32(ref Guid key, uint value);                                   // nunca chamado
        [PreserveSig] int SetUINT64(ref Guid key, ulong value);
        [PreserveSig] int SetDouble(ref Guid key, double value);                                 // nunca chamado
        [PreserveSig] int SetGUID(ref Guid key, ref Guid value);
        [PreserveSig] int SetString(ref Guid key, IntPtr value);                                 // nunca chamado
        [PreserveSig] int SetBlob(ref Guid key, IntPtr buffer, uint size);                       // nunca chamado
        [PreserveSig] int SetUnknown(ref Guid key, IntPtr value);                                // nunca chamado
        [PreserveSig] int LockStore();                                                           // nunca chamado
        [PreserveSig] int UnlockStore();                                                         // nunca chamado
        [PreserveSig] int GetCount(out uint count);                                              // nunca chamado
        [PreserveSig] int GetItemByIndex(uint index, out Guid key, IntPtr value);                // nunca chamado
        [PreserveSig] int CopyAllItems(IntPtr destination);                                      // nunca chamado
        // ---- daqui começa o IMFMediaType de verdade ----
        [PreserveSig] int GetMajorType(out Guid type);                                           // nunca chamado
        [PreserveSig] int IsCompressedFormat(out int compressed);                                // nunca chamado
        [PreserveSig] int IsEqual(IntPtr other, out uint flags);                                 // nunca chamado
        [PreserveSig] int GetRepresentation(Guid guid, out IntPtr representation);               // nunca chamado
        [PreserveSig] int FreeRepresentation(Guid guid, IntPtr representation);                  // nunca chamado
    }

    /// <summary>mfobjects.h: os 30 slots de IMFAttributes repetidos + 14 próprios; só o ConvertToContiguousBuffer interessa.</summary>
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("C40A00F2-B93A-4D80-AE8C-5A1C634F58E4")]
    internal interface IMFSample
    {
        [PreserveSig] int GetItem(ref Guid key, IntPtr value);                                   // nunca chamado
        [PreserveSig] int GetItemType(ref Guid key, out int type);                               // nunca chamado
        [PreserveSig] int CompareItem(ref Guid key, IntPtr value, out int result);               // nunca chamado
        [PreserveSig] int Compare(IntPtr other, int matchType, out int result);                  // nunca chamado
        [PreserveSig] int GetUINT32(ref Guid key, out uint value);                               // nunca chamado
        [PreserveSig] int GetUINT64(ref Guid key, out ulong value);                              // nunca chamado
        [PreserveSig] int GetDouble(ref Guid key, out double value);                             // nunca chamado
        [PreserveSig] int GetGUID(ref Guid key, out Guid value);                                 // nunca chamado
        [PreserveSig] int GetStringLength(ref Guid key, out uint length);                        // nunca chamado
        [PreserveSig] int GetString(ref Guid key, IntPtr value, uint size, out uint length);     // nunca chamado
        [PreserveSig] int GetAllocatedString(ref Guid key, out IntPtr value, out uint length);   // nunca chamado
        [PreserveSig] int GetBlobSize(ref Guid key, out uint size);                              // nunca chamado
        [PreserveSig] int GetBlob(ref Guid key, IntPtr buffer, uint size, out uint used);        // nunca chamado
        [PreserveSig] int GetAllocatedBlob(ref Guid key, out IntPtr buffer, out uint size);      // nunca chamado
        [PreserveSig] int GetUnknown(ref Guid key, ref Guid iid, out IntPtr value);              // nunca chamado
        [PreserveSig] int SetItem(ref Guid key, IntPtr value);                                   // nunca chamado
        [PreserveSig] int DeleteItem(ref Guid key);                                              // nunca chamado
        [PreserveSig] int DeleteAllItems();                                                      // nunca chamado
        [PreserveSig] int SetUINT32(ref Guid key, uint value);                                   // nunca chamado
        [PreserveSig] int SetUINT64(ref Guid key, ulong value);                                  // nunca chamado
        [PreserveSig] int SetDouble(ref Guid key, double value);                                 // nunca chamado
        [PreserveSig] int SetGUID(ref Guid key, ref Guid value);                                 // nunca chamado
        [PreserveSig] int SetString(ref Guid key, IntPtr value);                                 // nunca chamado
        [PreserveSig] int SetBlob(ref Guid key, IntPtr buffer, uint size);                       // nunca chamado
        [PreserveSig] int SetUnknown(ref Guid key, IntPtr value);                                // nunca chamado
        [PreserveSig] int LockStore();                                                           // nunca chamado
        [PreserveSig] int UnlockStore();                                                         // nunca chamado
        [PreserveSig] int GetCount(out uint count);                                              // nunca chamado
        [PreserveSig] int GetItemByIndex(uint index, out Guid key, IntPtr value);                // nunca chamado
        [PreserveSig] int CopyAllItems(IntPtr destination);                                      // nunca chamado
        // ---- daqui começa o IMFSample de verdade ----
        [PreserveSig] int GetSampleFlags(out uint flags);                                        // nunca chamado
        [PreserveSig] int SetSampleFlags(uint flags);                                            // nunca chamado
        [PreserveSig] int GetSampleTime(out long time);                                          // nunca chamado
        [PreserveSig] int SetSampleTime(long time);                                              // nunca chamado
        [PreserveSig] int GetSampleDuration(out long duration);                                  // nunca chamado
        [PreserveSig] int SetSampleDuration(long duration);                                      // nunca chamado
        [PreserveSig] int GetBufferCount(out uint count);                                        // nunca chamado
        [PreserveSig] int GetBufferByIndex(uint index, out IMFMediaBuffer? buffer);              // nunca chamado
        [PreserveSig] int ConvertToContiguousBuffer(out IMFMediaBuffer? buffer);
        [PreserveSig] int AddBuffer(IMFMediaBuffer buffer);                                      // nunca chamado
        [PreserveSig] int RemoveBufferByIndex(uint index);                                       // nunca chamado
        [PreserveSig] int RemoveAllBuffers();                                                    // nunca chamado
        [PreserveSig] int GetTotalLength(out uint length);                                       // nunca chamado
        [PreserveSig] int CopyToBuffer(IMFMediaBuffer buffer);                                   // nunca chamado
    }

    /// <summary>mfobjects.h.</summary>
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("045FA593-8799-42B8-BC8D-8968C6453507")]
    internal interface IMFMediaBuffer
    {
        [PreserveSig] int Lock(out IntPtr data, out uint maxLength, out uint currentLength);
        [PreserveSig] int Unlock();
        [PreserveSig] int GetCurrentLength(out uint length);                                     // nunca chamado
        [PreserveSig] int SetCurrentLength(uint length);                                         // nunca chamado
        [PreserveSig] int GetMaxLength(out uint length);                                         // nunca chamado
    }

    /// <summary>mfidl.h: os 4 slots de IMFMediaEventGenerator seguram posição; só o Shutdown interessa.</summary>
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("279A808D-AEC7-40C8-9C6B-A6B492C78A66")]
    internal interface IMFMediaSource
    {
        [PreserveSig] int GetEvent(uint flags, out IntPtr mediaEvent);                           // nunca chamado
        [PreserveSig] int BeginGetEvent(IntPtr callback, IntPtr state);                          // nunca chamado
        [PreserveSig] int EndGetEvent(IntPtr result, out IntPtr mediaEvent);                     // nunca chamado
        [PreserveSig] int QueueEvent(uint type, ref Guid extendedType, int status, IntPtr value); // nunca chamado
        [PreserveSig] int GetCharacteristics(out uint characteristics);                          // nunca chamado
        [PreserveSig] int CreatePresentationDescriptor(out IntPtr descriptor);                   // nunca chamado
        [PreserveSig] int Start(IntPtr descriptor, IntPtr timeFormat, IntPtr startPosition);     // nunca chamado (o reader dá o Start)
        [PreserveSig] int Stop();                                                                // nunca chamado
        [PreserveSig] int Pause();                                                               // nunca chamado
        [PreserveSig] int Shutdown();
    }

    /// <summary>mfreadwrite.h: o leitor síncrono.</summary>
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("70AE66F2-C809-4E4F-8915-BDCB406B7993")]
    internal interface IMFSourceReader
    {
        [PreserveSig] int GetStreamSelection(uint stream, out int selected);                     // nunca chamado
        [PreserveSig] int SetStreamSelection(uint stream, int selected);                         // nunca chamado (o primeiro stream de vídeo já vem ligado)
        [PreserveSig] int GetNativeMediaType(uint stream, uint index, out IMFMediaType? type);   // nunca chamado
        [PreserveSig] int GetCurrentMediaType(uint stream, out IMFMediaType? type);
        [PreserveSig] int SetCurrentMediaType(uint stream, IntPtr reserved, IMFMediaType type);
        [PreserveSig] int SetCurrentPosition(ref Guid format, IntPtr position);                  // nunca chamado
        [PreserveSig] int ReadSample(uint stream, uint controlFlags, out uint actualStream, out uint streamFlags, out long timestamp, out IMFSample? sample);
        [PreserveSig] int Flush(uint stream);                                                    // nunca chamado
        [PreserveSig] int GetServiceForStream(uint stream, ref Guid service, ref Guid iid, out IntPtr value); // nunca chamado
        [PreserveSig] int GetPresentationAttribute(uint stream, ref Guid attribute, IntPtr value);            // nunca chamado
    }
}
