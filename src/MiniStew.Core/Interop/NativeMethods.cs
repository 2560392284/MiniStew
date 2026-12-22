namespace MiniStew.Core.Interop;

using System.Runtime.InteropServices;
using System.Text;

/// <summary>
/// Win32 P/Invoke 声明的唯一集中地。
/// 约定：全工程（Core / Service / UI）不允许再出现零散的 DllImport，一律引用本类。
/// AOT 说明：仅使用静态 DllImport 绑定，不涉及反射、dynamic、委托封送，NativeAOT 兼容。
/// </summary>
internal static partial class NativeMethods
{
    // ---- 进程访问权限位 ----
    internal const uint ProcessTerminate = 0x0001;
    /// <summary>PROCESS_VM_READ：读取进程内存信息（GetModuleBaseName 必需）</summary>
    internal const uint ProcessVmRead = 0x0010;
    internal const uint ProcessSetQuota = 0x0100;
    internal const uint ProcessQueryInformation = 0x0400;
    internal const uint ProcessQueryLimitedInformation = 0x1000;

    // ---- 回收站操作标志 ----
    internal const uint RecycleBinNoConfirmation = 0x00000001;
    internal const uint RecycleBinNoProgressUi = 0x00000002;
    internal const uint RecycleBinNoSound = 0x00000004;

    /// <summary>SIZE_T 全 1，表示“使用系统默认值”</summary>
    internal static readonly IntPtr WorkingSetDefault = new(-1);

    #region 结构体

    [StructLayout(LayoutKind.Sequential)]
    internal struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ProcessMemoryCountersEx
    {
        public uint Size;
        public uint PageFaultCount;
        public nuint PeakWorkingSetSize;
        public nuint WorkingSetSize;
        public nuint QuotaPeakPagedPoolUsage;
        public nuint QuotaPagedPoolUsage;
        public nuint QuotaPeakNonPagedPoolUsage;
        public nuint QuotaNonPagedPoolUsage;
        public nuint PagefileUsage;
        public nuint PeakPagefileUsage;
        public nuint PrivateUsage;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ShQueryRbInfo
    {
        public int Size;
        public long SizeBytes;
        public long ItemCount;
    }

    #endregion

    #region kernel32.dll

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern IntPtr OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetProcessTimes(
        IntPtr process,
        out long creationTime,
        out long exitTime,
        out long kernelTime,
        out long userTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetSystemTimes(out long idleTime, out long kernelTime, out long userTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder exeName, ref uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetProcessWorkingSetSizeEx(
        IntPtr process,
        IntPtr minimumWorkingSetSize,
        IntPtr maximumWorkingSetSize,
        uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool TerminateProcess(IntPtr process, uint exitCode);

    #endregion

    #region psapi.dll

    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool EnumProcesses([Out] uint[] processIds, uint bytes, out uint bytesNeeded);

    [DllImport("psapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern uint GetModuleBaseName(IntPtr process, IntPtr module, StringBuilder baseName, uint size);

    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetProcessMemoryInfo(IntPtr process, out ProcessMemoryCountersEx counters, uint size);

    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool EmptyWorkingSet(IntPtr process);

    #endregion

    #region shell32.dll

    /// <summary>清空回收站；返回 HRESULT，0 表示成功</summary>
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    internal static extern int SHEmptyRecycleBin(IntPtr window, string? rootPath, uint flags);

    /// <summary>查询回收站占用；返回 HRESULT，0 表示成功</summary>
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    internal static extern int SHQueryRecycleBin(string? rootPath, ref ShQueryRbInfo info);

    #endregion
}
