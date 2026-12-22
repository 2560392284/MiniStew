namespace MiniStew.Core.Services;

using System.Runtime.InteropServices;
using MiniStew.Core.Interop;
using MiniStew.Core.Logging;
using MiniStew.Core.Models;

/// <summary>
/// 内存优化服务 —— 通过 EmptyWorkingSet / SetProcessWorkingSetSizeEx 裁剪进程工作集。
/// 约束：直接 P/Invoke 调 Win32，不使用 WMI，不使用反射。
/// </summary>
public sealed class MemoryOptimizer
{
    private readonly ProcessManager _processManager;

    public MemoryOptimizer(ProcessManager? processManager = null)
    {
        _processManager = processManager ?? new ProcessManager();
    }

    /// <summary>对指定进程执行工作集裁剪，返回该进程实际释放的字节数</summary>
    public long TrimProcess(int processId)
    {
        if (processId <= 0) return 0;

        var handle = NativeMethods.OpenProcess(
            NativeMethods.ProcessQueryLimitedInformation | NativeMethods.ProcessSetQuota, false, processId);
        if (handle == IntPtr.Zero) return 0;

        try
        {
            var before = ReadWorkingSet(handle);
            if (before <= 0) return 0;

            var trimmed = NativeMethods.EmptyWorkingSet(handle);
            if (!trimmed)
            {
                // 回退方案：显式把最小/最大工作集设为系统默认（等效清空备用列表）
                trimmed = NativeMethods.SetProcessWorkingSetSizeEx(
                    handle,
                    NativeMethods.WorkingSetDefault,
                    NativeMethods.WorkingSetDefault,
                    0);
            }

            if (!trimmed)
            {
                var error = Marshal.GetLastWin32Error();
                FileLogger.Warn($"进程 {processId} 工作集裁剪失败：Win32 错误 {error}");
                return 0;
            }

            var after = ReadWorkingSet(handle);
            var released = before - after;
            return released > 0 ? released : 0;
        }
        catch (Exception ex)
        {
            FileLogger.Warn($"进程 {processId} 工作集裁剪异常：{ex.Message}");
            return 0;
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    /// <summary>
    /// 对所有非关键进程执行工作集裁剪。
    /// </summary>
    /// <param name="excludedProcessIds">额外排除的进程（例如刚刚被结束的进程）</param>
    public MemoryTrimResult TrimAllNonCritical(IReadOnlyCollection<int>? excludedProcessIds = null)
    {
        var excluded = excludedProcessIds is null
            ? new HashSet<int>()
            : new HashSet<int>(excludedProcessIds);

        var trimmedCount = 0;
        long releasedBytes = 0;

        foreach (var process in _processManager.Snapshot(0))
        {
            if (process.IsProtected) continue;
            if (excluded.Contains(process.Id)) continue;
            if (process.WorkingSetBytes < 8L * 1024 * 1024) continue; // 小于 8MB 的进程收益极低，跳过以降低开销

            var released = TrimProcess(process.Id);
            if (released <= 0) continue;

            trimmedCount++;
            releasedBytes += released;
        }

        FileLogger.Info($"工作集裁剪完成：{trimmedCount} 个进程，释放 {releasedBytes / 1024 / 1024} MB");
        return new MemoryTrimResult(trimmedCount, releasedBytes);
    }

    private static long ReadWorkingSet(IntPtr handle)
    {
        var counters = new NativeMethods.ProcessMemoryCountersEx
        {
            Size = (uint)Marshal.SizeOf<NativeMethods.ProcessMemoryCountersEx>()
        };
        return NativeMethods.GetProcessMemoryInfo(handle, out counters, counters.Size)
            ? (long)counters.WorkingSetSize
            : 0;
    }
}
