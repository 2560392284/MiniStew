namespace MiniStew.Core.Services;

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using MiniStew.Core.Interop;
using MiniStew.Core.Logging;
using MiniStew.Core.Models;

/// <summary>
/// 进程管理服务 —— 枚举进程、判定受保护进程、结束进程。
/// 全部底层调用经 <see cref="NativeMethods"/>（psapi / kernel32），不使用 WMI。
/// </summary>
public sealed class ProcessManager
{
    /// <summary>受保护进程白名单（不含扩展名的进程名，忽略大小写）</summary>
    private static readonly HashSet<string> ProtectedProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "system", "system idle process", "idle", "registry", "memory compression",
        "smss", "csrss", "wininit", "winlogon", "services", "lsass", "lsaiso",
        "svchost", "fontdrvhost", "dwm", "explorer", "sihost", "ctfmon",
        "taskhostw", "runtimebroker", "shellexperiencehost", "startmenuexperiencehost",
        "searchhost", "searchapp", "textinputhost", "logonui", "userinit",
        "audiodg", "spoolsv", "wudfhost", "dllhost", "consent",
        "securityhealthservice", "securityhealthsystray", "msmpeng", "nissrv",
        "mpdefendercoreservice", "windowssecurityhealthservice", "wscsvc",
        "trustedinstaller", "tiworker", "wuauclt", "usoclient",
        "ministew", "ministew.service", "ministew.ui"
    };

    private readonly Dictionary<int, ulong> _previousCpuTicks = new();
    private DateTime _previousSampleUtc = DateTime.MinValue;

    /// <summary>当前进程号，自身永远不允许被结束</summary>
    private static int SelfProcessId => Environment.ProcessId;

    /// <summary>
    /// 按工作集倒序返回 Top-N 进程（含 CPU 占用估算与受保护标记）。
    /// </summary>
    /// <param name="topN">返回数量上限；&lt;=0 表示返回全部</param>
    public IReadOnlyList<ProcessMemoryInfo> Snapshot(int topN = 8)
    {
        var now = DateTime.UtcNow;
        var elapsedSeconds = _previousSampleUtc == DateTime.MinValue
            ? 0d
            : (now - _previousSampleUtc).TotalSeconds;

        var result = new List<ProcessMemoryInfo>(256);
        var currentTicks = new Dictionary<int, ulong>(256);

        foreach (var rawPid in EnumerateProcessIds())
        {
            if (rawPid == 0) continue;

            var pid = (int)rawPid;

            var handle = NativeMethods.OpenProcess(
                NativeMethods.ProcessQueryLimitedInformation | NativeMethods.ProcessVmRead, false, pid);
            if (handle == IntPtr.Zero) continue;

            try
            {
                var name = ReadProcessName(handle, pid);
                if (string.IsNullOrEmpty(name)) continue;

                long workingSet = 0;
                var counters = new NativeMethods.ProcessMemoryCountersEx
                {
                    Size = (uint)Marshal.SizeOf<NativeMethods.ProcessMemoryCountersEx>()
                };
                if (NativeMethods.GetProcessMemoryInfo(handle, out counters, counters.Size))
                {
                    workingSet = (long)counters.WorkingSetSize;
                }

                ulong totalCpuTicks = 0;
                if (NativeMethods.GetProcessTimes(handle, out _, out _, out var kernel, out var user))
                {
                    totalCpuTicks = unchecked((ulong)(kernel + user));
                }
                currentTicks[pid] = totalCpuTicks;

                var cpuPercent = 0d;
                if (elapsedSeconds > 0.2 &&
                    _previousCpuTicks.TryGetValue(pid, out var previousTicks) &&
                    totalCpuTicks >= previousTicks)
                {
                    var deltaSeconds = (totalCpuTicks - previousTicks) / 10_000_000d;
                    // 与 Windows 任务管理器口径一致：单进程最高可占满全部逻辑核心（100 × ProcessorCount %）
                    cpuPercent = Math.Round(deltaSeconds / elapsedSeconds * 100d, 1);
                    var maxPercent = 100d * Math.Max(1, Environment.ProcessorCount);
                    if (cpuPercent > maxPercent) cpuPercent = maxPercent;
                }

                var isProtected = IsProtectedProcessName(name) || pid == SelfProcessId;

                result.Add(new ProcessMemoryInfo(pid, name, ReadProcessPath(handle), workingSet, cpuPercent, isProtected));
            }
            catch (Exception ex)
            {
                FileLogger.Warn($"读取进程 {pid} 信息失败：{ex.Message}");
            }
            finally
            {
                NativeMethods.CloseHandle(handle);
            }
        }

        _previousCpuTicks.Clear();
        foreach (var pair in currentTicks) _previousCpuTicks[pair.Key] = pair.Value;
        _previousSampleUtc = now;

        result.Sort((a, b) => b.WorkingSetBytes.CompareTo(a.WorkingSetBytes));
        if (topN > 0 && result.Count > topN) return result.GetRange(0, topN);
        return result;
    }

    /// <summary>按工作集倒序返回前 N 个非受保护进程（一键加速的候选）</summary>
    public IReadOnlyList<ProcessMemoryInfo> SnapshotCandidates(int topN = 8)
    {
        var candidates = new List<ProcessMemoryInfo>();
        foreach (var process in Snapshot(0))
        {
            if (process.IsProtected) continue;
            candidates.Add(process);
            if (topN > 0 && candidates.Count >= topN) break;
        }
        return candidates;
    }

    /// <summary>进程名是否属于受保护的系统关键进程</summary>
    public static bool IsProtectedProcessName(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return false;

        var name = processName.Trim();
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^4];
        }
        return ProtectedProcessNames.Contains(name);
    }

    /// <summary>结束进程；受保护进程与自身进程一律拒绝并返回原因</summary>
    public ProcessTerminationResult Terminate(int processId, string? processName = null)
    {
        var name = processName ?? string.Empty;

        if (processId <= 4)
        {
            return new ProcessTerminationResult(processId, name, false, "系统进程（PID ≤ 4）受保护，禁止结束");
        }

        if (processId == SelfProcessId)
        {
            return new ProcessTerminationResult(processId, name, false, "MiniStew 自身进程受保护，禁止结束");
        }

        var handle = NativeMethods.OpenProcess(
            NativeMethods.ProcessTerminate | NativeMethods.ProcessQueryLimitedInformation, false, processId);

        if (handle == IntPtr.Zero)
        {
            var error = Marshal.GetLastWin32Error();
            return new ProcessTerminationResult(processId, name, false,
                $"无法打开进程（可能权限不足或进程已退出），Win32 错误 {error}");
        }

        try
        {
            if (string.IsNullOrEmpty(name))
            {
                name = ReadProcessName(handle, processId);
            }

            if (IsProtectedProcessName(name))
            {
                return new ProcessTerminationResult(processId, name, false, "系统关键进程受保护，禁止结束");
            }

            if (!NativeMethods.TerminateProcess(handle, 1))
            {
                var error = Marshal.GetLastWin32Error();
                FileLogger.Warn($"结束进程 {name}({processId}) 失败：Win32 错误 {error}");
                return new ProcessTerminationResult(processId, name, false, $"结束失败，Win32 错误 {error}");
            }

            FileLogger.Info($"已结束进程 {name}({processId})");
            return new ProcessTerminationResult(processId, name, true, "已结束");
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    #region 内部工具

    private static uint[] EnumerateProcessIds()
    {
        var buffer = new uint[2048];
        while (true)
        {
            if (!NativeMethods.EnumProcesses(buffer, (uint)(buffer.Length * sizeof(uint)), out var bytesNeeded))
            {
                return [];
            }

            var used = (int)(bytesNeeded / sizeof(uint));
            if (used < buffer.Length)
            {
                var precise = new uint[used];
                Array.Copy(buffer, precise, used);
                return precise;
            }

            buffer = new uint[buffer.Length * 2];
        }
    }

    private static string ReadProcessName(IntPtr handle, int processId)
    {
        var builder = new StringBuilder(512);
        var length = NativeMethods.GetModuleBaseName(handle, IntPtr.Zero, builder, (uint)builder.Capacity);
        if (length > 0)
        {
            return builder.ToString();
        }

        // 部分受保护 / WOW64 进程无法取模块名，退化为可执行文件名
        var path = ReadProcessPath(handle);
        if (path.Length > 0)
        {
            var fileName = Path.GetFileName(path);
            if (!string.IsNullOrEmpty(fileName))
            {
                return fileName;
            }
        }

        return processId switch
        {
            0 => "Idle",
            4 => "System",
            _ => string.Empty
        };
    }

    private static string ReadProcessPath(IntPtr handle)
    {
        var builder = new StringBuilder(1024);
        uint size = (uint)builder.Capacity;
        if (NativeMethods.QueryFullProcessImageName(handle, 0, builder, ref size) && size > 0)
        {
            return builder.ToString();
        }
        return string.Empty;
    }

    #endregion
}
