namespace MiniStew.Service;

using MiniStew.Core.Models;
using MiniStew.Core.Services;

/// <summary>
/// 进程信息读取 —— 已统一收敛到 Core 的 <see cref="ProcessManager"/>（Win32 调用集中在
/// MiniStew.Core.Interop.NativeMethods）。本类仅保留 Service 层的兼容适配入口，
/// 自身不再声明任何 P/Invoke，避免 Win32 调用散落。
/// </summary>
internal static class DirectProcessInfoReader
{
    private static readonly ProcessManager Manager = new();

    /// <summary>按工作集降序返回前 N 个进程（不含路径与 CPU 估算，供轻量场景使用）</summary>
    public static IReadOnlyList<ProcessInfo> ReadWorkingSetTop(int topN)
    {
        var snapshot = Manager.Snapshot(topN);
        var result = new List<ProcessInfo>(snapshot.Count);

        foreach (var process in snapshot)
        {
            result.Add(new ProcessInfo(
                process.Id,
                process.Name,
                process.FilePath,
                process.CpuPercent,
                process.WorkingSetBytes,
                false));
        }

        return result;
    }

    /// <summary>返回全部进程的受保护标记与工作集信息（含系统关键进程标识）</summary>
    public static IReadOnlyList<ProcessMemoryInfo> ReadSnapshot(int topN = 0) => Manager.Snapshot(topN);
}
