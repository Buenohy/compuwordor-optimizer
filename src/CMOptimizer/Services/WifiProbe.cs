using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>Uma rede vista no ar, já resumida para a tela: um item por SSID.</summary>
    internal sealed class WifiNetwork
    {
        /// <summary>Nome da rede. Rede oculta (SSID vazio) nem entra na lista.</summary>
        public string Ssid = "";
        /// <summary>0..100: o wlanSignalQuality do Windows, que já vem em percentual.</summary>
        public int SignalPct;
        /// <summary>"2,4 GHz", "5 GHz" ou "6 GHz"; vazio quando o driver não contou a frequência.</summary>
        public string Band = "";
        /// <summary>"b/g", "n", "ac" ou "ax", o melhor padrão que a rede anuncia; vazio quando não deu para saber.</summary>
        public string Standard = "";
        /// <summary>A rede pede senha.</summary>
        public bool Secured;
    }

    /// <summary>
    /// Wi-Fi da bancada, falando direto com o wlanapi.dll (existe desde o Vista; máquina sem rádio
    /// degrada sem exceção). REGRA DE OURO: a senha digitada vive só em memória — nunca em arquivo
    /// nosso, nunca em log — e o perfil temporário do Windows que a carrega é SEMPRE apagado pelo
    /// Forget(), mesmo quando a conexão falhou.
    /// </summary>
    internal static class WifiProbe
    {
        /// <summary>Há interface WLAN? Falso também quando o serviço de redes sem fio está parado.</summary>
        public static bool RadioPresent()
        {
            if (!OpenFirstInterface(out var client, out _)) return false;
            WlanCloseHandle(client, IntPtr.Zero);
            return true;
        }

        /// <summary>
        /// Dispara uma varredura e lê o resultado por ~6 s (poll de 500 ms: registrar o callback de
        /// notificação avisaria mais cedo, mas é mais código para o mesmo fim). Um item por SSID, com
        /// o sinal mais forte, do mais forte para o mais fraco. Cancelado, fica a última leitura.
        /// Nunca lança: sem rádio ou com erro, vem a lista vazia e o motivo vai para o registro.
        /// </summary>
        public static List<WifiNetwork> Scan(CancellationToken ct)
        {
            var networks = new List<WifiNetwork>();
            if (!OpenFirstInterface(out var client, out var itf)) return networks;
            try
            {
                var err = WlanScan(client, ref itf, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                if (err != 0) Log.Warn("Wi-Fi: a varredura não começou (" + ErrorText(err) + "); fica a lista do último retrato");
                for (var i = 0; i < 12; i++) // ~6 s: a varredura típica fecha em 4
                {
                    if (ct.WaitHandle.WaitOne(500)) break; // cancelado: o que já foi lido serve
                    if (ReadNetworks(client, itf) is { } read) networks = read;
                }
            }
            catch (Exception ex) // garantia do contrato: a aba precisa de lista, nunca de exceção
            {
                Log.Warn("Wi-Fi: a leitura das redes parou no meio (" + ex.Message.Trim() + ")");
            }
            finally { WlanCloseHandle(client, IntPtr.Zero); }
            networks.Sort((a, b) => b.SignalPct.CompareTo(a.SignalPct));
            return networks;
        }

        /// <summary>SSID conectado agora, ou nulo quando a máquina está fora do Wi-Fi.</summary>
        public static string? ConnectedSsid()
        {
            if (!OpenFirstInterface(out var client, out var itf)) return null;
            try { return CurrentConnection(client, itf)?.Ssid; }
            finally { WlanCloseHandle(client, IntPtr.Zero); }
        }

        /// <summary>
        /// Cria o perfil temporário (todo usuário, sobrescrevendo) e conecta, esperando até ~20 s.
        /// Nulo = conectou; senão o motivo, em frase simples. NENHUMA saída daqui apaga o perfil —
        /// nem sucesso, nem falha, nem tempo esgotado, nem cancelamento: quem apaga é o Forget(),
        /// que a aba chama em finally. Assim a limpeza tem um caminho só e a senha não fica para trás.
        /// </summary>
        public static async Task<string?> Connect(string ssid, string password, bool secured, CancellationToken ct)
        {
            // Barrado aqui, nenhum perfil chegou a existir e o Forget() de depois não acha nada: tudo certo.
            if (ssid.Length == 0 || Encoding.UTF8.GetByteCount(ssid) > 32)
                return "o nome da rede não serve para um perfil (vazio ou longo demais)";
            if (secured && (password.Length < 8 || password.Length > 63))
                return "a senha de uma rede WPA2 tem de 8 a 63 caracteres";
            if (!OpenFirstInterface(out var client, out var itf))
                return "este computador está sem Wi-Fi, ou o serviço de redes sem fio parou";
            try
            {
                if (RadioOff(client, itf)) return "o rádio Wi-Fi está desligado (modo avião ou botão físico)";
                var err = WlanSetProfile(client, ref itf, 0, ProfileXml(ssid, password, secured), null, true, IntPtr.Zero, out var reason);
                if (err != 0) return "o Windows recusou o perfil temporário: " + ErrorText(err) + ", código do perfil " + reason;
                var par = new WLAN_CONNECTION_PARAMETERS
                {
                    wlanConnectionMode = ModeProfile,
                    strProfile = TempProfileName(ssid),
                    pDot11Ssid = IntPtr.Zero,        // o SSID já está dentro do perfil
                    pDesiredBssidList = IntPtr.Zero, // qualquer BSS da rede serve
                    dot11BssType = BssInfrastructure,
                    dwFlags = 0,
                };
                err = WlanConnect(client, ref itf, ref par, IntPtr.Zero);
                if (err != 0) return "o Windows recusou o pedido de conexão: " + ErrorText(err);
                for (var i = 0; i < 40; i++) // ~20 s
                {
                    try { await Task.Delay(500, ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) { return "a conexão foi cancelada"; }
                    // Enquanto desconectada, a consulta falha (ERROR_INVALID_STATE): é o "ainda não" do poll.
                    if (CurrentConnection(client, itf) is { } c && c.Ssid == ssid) return null;
                }
                // Separar "senha errada" de "sinal fraco" exigiria o callback de notificação da associação;
                // para a bancada, o motivo genérico com as duas hipóteses resolve.
                return "não conectou em 20 s: senha errada ou sinal fraco";
            }
            catch (Exception ex) // contrato: motivo em texto, nunca exceção — e nunca, jamais, a senha
            {
                Log.Warn("Wi-Fi: erro inesperado conectando em \"" + ssid + "\" (" + ex.Message.Trim() + ")");
                return "erro inesperado do Windows ao conectar";
            }
            finally { WlanCloseHandle(client, IntPtr.Zero); }
        }

        /// <summary>
        /// A limpeza prometida pelo Connect(): desconecta, se a conexão atual for a do perfil temporário
        /// deste SSID, e apaga o perfil — que carrega a senha. Verdadeiro = o perfil não existe mais
        /// (apagado agora, ou nunca criado); falso = ele FICOU no Windows e a tela não pode dizer
        /// "nada ficou salvo". O aviso no registro leva o SSID e nunca a senha.
        /// </summary>
        public static bool Forget(string ssid)
        {
            // Sem interface não dá para APAGAR nem para GARANTIR: um adaptador USB removido depois
            // do teste leva junto o acesso ao perfil, que continua no Windows. A tela avisa.
            if (!OpenFirstInterface(out var client, out var itf)) return false;
            try
            {
                var name = TempProfileName(ssid);
                if (CurrentConnection(client, itf) is { } c && c.Profile == name)
                {
                    var err = WlanDisconnect(client, ref itf, IntPtr.Zero);
                    if (err != 0) Log.Warn("Wi-Fi: não desconectou de \"" + ssid + "\" (" + ErrorText(err) + ")");
                }
                var del = WlanDeleteProfile(client, ref itf, name, IntPtr.Zero);
                if (del == 0 || del == ErrorNotFound) return true;
                Log.Warn("Wi-Fi: o perfil temporário de \"" + ssid + "\" não foi apagado (" + ErrorText(del) + ")");
                return false;
            }
            catch (Exception ex) // a limpeza roda no finally de quem chamou: não pode lançar por cima
            {
                Log.Warn("Wi-Fi: a limpeza do perfil de \"" + ssid + "\" falhou (" + ex.Message.Trim() + ")");
                return false;
            }
            finally { WlanCloseHandle(client, IntPtr.Zero); }
        }

        /// <summary>
        /// Varredura de partida: apaga perfis temporários do app que sobraram de uma sessão que caiu
        /// (queda de energia, app fechado no susto) — eles carregam senha de cliente. Silenciosa:
        /// máquina sem rádio ou erro vira no máximo um aviso no registro.
        /// </summary>
        public static void CleanLeftovers()
        {
            if (!OpenFirstInterface(out var client, out var itf)) return;
            var list = IntPtr.Zero;
            try
            {
                if (WlanGetProfileList(client, ref itf, IntPtr.Zero, out list) != 0) return;
                var count = Marshal.ReadInt32(list, 0); // dwNumberOfItems; os itens começam no byte 8
                var size = Marshal.SizeOf<WLAN_PROFILE_INFO>();
                for (var i = 0; i < count; i++)
                {
                    // A lista já é uma cópia em memória: apagar durante a leitura não a altera.
                    var name = Marshal.PtrToStructure<WLAN_PROFILE_INFO>(list + 8 + i * size).strProfileName;
                    if (!name.StartsWith(TempProfilePrefix, StringComparison.Ordinal)) continue;
                    var del = WlanDeleteProfile(client, ref itf, name, IntPtr.Zero);
                    if (del == 0) Log.Info("Wi-Fi: perfil temporário órfão apagado: " + name);
                    else if (del != ErrorNotFound) Log.Warn("Wi-Fi: perfil órfão \"" + name + "\" não foi apagado (" + ErrorText(del) + ")");
                }
            }
            catch (Exception ex)
            {
                Log.Warn("Wi-Fi: a varredura de perfis órfãos falhou (" + ex.Message.Trim() + ")");
            }
            finally
            {
                if (list != IntPtr.Zero) WlanFreeMemory(list);
                WlanCloseHandle(client, IntPtr.Zero);
            }
        }

        // ---------- mapeadores puros, para a tela e os testes ----------

        /// <summary>A banda pela frequência central do canal, em kHz, como vem na lista de BSS.</summary>
        internal static string BandWord(uint channelCenterKhz) => channelCenterKhz switch
        {
            >= 2401000 and <= 2495000 => "2,4 GHz",
            >= 5150000 and <= 5895000 => "5 GHz",
            >= 5925000 and <= 7125000 => "6 GHz",
            _ => "", // fora das faixas de Wi-Fi (ou zero, quando o driver não contou)
        };

        /// <summary>
        /// O padrão em sigla de caixa de roteador, a partir do dot11_phy_type. EHT (Wi-Fi 7) ainda
        /// aparece como "ax": para a bancada interessa "é rápido", não estrear número novo.
        /// </summary>
        internal static string StandardWord(int bestPhy) => bestPhy switch
        {
            4 or 5 or 6 => "b/g", // ofdm, hrdsss e erp: o mundo 802.11a/b/g inteiro numa sigla só
            7 => "n",             // ht
            8 => "ac",            // vht
            10 or 11 => "ax",     // he e eht
            _ => "",              // fhss, irbaseband, dmg e o que inventarem: não chuta sigla
        };

        /// <summary>
        /// O XML do perfil, SÓ EM MEMÓRIA: ele leva a senha em claro (protected=false), então nunca
        /// pode ir para arquivo, log ou tela. WPA2PSK/AES quando protegida; aberta sai sem sharedKey.
        /// </summary>
        internal static string ProfileXml(string ssid, string password, bool secured)
        {
            var security = secured
                ? "<authEncryption><authentication>WPA2PSK</authentication><encryption>AES</encryption><useOneX>false</useOneX></authEncryption>"
                  + "<sharedKey><keyType>passPhrase</keyType><protected>false</protected><keyMaterial>" + Escape(password) + "</keyMaterial></sharedKey>"
                : "<authEncryption><authentication>open</authentication><encryption>none</encryption><useOneX>false</useOneX></authEncryption>";
            return "<?xml version=\"1.0\"?>"
                + "<WLANProfile xmlns=\"http://www.microsoft.com/networking/WLAN/profile/v1\">"
                + "<name>" + Escape(TempProfileName(ssid)) + "</name>"
                + "<SSIDConfig><SSID><name>" + Escape(ssid) + "</name></SSID></SSIDConfig>"
                + "<connectionType>ESS</connectionType>"
                + "<connectionMode>manual</connectionMode>"
                + "<MSM><security>" + security + "</security></MSM>"
                + "</WLANProfile>";
        }

        /// <summary>O nome do perfil descartável: o prefixo diz de quem ele é e o que o Forget() procura.</summary>
        internal static string TempProfileName(string ssid) => TempProfilePrefix + ssid;

        private const string TempProfilePrefix = "CMOptimizer temporario: ";

        // ---------- conversa com o wlanapi ----------

        /// <summary>
        /// Abre o WLAN e acha a primeira interface. Falso = máquina sem rádio, Windows sem o recurso
        /// ou serviço parado: os chamadores degradam sem exceção, como manda o contrato da classe.
        /// </summary>
        private static bool OpenFirstInterface(out IntPtr client, out Guid itf)
        {
            client = IntPtr.Zero;
            itf = Guid.Empty;
            try
            {
                if (WlanOpenHandle(ApiVersion, IntPtr.Zero, out _, out client) != 0 || client == IntPtr.Zero)
                    return false;
            }
            catch (DllNotFoundException) { return false; }        // Windows Server sem o recurso de WLAN
            catch (EntryPointNotFoundException) { return false; } // wlanapi capada: trata como sem rádio
            var list = IntPtr.Zero;
            try
            {
                // WLAN_INTERFACE_INFO_LIST: a contagem abre a struct e os itens começam no byte 8.
                if (WlanEnumInterfaces(client, IntPtr.Zero, out list) == 0 && Marshal.ReadInt32(list, 0) >= 1)
                {
                    itf = Marshal.PtrToStructure<Guid>(list + 8); // o GUID é o primeiro campo do item
                    return true;
                }
                WlanCloseHandle(client, IntPtr.Zero);
                client = IntPtr.Zero;
                return false;
            }
            finally { if (list != IntPtr.Zero) WlanFreeMemory(list); }
        }

        /// <summary>Uma leitura da lista de redes, já deduplicada; nulo quando a consulta falhou.</summary>
        private static List<WifiNetwork>? ReadNetworks(IntPtr client, Guid itf)
        {
            var list = IntPtr.Zero;
            try
            {
                if (WlanGetAvailableNetworkList(client, ref itf, 0, IntPtr.Zero, out list) != 0) return null;
                var bands = BandBySsid(client, itf);
                var bySsid = new Dictionary<string, WifiNetwork>(StringComparer.Ordinal);
                var count = Marshal.ReadInt32(list, 0); // dwNumberOfItems; os itens começam no byte 8
                var size = Marshal.SizeOf<WLAN_AVAILABLE_NETWORK>();
                for (var i = 0; i < count; i++)
                {
                    var n = Marshal.PtrToStructure<WLAN_AVAILABLE_NETWORK>(list + 8 + i * size);
                    var ssid = SsidText(n.dot11Ssid);
                    if (ssid.Length == 0) continue; // rede oculta: sem nome não há o que mostrar nem pedir
                    // A lista repete o SSID (uma entrada por perfil e por tipo de rede): fica a de mais sinal.
                    if (bySsid.TryGetValue(ssid, out var seen) && seen.SignalPct >= (int)n.wlanSignalQuality) continue;
                    var best = 0;
                    for (var t = 0; t < n.uNumberOfPhyTypes && t < 8; t++) best = Math.Max(best, n.dot11PhyTypes[t]);
                    bySsid[ssid] = new WifiNetwork
                    {
                        Ssid = ssid,
                        SignalPct = (int)n.wlanSignalQuality,
                        Band = bands.TryGetValue(ssid, out var band) ? band : "",
                        Standard = StandardWord(best),
                        Secured = n.bSecurityEnabled != 0,
                    };
                }
                return new List<WifiNetwork>(bySsid.Values);
            }
            finally { if (list != IntPtr.Zero) WlanFreeMemory(list); }
        }

        /// <summary>
        /// A banda de cada SSID pela lista de BSS, porque a lista de redes não traz frequência.
        /// Vale a do BSS de melhor sinal: numa rede com 2,4 e 5 GHz, é onde o Windows tende a ficar.
        /// Driver sem a lista? Dicionário vazio e a banda fica "".
        /// </summary>
        private static Dictionary<string, string> BandBySsid(IntPtr client, Guid itf)
        {
            var bands = new Dictionary<string, string>(StringComparer.Ordinal);
            var list = IntPtr.Zero;
            try
            {
                // SSID nulo = todos os BSS do último retrato; aí o tipo e a segurança são ignorados.
                if (WlanGetNetworkBssList(client, ref itf, IntPtr.Zero, BssAny, false, IntPtr.Zero, out list) != 0)
                    return bands;
                var best = new Dictionary<string, uint>(StringComparer.Ordinal);
                var count = Marshal.ReadInt32(list, 4); // AQUI a contagem é o 2º campo: dwTotalSize vem antes
                var size = Marshal.SizeOf<WLAN_BSS_ENTRY>();
                for (var i = 0; i < count; i++)
                {
                    var e = Marshal.PtrToStructure<WLAN_BSS_ENTRY>(list + 8 + i * size);
                    var ssid = SsidText(e.dot11Ssid);
                    var band = BandWord(e.ulChCenterFrequency);
                    if (ssid.Length == 0 || band.Length == 0) continue;
                    if (best.TryGetValue(ssid, out var quality) && quality >= e.uLinkQuality) continue;
                    best[ssid] = e.uLinkQuality;
                    bands[ssid] = band;
                }
            }
            finally { if (list != IntPtr.Zero) WlanFreeMemory(list); }
            return bands;
        }

        /// <summary>
        /// O que a interface usa agora: (perfil, SSID), ou nulo quando desconectada — sem conexão a
        /// consulta devolve ERROR_INVALID_STATE, o que para nós não é um erro.
        /// </summary>
        private static (string Profile, string Ssid)? CurrentConnection(IntPtr client, Guid itf)
        {
            var data = IntPtr.Zero;
            try
            {
                if (WlanQueryInterface(client, ref itf, OpcodeCurrentConnection, IntPtr.Zero, out var size, out data, IntPtr.Zero) != 0
                    || size < (uint)Marshal.SizeOf<WLAN_CONNECTION_HEAD>())
                    return null;
                var c = Marshal.PtrToStructure<WLAN_CONNECTION_HEAD>(data);
                return c.isState == StateConnected ? (c.strProfileName, SsidText(c.dot11Ssid)) : null;
            }
            finally { if (data != IntPtr.Zero) WlanFreeMemory(data); }
        }

        /// <summary>
        /// Verdadeiro quando nenhum rádio da interface está ligado e algum está desligado de fato
        /// (por software = modo avião ou atalho; por hardware = chavinha). Estado desconhecido ou
        /// consulta sem resposta não condena: na dúvida, deixa a conexão tentar.
        /// </summary>
        private static bool RadioOff(IntPtr client, Guid itf)
        {
            var data = IntPtr.Zero;
            try
            {
                if (WlanQueryInterface(client, ref itf, OpcodeRadioState, IntPtr.Zero, out var size, out data, IntPtr.Zero) != 0 || size < 4)
                    return false;
                // WLAN_RADIO_STATE: a contagem e, por rádio físico, 3 DWORDs (índice, software, hardware).
                var phys = Math.Min(Marshal.ReadInt32(data, 0), (int)(size - 4) / 12);
                var anyOff = false;
                for (var i = 0; i < phys; i++)
                {
                    var sw = Marshal.ReadInt32(data, 4 + i * 12 + 4);
                    var hw = Marshal.ReadInt32(data, 4 + i * 12 + 8);
                    if (sw == RadioOn && hw == RadioOn) return false; // um rádio ligado basta
                    if (sw == RadioOffState || hw == RadioOffState) anyOff = true;
                }
                return anyOff;
            }
            finally { if (data != IntPtr.Zero) WlanFreeMemory(data); }
        }

        // ---------- miúdos ----------

        /// <summary>
        /// Os bytes do SSID como texto. O ar não declara codificação; UTF-8 é o que os aparelhos de
        /// hoje usam, e byte inválido vira "�" sem lançar. SSID só de zeros (oculto) acaba vazio.
        /// </summary>
        private static string SsidText(DOT11_SSID ssid)
        {
            var length = Math.Min((int)ssid.uSSIDLength, 32);
            return length <= 0 ? "" : Encoding.UTF8.GetString(ssid.ucSSID, 0, length).Trim('\0');
        }

        /// <summary>Escape de conteúdo de elemento XML. O &amp; vai primeiro para não escapar os escapes.</summary>
        private static string Escape(string text) =>
            text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

        /// <summary>O erro do wlanapi é código Win32: o texto na língua do Windows, com o número para busca.</summary>
        private static string ErrorText(uint code) =>
            new Win32Exception(unchecked((int)code)).Message.Trim() + " [" + code + "]";

        // ---------- P/Invoke e structs, privados de propósito: WLAN é só daqui e não engorda o Native.cs ----------

        private const uint ApiVersion = 2;             // cliente "Vista ou mais novo": vale do 7 ao 11
        private const int OpcodeCurrentConnection = 7; // WLAN_INTF_OPCODE
        private const int OpcodeRadioState = 4;
        private const int StateConnected = 1;          // WLAN_INTERFACE_STATE
        private const int ModeProfile = 0;             // WLAN_CONNECTION_MODE: conectar por perfil salvo
        private const int BssInfrastructure = 1;       // DOT11_BSS_TYPE
        private const int BssAny = 3;
        private const int RadioOn = 1;                 // DOT11_RADIO_STATE
        private const int RadioOffState = 2;
        private const uint ErrorNotFound = 1168;       // o perfil já não existia: para o Forget, missão cumprida

#pragma warning disable 649 // os campos chegam prontos do wlanapi (PtrToStructure), nunca por atribuição nossa

        // O wlanapi.h usa alinhamento natural (nada de pshpack): structs sem Pack, iguais no x64 e no x86.

        /// <summary>SSID cru: tamanho + até 32 bytes, sem terminador e sem codificação declarada.</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct DOT11_SSID
        {
            public uint uSSIDLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] ucSSID;
        }

        /// <summary>Item da lista do WlanGetAvailableNetworkList (628 bytes nas duas arquiteturas).</summary>
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WLAN_AVAILABLE_NETWORK
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string strProfileName;
            public DOT11_SSID dot11Ssid;
            public int dot11BssType;
            public uint uNumberOfBssids;
            public int bNetworkConnectable;
            public uint wlanNotConnectableReason;
            public uint uNumberOfPhyTypes;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)] public int[] dot11PhyTypes; // dot11_phy_type
            public int bMorePhyTypes;
            public uint wlanSignalQuality; // 0..100: o Windows já entrega percentual
            public int bSecurityEnabled;
            public int dot11DefaultAuthAlgorithm;
            public int dot11DefaultCipherAlgorithm;
            public uint dwFlags;
            public uint dwReserved;
        }

        /// <summary>Conjunto de taxas dentro do WLAN_BSS_ENTRY: aqui só ocupa o espaço do layout.</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct WLAN_RATE_SET
        {
            public uint uRateSetLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 126)] public ushort[] usRateSet;
        }

        /// <summary>
        /// Item da lista do WlanGetNetworkBssList (360 bytes). Daqui interessam a frequência central,
        /// que a lista de redes não tem, e o uLinkQuality, para eleger o BSS mais forte de cada SSID.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct WLAN_BSS_ENTRY
        {
            public DOT11_SSID dot11Ssid;
            public uint uPhyId;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)] public byte[] dot11Bssid;
            public int dot11BssType;
            public int dot11BssPhyType;
            public int lRssi;
            public uint uLinkQuality;
            public byte bInRegDomain; // BOOLEAN de 1 byte; o alinhamento natural repõe o resto no lugar
            public ushort usBeaconPeriod;
            public ulong ullTimestamp;
            public ulong ullHostTimestamp;
            public ushort usCapabilityInformation;
            public uint ulChCenterFrequency; // em kHz: o que o BandWord traduz
            public WLAN_RATE_SET wlanRateSet;
            public uint ulIeOffset;
            public uint ulIeSize;
        }

        /// <summary>
        /// Só o começo do WLAN_CONNECTION_ATTRIBUTES: estado, modo, perfil e o SSID da associação.
        /// O resto (os atributos de segurança) fica no buffer sem ser lido: PtrToStructure copia só isto.
        /// </summary>
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WLAN_CONNECTION_HEAD
        {
            public int isState; // WLAN_INTERFACE_STATE: 1 = conectado
            public int wlanConnectionMode;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string strProfileName;
            public DOT11_SSID dot11Ssid; // primeiro campo do WLAN_ASSOCIATION_ATTRIBUTES
        }

#pragma warning restore 649

        /// <summary>Entrada do WlanConnect: aqui sempre por perfil e infraestrutura, o resto nulo.</summary>
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WLAN_CONNECTION_PARAMETERS
        {
            public int wlanConnectionMode;
            [MarshalAs(UnmanagedType.LPWStr)] public string strProfile;
            public IntPtr pDot11Ssid;
            public IntPtr pDesiredBssidList;
            public int dot11BssType;
            public uint dwFlags;
        }

        // O retorno de todas é código de erro Win32 (0 = deu certo): nada aqui usa SetLastError.

        [DllImport("wlanapi.dll")]
        private static extern uint WlanOpenHandle(uint clientVersion, IntPtr reserved, out uint negotiatedVersion, out IntPtr clientHandle);

        [DllImport("wlanapi.dll")]
        private static extern uint WlanCloseHandle(IntPtr clientHandle, IntPtr reserved);

        [DllImport("wlanapi.dll")]
        private static extern void WlanFreeMemory(IntPtr memory);

        [DllImport("wlanapi.dll")]
        private static extern uint WlanEnumInterfaces(IntPtr clientHandle, IntPtr reserved, out IntPtr interfaceList);

        [DllImport("wlanapi.dll")]
        private static extern uint WlanScan(IntPtr clientHandle, ref Guid interfaceGuid, IntPtr ssid, IntPtr ieData, IntPtr reserved);

        [DllImport("wlanapi.dll")]
        private static extern uint WlanGetAvailableNetworkList(IntPtr clientHandle, ref Guid interfaceGuid, uint flags, IntPtr reserved, out IntPtr networkList);

        [DllImport("wlanapi.dll")]
        private static extern uint WlanGetNetworkBssList(IntPtr clientHandle, ref Guid interfaceGuid, IntPtr ssid, int bssType, [MarshalAs(UnmanagedType.Bool)] bool securityEnabled, IntPtr reserved, out IntPtr bssList);

        [DllImport("wlanapi.dll")]
        private static extern uint WlanQueryInterface(IntPtr clientHandle, ref Guid interfaceGuid, int opcode, IntPtr reserved, out uint dataSize, out IntPtr data, IntPtr opcodeValueType);

        [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)]
        private static extern uint WlanSetProfile(IntPtr clientHandle, ref Guid interfaceGuid, uint flags, string profileXml, string? allUserProfileSecurity, [MarshalAs(UnmanagedType.Bool)] bool overwrite, IntPtr reserved, out uint reasonCode);

        [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)]
        private static extern uint WlanConnect(IntPtr clientHandle, ref Guid interfaceGuid, ref WLAN_CONNECTION_PARAMETERS parameters, IntPtr reserved);

        [DllImport("wlanapi.dll")]
        private static extern uint WlanDisconnect(IntPtr clientHandle, ref Guid interfaceGuid, IntPtr reserved);

        [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)]
        private static extern uint WlanDeleteProfile(IntPtr clientHandle, ref Guid interfaceGuid, string profileName, IntPtr reserved);

        [DllImport("wlanapi.dll")]
        private static extern uint WlanGetProfileList(IntPtr clientHandle, ref Guid interfaceGuid, IntPtr reserved, out IntPtr profileList);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WLAN_PROFILE_INFO
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string strProfileName;
            public uint dwFlags;
        }
    }
}
