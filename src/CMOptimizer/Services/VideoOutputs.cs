using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>Uma saída de vídeo que a placa oferece, com ou sem monitor plugado.</summary>
    internal sealed class VideoOutput
    {
        /// <summary>LUID do adaptador achatado (High &lt;&lt; 32 | Low), para distinguir as GPUs.</summary>
        public long AdapterId;
        public uint TargetId;
        /// <summary>Palavra de KindWord: "HDMI", "DisplayPort", "interna (eDP)"...</summary>
        public string Kind = "";
        /// <summary>Este alvo está com monitor ligado agora.</summary>
        public bool Active;
        /// <summary>targetAvailable do caminho; false = quase certo um conector fantasma do driver.</summary>
        public bool Available;
        /// <summary>Nome do monitor (EDID) quando dá para ler; senão vazio.</summary>
        public string Monitor = "";
    }

    /// <summary>
    /// As saídas de vídeo via QueryDisplayConfig, SÓ LEITURA. QDC_ALL_PATHS traz também os conectores
    /// sem monitor, então a aba consegue dizer "o HDMI está livre". O interop fica privado aqui porque
    /// só este serviço fala com essa família de funções; o que é compartilhado mora no Native.cs.
    /// </summary>
    internal static class VideoOutputs
    {
        private const uint QdcAllPaths = 1;          // QDC_ALL_PATHS: caminhos ativos e inativos
        private const uint PathActive = 1;           // DISPLAYCONFIG_PATH_ACTIVE (flags do caminho)
        private const uint TargetInUse = 1;          // DISPLAYCONFIG_TARGET_IN_USE (statusFlags do alvo)
        private const uint GetTargetName = 2;        // DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME
        private const uint FriendlyNameFromEdid = 1; // bit 0 das flags do DISPLAYCONFIG_TARGET_DEVICE_NAME
        private const int InsufficientBuffer = 122;  // ERROR_INSUFFICIENT_BUFFER

        /// <summary>
        /// Fotografa as saídas agora. Erro da API vira lista vazia com aviso no registro, nunca exceção:
        /// a aba chama de novo a cada WM_DISPLAYCHANGE e precisa de uma resposta rápida.
        /// </summary>
        public static List<VideoOutput> Snapshot()
        {
            try
            {
                for (var attempt = 1; ; attempt++)
                {
                    var code = GetDisplayConfigBufferSizes(QdcAllPaths, out var pathCount, out var modeCount);
                    if (code != 0)
                    {
                        Log.Warn("Saídas de vídeo: GetDisplayConfigBufferSizes devolveu " + code + ".");
                        return new List<VideoOutput>();
                    }
                    if (pathCount == 0) return new List<VideoOutput>();

                    var paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
                    var modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
                    code = QueryDisplayConfig(QdcAllPaths, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
                    // Monitor plugado ou tirado entre as duas chamadas muda os tamanhos: mede e consulta de novo.
                    if (code == InsufficientBuffer && attempt < 3) continue;
                    if (code != 0)
                    {
                        Log.Warn("Saídas de vídeo: QueryDisplayConfig devolveu " + code + ".");
                        return new List<VideoOutput>();
                    }

                    var seen = new List<(long, uint, uint, bool, bool)>((int)pathCount);
                    for (var i = 0; i < pathCount; i++) // a consulta pode devolver menos caminhos que o medido
                    {
                        var target = paths[i].targetInfo;
                        var active = (paths[i].flags & PathActive) != 0 || (target.statusFlags & TargetInUse) != 0;
                        seen.Add((Flatten(target.adapterId), target.id, target.outputTechnology, active, target.targetAvailable != 0));
                    }
                    var outputs = Merge(seen);
                    foreach (var output in outputs)
                        output.Monitor = MonitorName(output.AdapterId, output.TargetId);
                    return outputs;
                }
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
            {
                // Windows (ou Wine) sem a família QueryDisplayConfig: a aba só fica sem a lista.
                Log.Warn("Saídas de vídeo: " + ex.Message.Trim());
                return new List<VideoOutput>();
            }
        }

        // ---------- partes puras, para a tela e os testes ----------

        /// <summary>
        /// A palavra da tela para cada DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY.
        /// Código que não conhecemos vira "outra": driver criativo não pode quebrar a lista.
        /// </summary>
        internal static string KindWord(uint outputTechnology) => outputTechnology switch
        {
            // INTERNAL; 0xFFFFFFFF cobre o -1 que alguns drivers devolvem para a tela embutida.
            0x80000000 or 0xFFFFFFFF => "interna (tela do notebook)",
            0 => "VGA",                        // HD15
            1 or 2 or 3 => "analógica antiga", // S-Video, vídeo composto, vídeo componente
            4 => "DVI",
            5 => "HDMI",
            6 or 8 => "interna (LVDS)",        // 6 = LVDS no wingdi.h; o 8 fica por via das dúvidas
            9 or 14 => "analógica antiga",     // dongles de TV analógica (14 = SDTVDONGLE no wingdi.h)
            10 => "DisplayPort",
            11 => "interna (eDP)",             // DISPLAYPORT_EMBEDDED
            12 => "UDI",
            15 => "Miracast (sem fio)",
            16 or 18 => "USB-C/dock",          // INDIRECT_WIRED; 18 = DisplayPort por USB4 (Windows 11)
            17 => "virtual",                   // INDIRECT_VIRTUAL
            _ => "outra",                      // inclui OTHER e o que a Microsoft inventar depois
        };

        /// <summary>
        /// Junta os caminhos do QDC_ALL_PATHS em uma saída por (adaptador, alvo): o mesmo alvo aparece
        /// em vários caminhos, e basta um deles ativo (ou disponível) para a saída valer como tal. Pura.
        /// </summary>
        internal static List<VideoOutput> Merge(IEnumerable<(long Adapter, uint Target, uint Tech, bool Active, bool Available)> paths)
        {
            var outputs = new List<VideoOutput>();
            var byTarget = new Dictionary<(long, uint), VideoOutput>();
            foreach (var path in paths)
            {
                if (!byTarget.TryGetValue((path.Adapter, path.Target), out var output))
                {
                    output = new VideoOutput { AdapterId = path.Adapter, TargetId = path.Target, Kind = KindWord(path.Tech) };
                    byTarget.Add((path.Adapter, path.Target), output);
                    outputs.Add(output);
                }
                output.Active |= path.Active;
                output.Available |= path.Available;
            }
            return outputs;
        }

        // ---------- conversa com o user32 ----------

        private static long Flatten(LUID id) => ((long)id.HighPart << 32) | id.LowPart;

        /// <summary>
        /// Nome do monitor vindo do EDID. Sem EDID o Windows inventa um genérico ("Monitor PnP") e aqui
        /// fica vazio. Alvo sem monitor falhar nesta consulta é o normal, por isso não gera aviso.
        /// </summary>
        private static string MonitorName(long adapterId, uint targetId)
        {
            var request = new DISPLAYCONFIG_TARGET_DEVICE_NAME
            {
                type = GetTargetName,
                size = (uint)Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>(),
                adapterId = new LUID { LowPart = (uint)adapterId, HighPart = (int)(adapterId >> 32) },
                id = targetId,
            };
            if (DisplayConfigGetDeviceInfo(ref request) != 0) return "";
            if ((request.flags & FriendlyNameFromEdid) == 0) return "";
            return (request.monitorFriendlyDeviceName ?? "").Trim();
        }

        // ---------- interop (só deste serviço) ----------
        // Campos públicos em structs internal, como no Native.cs: o nativo preenche, o compilador não reclama.

        [StructLayout(LayoutKind.Sequential)]
        internal struct LUID { public uint LowPart; public int HighPart; }

        [StructLayout(LayoutKind.Sequential)]
        internal struct DISPLAYCONFIG_PATH_SOURCE_INFO { public LUID adapterId; public uint id, modeInfoIdx, statusFlags; }

        [StructLayout(LayoutKind.Sequential)]
        internal struct DISPLAYCONFIG_PATH_TARGET_INFO
        {
            public LUID adapterId;
            public uint id, modeInfoIdx, outputTechnology, rotation, scaling,
                refreshRateNumerator, refreshRateDenominator, scanLineOrdering;
            public int targetAvailable; // BOOL
            public uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct DISPLAYCONFIG_PATH_INFO
        {
            public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo;
            public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo;
            public uint flags;
        }

        /// <summary>Só o cabeçalho interessa; os 6 ulong reservam a união de modos (48 bytes) sem declará-la.</summary>
        [StructLayout(LayoutKind.Sequential)]
        internal struct DISPLAYCONFIG_MODE_INFO
        {
            public uint infoType, id;
            public LUID adapterId;
            public ulong mode0, mode1, mode2, mode3, mode4, mode5;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct DISPLAYCONFIG_TARGET_DEVICE_NAME
        {
            public uint type, size; // o DISPLAYCONFIG_DEVICE_INFO_HEADER, achatado
            public LUID adapterId;
            public uint id;
            public uint flags;      // bit 0 = friendlyNameFromEdid
            public uint outputTechnology;
            public ushort edidManufactureId, edidProductCodeId;
            public uint connectorInstance;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string? monitorFriendlyDeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string? monitorDevicePath;
        }

        [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);
        [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [Out] DISPLAYCONFIG_PATH_INFO[] paths, ref uint modeCount, [Out] DISPLAYCONFIG_MODE_INFO[] modes, IntPtr currentTopology);
        [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_TARGET_DEVICE_NAME name);
    }
}
