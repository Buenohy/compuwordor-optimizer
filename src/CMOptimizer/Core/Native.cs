using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace CMOptimizer.Core
{
    /// <summary>Funções do Windows usadas pelo app.</summary>
    internal static class Native
    {
        // ---------- memória ----------

        [StructLayout(LayoutKind.Sequential)]
        internal struct MEMORYSTATUSEX
        {
            public uint dwLength, dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct PERFORMANCE_INFORMATION
        {
            public uint cb;
            public UIntPtr CommitTotal, CommitLimit, CommitPeak, PhysicalTotal, PhysicalAvailable, SystemCache,
                KernelTotal, KernelPaged, KernelNonpaged, PageSize;
            public uint HandleCount, ProcessCount, ThreadCount;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);

        [DllImport("psapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetPerformanceInfo(ref PERFORMANCE_INFORMATION info, uint size);

        [DllImport("psapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool EmptyWorkingSet(IntPtr process);

        // ---------- processos ----------

        internal const uint PROCESS_TERMINATE = 0x0001, PROCESS_SET_QUOTA = 0x0100, PROCESS_SET_INFORMATION = 0x0200,
            PROCESS_QUERY_INFORMATION = 0x0400, PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int pid);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref uint size);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool IsProcessCritical(IntPtr process, [MarshalAs(UnmanagedType.Bool)] out bool critical);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool TerminateProcess(IntPtr process, uint exitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetPriorityClass(IntPtr process, uint priorityClass);

        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern uint GetPriorityClass(IntPtr process);

        /// <summary>Disco, memória e processador com prioridade de segundo plano para esta linha de execução.</summary>
        internal const int THREAD_MODE_BACKGROUND_BEGIN = 0x10000, THREAD_MODE_BACKGROUND_END = 0x20000;

        [DllImport("kernel32.dll")] internal static extern IntPtr GetCurrentThread();

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetThreadPriority(IntPtr thread, int priority);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

        /// <summary>2, 3 e 4: tela cheia, jogo ou apresentação.</summary>
        [DllImport("shell32.dll")] internal static extern int SHQueryUserNotificationState(out int state);

        [StructLayout(LayoutKind.Sequential)]
        internal struct PROCESS_POWER_THROTTLING_STATE { public uint Version, ControlMask, StateMask; }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetProcessInformation(IntPtr process, int infoClass, ref PROCESS_POWER_THROTTLING_STATE info, uint size);

        [DllImport("ntdll.dll")]
        internal static extern int NtQuerySystemInformation(int infoClass, IntPtr buffer, int length, out int returned);

        [DllImport("ntdll.dll")]
        internal static extern int NtSetSystemInformation(int infoClass, ref int info, int length);

        [StructLayout(LayoutKind.Sequential)]
        internal struct UNICODE_STRING { public ushort Length, MaximumLength; public IntPtr Buffer; }

        [StructLayout(LayoutKind.Sequential)]
        internal struct SYSTEM_PROCESS_INFORMATION
        {
            public uint NextEntryOffset, NumberOfThreads;
            public long WorkingSetPrivateSize;
            public uint HardFaultCount, NumberOfThreadsHighWatermark;
            public ulong CycleTime;
            public long CreateTime, UserTime, KernelTime;
            public UNICODE_STRING ImageName;
            public int BasePriority;
            public IntPtr UniqueProcessId, InheritedFromUniqueProcessId;
            public uint HandleCount, SessionId;
            public UIntPtr UniqueProcessKey, PeakVirtualSize, VirtualSize;
            public uint PageFaultCount;
            public UIntPtr PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage,
                QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage, PrivatePageCount;
        }

        // ---------- janelas ----------

        internal delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr param);

        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool EnumWindows(EnumWindowsProc proc, IntPtr param);
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc proc, IntPtr param);
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] internal static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
        [DllImport("user32.dll")] internal static extern int GetWindowTextLength(IntPtr hwnd);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] internal static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] internal static extern int SetWindowLong(IntPtr hwnd, int index, int value);
        [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern IntPtr FindWindow(string? cls, string? title);
        [DllImport("dwmapi.dll")] internal static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
        [DllImport("dwmapi.dll")] internal static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        internal const uint WM_CLOSE = 0x0010, WM_SETTINGCHANGE = 0x001A;
        internal static readonly IntPtr HWND_BROADCAST = new(0xFFFF);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr w, string? l, uint flags, uint timeout, out IntPtr result);

        /// <summary>Avisa as janelas abertas que uma configuração mudou.</summary>
        internal static void BroadcastSetting(string area)
        {
            try { SendMessageTimeout(HWND_BROADCAST, WM_SETTINGCHANGE, IntPtr.Zero, area, 0x0002, 800, out _); }
            catch (Exception ex) { Log.Warn("BroadcastSetting: " + ex.Message); }
        }

        // ---------- parâmetros do sistema ----------

        internal const uint SPIF_UPDATEINIFILE = 1, SPIF_SENDCHANGE = 2;
        internal const uint SPI_SETMOUSE = 0x0004, SPI_SETANIMATION = 0x0049, SPI_GETCLIENTAREAANIMATION = 0x1042,
            SPI_SETCLIENTAREAANIMATION = 0x1043, SPI_GETSTICKYKEYS = 0x003A, SPI_SETSTICKYKEYS = 0x003B;

        [StructLayout(LayoutKind.Sequential)] internal struct ANIMATIONINFO { public uint cbSize; public int iMinAnimate; }
        [StructLayout(LayoutKind.Sequential)] internal struct STICKYKEYS { public uint cbSize, dwFlags; }

        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SystemParametersInfo(uint action, uint param, IntPtr pv, uint winini);

        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SystemParametersInfo(uint action, uint param, int[] pv, uint winini);

        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SystemParametersInfo(uint action, uint param, ref int pv, uint winini);

        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SystemParametersInfo(uint action, uint param, ref ANIMATIONINFO pv, uint winini);

        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SystemParametersInfo(uint action, uint param, ref STICKYKEYS pv, uint winini);

        // ---------- arquivos ----------

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct WIN32_FIND_DATA
        {
            public uint dwFileAttributes;
            public uint ftCreationLow, ftCreationHigh, ftAccessLow, ftAccessHigh, ftWriteLow, ftWriteHigh;
            public uint nFileSizeHigh, nFileSizeLow, dwReserved0, dwReserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string cFileName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string cAlternate;
        }

        internal static readonly IntPtr INVALID_HANDLE = new(-1);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "FindFirstFileExW")]
        internal static extern IntPtr FindFirstFileEx(string name, int infoLevel, out WIN32_FIND_DATA data, int searchOp, IntPtr filter, int flags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "FindNextFileW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool FindNextFile(IntPtr handle, out WIN32_FIND_DATA data);

        [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool FindClose(IntPtr handle);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
        internal static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "DeleteFileW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool DeleteFile(string path);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "RemoveDirectoryW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool RemoveDirectory(string path);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetFileAttributesW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetFileAttributes(string path, uint attributes);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetFileAttributesW")]
        internal static extern uint GetFileAttributes(string path);

        [StructLayout(LayoutKind.Sequential)]
        internal struct BY_HANDLE_FILE_INFORMATION
        {
            public uint dwFileAttributes, c1, c2, a1, a2, w1, w2, dwVolumeSerialNumber, nFileSizeHigh, nFileSizeLow, nNumberOfLinks, nFileIndexHigh, nFileIndexLow;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle handle, out BY_HANDLE_FILE_INFORMATION info);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public uint wFunc;
            [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
            [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
            public ushort fFlags;
            [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
        }

        /// <summary>No Windows de 32 bits, as estruturas do shell não têm espaço entre os campos.</summary>
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
        internal struct SHFILEOPSTRUCT32
        {
            public IntPtr hwnd;
            public uint wFunc;
            [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
            [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
            public ushort fFlags;
            [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
        private static extern int SHFileOperation64(ref SHFILEOPSTRUCT op);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
        private static extern int SHFileOperation32(ref SHFILEOPSTRUCT32 op);

        internal static int SHFileOperation(ref SHFILEOPSTRUCT op)
        {
            if (IntPtr.Size == 8) return SHFileOperation64(ref op);
            var o = new SHFILEOPSTRUCT32 { hwnd = op.hwnd, wFunc = op.wFunc, pFrom = op.pFrom, pTo = op.pTo, fFlags = op.fFlags, lpszProgressTitle = op.lpszProgressTitle };
            var r = SHFileOperation32(ref o);
            op.fAnyOperationsAborted = o.fAnyOperationsAborted;
            return r;
        }

        [StructLayout(LayoutKind.Sequential)] private struct SHQUERYRBINFO { public uint cbSize; public long i64Size, i64NumItems; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] private struct SHQUERYRBINFO32 { public uint cbSize; public long i64Size, i64NumItems; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHQueryRecycleBinW")] private static extern int SHQueryRecycleBin64(string? root, ref SHQUERYRBINFO info);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHQueryRecycleBinW")] private static extern int SHQueryRecycleBin32(string? root, ref SHQUERYRBINFO32 info);

        /// <summary>Tamanho e quantidade de itens da Lixeira; nulo se o Windows não responder.</summary>
        internal static (long Bytes, long Items)? RecycleBinInfo()
        {
            if (IntPtr.Size == 8)
            {
                var i = new SHQUERYRBINFO { cbSize = (uint)Marshal.SizeOf(typeof(SHQUERYRBINFO)) };
                return SHQueryRecycleBin64(null, ref i) == 0 ? (i.i64Size, i.i64NumItems) : null;
            }
            var j = new SHQUERYRBINFO32 { cbSize = (uint)Marshal.SizeOf(typeof(SHQUERYRBINFO32)) };
            return SHQueryRecycleBin32(null, ref j) == 0 ? (j.i64Size, j.i64NumItems) : null;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHEmptyRecycleBinW")]
        internal static extern int SHEmptyRecycleBin(IntPtr hwnd, string? root, uint flags);

        [DllImport("shell32.dll")]
        internal static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

        [DllImport("shell32.dll")]
        internal static extern void SHChangeNotify(int eventId, uint flags, IntPtr a, IntPtr b);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        internal static extern int SHOpenFolderAndSelectItems(IntPtr folder, uint count, IntPtr items, uint flags);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        internal static extern int SHParseDisplayName(string name, IntPtr ctx, out IntPtr pidl, uint sfgaoIn, out uint sfgaoOut);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct SHFILEINFO
        {
            public IntPtr hIcon; public int iIcon; public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHGetFileInfoW")]
        internal static extern IntPtr SHGetFileInfo(string path, uint attributes, ref SHFILEINFO info, uint size, uint flags);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "ExtractIconExW")]
        internal static extern uint ExtractIconEx(string file, int index, IntPtr[]? large, IntPtr[]? small, uint count);

        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool DestroyIcon(IntPtr icon);

        // ---------- shell ----------

        [DllImport("dnsapi.dll", CharSet = CharSet.Unicode, EntryPoint = "DnsQuery_W")]
        internal static extern int DnsQuery(string name, ushort type, uint options, IntPtr extra, out IntPtr results, IntPtr reserved);

        [DllImport("dnsapi.dll")] internal static extern void DnsFree(IntPtr data, int kind);

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, EntryPoint = "AssocQueryStringW")]
        internal static extern int AssocQueryString(uint flags, uint str, string assoc, string? extra, StringBuilder? output, ref uint size);

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        internal static extern int SHLoadIndirectString(string source, StringBuilder output, uint size, IntPtr reserved);

        [StructLayout(LayoutKind.Sequential)] internal struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        internal struct APPBARDATA { public uint cbSize; public IntPtr hWnd; public uint uCallbackMessage, uEdge; public RECT rc; public IntPtr lParam; }

        [DllImport("shell32.dll")] internal static extern UIntPtr SHAppBarMessage(uint msg, ref APPBARDATA data);

        // ---------- energia ----------

        [DllImport("powrprof.dll")] internal static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);
        [DllImport("powrprof.dll")] internal static extern uint PowerSetActiveScheme(IntPtr root, ref Guid scheme);
        [DllImport("powrprof.dll")] internal static extern uint PowerEnumerate(IntPtr root, IntPtr scheme, IntPtr sub, uint access, uint index, ref Guid buffer, ref uint size);
        [DllImport("powrprof.dll", CharSet = CharSet.Unicode)] internal static extern uint PowerReadFriendlyName(IntPtr root, ref Guid scheme, IntPtr sub, IntPtr setting, StringBuilder? buffer, ref uint size);
        [DllImport("powrprof.dll")] internal static extern uint PowerReadACValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid setting, out uint value);
        [DllImport("powrprof.dll")] internal static extern uint PowerWriteACValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid setting, uint value);
        [DllImport("kernel32.dll")] internal static extern IntPtr LocalFree(IntPtr mem);

        // ---------- relógio interno ----------

        [DllImport("kernel32.dll")] internal static extern ulong GetTickCount64();
        [DllImport("ntdll.dll")] internal static extern int NtQueryTimerResolution(out uint slowest, out uint fastest, out uint now);
        [DllImport("ntdll.dll")] internal static extern int NtSetTimerResolution(uint wanted, [MarshalAs(UnmanagedType.U1)] bool set, out uint now);

        // ---------- posição, janela da frente e atalho global ----------

        internal const uint SWP_NOSIZE = 1, SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10;
        [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

        internal delegate void WinEventProc(IntPtr hook, uint what, IntPtr hwnd, int obj, int child, uint thread, uint time);
        [DllImport("user32.dll")] internal static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint thread, uint flags);
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool UnhookWinEvent(IntPtr hook);

        internal const int WM_HOTKEY = 0x0312;
        [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool UnregisterHotKey(IntPtr hwnd, int id);

        // ---------- monitores e firmware ----------

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
            public uint StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public ushort dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public uint dmFields;
            public int dmPositionX, dmPositionY;
            public uint dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public ushort dmLogPixels;
            public uint dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency, dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "EnumDisplayDevicesW")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool EnumDisplayDevices(string? device, uint index, ref DISPLAY_DEVICE info, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "EnumDisplaySettingsW")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool EnumDisplaySettings(string? device, int mode, ref DEVMODE info);
        /// <summary>1: BIOS antiga; 2: UEFI. Existe do Windows 8 em diante.</summary>
        [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool GetFirmwareType(out int type);
        /// <summary>Copia uma tabela do firmware (ex.: ACPI MSDM, onde fica a chave OEM); devolve o tamanho, 0 quando ela não existe.</summary>
        [DllImport("kernel32.dll", SetLastError = true)] internal static extern uint GetSystemFirmwareTable(uint provider, uint table, byte[]? buffer, uint size);
        /// <summary>Espaço livre e total de um caminho, inclusive UNC (\\fs\...), que o DriveInfo não aceita.</summary>
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetDiskFreeSpaceExW")] [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetDiskFreeSpaceEx(string path, out ulong freeForCaller, out ulong total, out ulong free);

        // ---------- assinatura Authenticode (confere o disk2vhd baixado) ----------

        [DllImport("wintrust.dll", CharSet = CharSet.Unicode)] private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref WINTRUST_DATA data);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WINTRUST_FILE_INFO { public uint cbStruct; public string pcwszFilePath; public IntPtr hFile; public IntPtr pgKnownSubject; }

        [StructLayout(LayoutKind.Sequential)]
        private struct WINTRUST_DATA
        {
            public uint cbStruct; public IntPtr pPolicyCallbackData; public IntPtr pSIPClientData;
            public uint dwUIChoice; public uint fdwRevocationChecks; public uint dwUnionChoice;
            public IntPtr pFile; public uint dwStateAction; public IntPtr hWVTStateData;
            public IntPtr pwszURLReference; public uint dwProvFlags; public uint dwUIContext;
        }

        /// <summary>A assinatura Authenticode do arquivo é válida e confiável (WinVerifyTrust devolveu 0).</summary>
        internal static bool TrustedSignature(string file)
        {
            var action = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
            var info = new WINTRUST_FILE_INFO { cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(), pcwszFilePath = file };
            var buffer = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
            try
            {
                Marshal.StructureToPtr(info, buffer, false);
                var data = new WINTRUST_DATA
                {
                    cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                    dwUIChoice = 2,            // WTD_UI_NONE
                    fdwRevocationChecks = 0,   // sem olhar revogação: a bancada pode estar sem internet na hora
                    dwUnionChoice = 1,         // WTD_CHOICE_FILE
                    pFile = buffer
                };
                return WinVerifyTrust(IntPtr.Zero, ref action, ref data) == 0;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        // ---------- rede ----------

        [DllImport("iphlpapi.dll", SetLastError = true)]
        internal static extern uint GetExtendedTcpTable(IntPtr table, ref int size, [MarshalAs(UnmanagedType.Bool)] bool order, int family, int cls, uint reserved);

        // ---------- pacotes .cab ----------

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate uint CabinetNotice(IntPtr context, uint what, IntPtr first, IntPtr second);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupIterateCabinetW", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetupIterateCabinet(string cabinet, uint reserved, CabinetNotice notice, IntPtr context);

        // ---------- dispositivos ----------

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_ID_List_SizeW")] internal static extern int CM_Get_Device_ID_List_Size(out uint length, string? filter, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_ID_ListW")] internal static extern int CM_Get_Device_ID_List(string? filter, [Out] char[] buffer, uint length, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Locate_DevNodeW")] internal static extern int CM_Locate_DevNode(out uint node, string? id, uint flags);
        [DllImport("cfgmgr32.dll")] internal static extern int CM_Get_DevNode_Status(out uint status, out uint problem, uint node, uint flags);
        [DllImport("cfgmgr32.dll")] internal static extern int CM_Get_Parent(out uint parent, uint node, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_IDW")] internal static extern int CM_Get_Device_ID(uint node, StringBuilder id, uint length, uint flags);
        [DllImport("cfgmgr32.dll")] internal static extern int CM_Reenumerate_DevNode(uint node, uint flags);

        // ---------- remoção de drivers ----------

        [StructLayout(LayoutKind.Sequential)] internal struct SP_DEVINFO_DATA { public uint cbSize; public Guid ClassGuid; public uint DevInst; public IntPtr Reserved; }

        [DllImport("setupapi.dll", SetLastError = true)] internal static extern IntPtr SetupDiCreateDeviceInfoList(IntPtr cls, IntPtr hwnd);
        [DllImport("setupapi.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupDiOpenDeviceInfoW", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetupDiOpenDeviceInfo(IntPtr set, string id, IntPtr hwnd, uint flags, ref SP_DEVINFO_DATA data);
        [DllImport("newdev.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool DiUninstallDevice(IntPtr hwnd, IntPtr set, ref SP_DEVINFO_DATA data, uint flags, [MarshalAs(UnmanagedType.Bool)] out bool reboot);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupUninstallOEMInfW", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetupUninstallOEMInf(string inf, uint flags, IntPtr reserved);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupGetInfDriverStoreLocationW", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetupGetInfDriverStoreLocation(string inf, IntPtr platform, string? locale, StringBuilder path, uint size, out uint needed);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle device, uint code, byte[]? input, int inputSize, [Out] byte[]? output, int outputSize, out int returned, IntPtr overlapped);

        // ---------- placas de vídeo ----------

        [StructLayout(LayoutKind.Sequential)] internal struct D3DKMT_ADAPTERINFO { public uint Adapter; public LUID Luid; public uint Sources; public int Precise; }
        [StructLayout(LayoutKind.Sequential)] internal struct D3DKMT_ENUMADAPTERS2 { public uint Count; public IntPtr Adapters; }
        [StructLayout(LayoutKind.Sequential)] internal struct D3DKMT_QUERYADAPTERINFO { public uint Adapter; public int Type; public IntPtr Data; public uint Size; }
        [StructLayout(LayoutKind.Sequential)] internal struct D3DKMT_CLOSEADAPTER { public uint Adapter; }

        [DllImport("gdi32.dll")] internal static extern int D3DKMTEnumAdapters2(ref D3DKMT_ENUMADAPTERS2 list);
        [DllImport("gdi32.dll")] internal static extern int D3DKMTQueryAdapterInfo(ref D3DKMT_QUERYADAPTERINFO query);
        [DllImport("gdi32.dll")] internal static extern int D3DKMTCloseAdapter(ref D3DKMT_CLOSEADAPTER adapter);

        // ---------- privilégios ----------

        [StructLayout(LayoutKind.Sequential)] internal struct LUID { public uint Low; public int High; }
        [StructLayout(LayoutKind.Sequential)] internal struct TOKEN_PRIVILEGES { public uint Count; public LUID Luid; public uint Attributes; }

        [DllImport("advapi32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool LookupPrivilegeValue(string? system, string name, out LUID luid);
        [DllImport("advapi32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool AdjustTokenPrivileges(IntPtr token, [MarshalAs(UnmanagedType.Bool)] bool disableAll, ref TOKEN_PRIVILEGES state, int length, IntPtr previous, IntPtr returned);
        [DllImport("kernel32.dll")] internal static extern IntPtr GetCurrentProcess();

        internal static bool EnablePrivilege(string name)
        {
            if (!OpenProcessToken(GetCurrentProcess(), 0x0020 | 0x0008, out var token)) return false;
            try
            {
                if (!LookupPrivilegeValue(null, name, out var luid)) return false;
                var tp = new TOKEN_PRIVILEGES { Count = 1, Luid = luid, Attributes = 2 };
                return AdjustTokenPrivileges(token, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero) && Marshal.GetLastWin32Error() == 0;
            }
            finally { CloseHandle(token); }
        }

        internal static string? KnownFolder(Guid id)
        {
            var p = IntPtr.Zero;
            try { return SHGetKnownFolderPath(id, 0x4000 /* não verifica se existe */, IntPtr.Zero, out p) == 0 ? Marshal.PtrToStringUni(p) : null; }
            catch (Exception ex) { Log.Warn("KnownFolder: " + ex.Message); return null; }
            finally { if (p != IntPtr.Zero) Marshal.FreeCoTaskMem(p); }
        }

        internal static readonly Guid DownloadsFolder = new("374DE290-123F-4565-9164-39C4925E467B");
        internal static readonly Guid ScreenshotsFolder = new("B7BEDE81-DF94-4682-A7D8-57A52620B86F");

        // ---------- compartilhamentos de rede ----------

        /// <summary>O PC já tem conexão com esse servidor usando outra conta: o Windows só aceita uma por vez.</summary>
        internal const int ERROR_SESSION_CREDENTIAL_CONFLICT = 1219;
        internal const int ERROR_LOGON_FAILURE = 1326, ERROR_NET_ACCESS_DENIED = 5, ERROR_BAD_NETPATH = 53,
            ERROR_BAD_NET_NAME = 67, ERROR_NO_NETWORK = 1222, ERROR_NOT_CONNECTED = 2250;

        internal const uint RESOURCETYPE_DISK = 1;
        /// <summary>Conexão que o Windows não guarda nem refaz ao entrar de novo: some ao desconectar.</summary>
        internal const uint CONNECT_TEMPORARY = 4;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct NETRESOURCE
        {
            public uint dwScope, dwType, dwDisplayType, dwUsage;
            public string? lpLocalName;
            public string lpRemoteName;
            public string? lpComment, lpProvider;
        }

        [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
        internal static extern int WNetAddConnection2(ref NETRESOURCE resource, string? password, string? user, uint flags);

        [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
        internal static extern int WNetCancelConnection2(string name, uint flags, [MarshalAs(UnmanagedType.Bool)] bool force);
    }
}
