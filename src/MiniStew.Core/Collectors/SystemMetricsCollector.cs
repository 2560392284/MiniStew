namespace MiniStew.Core.Collectors;

using MiniStew.Core.Interop;
using MiniStew.Core.Logging;
using MiniStew.Core.Models;
using MiniStew.Core.Services;

/// <summary>
/// 真实系统指标采集器 —— CPU / 内存 / 磁盘 / Top 进程。
/// CPU 使用率通过两次 GetSystemTimes 差分计算，内存通过 GlobalMemoryStatusEx，
/// 全部 Win32 调用收敛在 <see cref="NativeMethods"/>。
/// </summary>
public sealed class SystemMetricsCollector : CollectorBase
{
    private readonly ProcessManager _processManager;
    private readonly HealthChecker _healthChecker = new();

    private long _previousIdle;
    private long _previousKernel;
    private long _previousUser;
    private bool _hasPreviousCpuSample;

    public SystemMetricsCollector(ProcessManager? processManager = null)
    {
        _processManager = processManager ?? new ProcessManager();
    }

    /// <inheritdoc />
    public Task<SystemSnapshot> CollectAsync(int topN = 8, CancellationToken cancellationToken = default)
        => Task.Run(() => Collect(topN), cancellationToken);

    /// <summary>同步采集一次快照（UI 定时器可直接调用）</summary>
    public SystemSnapshot Collect(int topN = 8)
    {
        ThrowIfDisposed();

        var memory = ReadMemory();
        var disks = ReadDisks();
        var cpuPercent = ReadCpuPercent();

        var processes = _processManager.Snapshot(0);

        var topMemory = new List<ProcessInfo>(topN);
        var topCpu = new List<ProcessInfo>(topN);
        foreach (var process in processes)
        {
            if (topMemory.Count < topN)
            {
                topMemory.Add(ToProcessInfo(process));
            }
            else
            {
                break;
            }
        }

        var cpuSorted = new List<ProcessMemoryInfo>(processes);
        cpuSorted.Sort((left, right) => right.CpuPercent.CompareTo(left.CpuPercent));
        for (var index = 0; index < cpuSorted.Count && index < topN; index++)
        {
            topCpu.Add(ToProcessInfo(cpuSorted[index]));
        }

        var status = _healthChecker.Determine(memory, disks);
        return new SystemSnapshot(
            DateTime.Now,
            status,
            Math.Round(cpuPercent, 1),
            topCpu,
            topMemory,
            memory,
            disks);
    }

    private static ProcessInfo ToProcessInfo(ProcessMemoryInfo process)
        => new(process.Id, process.Name, process.FilePath, process.CpuPercent, process.WorkingSetBytes, false);

    /// <summary>系统整体 CPU 使用率（%）；首次调用返回 0 并记录基准值</summary>
    private double ReadCpuPercent()
    {
        if (!NativeMethods.GetSystemTimes(out var idle, out var kernel, out var user))
        {
            return 0d;
        }

        if (!_hasPreviousCpuSample)
        {
            _previousIdle = idle;
            _previousKernel = kernel;
            _previousUser = user;
            _hasPreviousCpuSample = true;
            return 0d;
        }

        var idleDelta = idle - _previousIdle;
        var kernelDelta = kernel - _previousKernel;
        var userDelta = user - _previousUser;

        _previousIdle = idle;
        _previousKernel = kernel;
        _previousUser = user;

        // kernel 时间已包含 idle 时间，故总时间为 kernel + user
        var totalDelta = kernelDelta + userDelta;
        if (totalDelta <= 0) return 0d;

        var busy = totalDelta - idleDelta;
        var percent = busy * 100d / totalDelta;
        if (percent < 0) percent = 0;
        if (percent > 100) percent = 100;
        return percent;
    }

    /// <summary>物理内存统计</summary>
    private static MemoryStat ReadMemory()
    {
        var status = new NativeMethods.MemoryStatusEx
        {
            Length = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MemoryStatusEx>()
        };

        if (!NativeMethods.GlobalMemoryStatusEx(ref status) || status.TotalPhys == 0)
        {
            FileLogger.Warn("读取内存状态失败（GlobalMemoryStatusEx）");
            return new MemoryStat(0m, 0m, 0m, 0m);
        }

        var totalBytes = (long)status.TotalPhys;
        var availableBytes = (long)status.AvailPhys;
        var usedBytes = totalBytes - availableBytes;
        if (usedBytes < 0) usedBytes = 0;

        var totalGb = Math.Round(totalBytes / 1024m / 1024m / 1024m, 2);
        var usedGb = Math.Round(usedBytes / 1024m / 1024m / 1024m, 2);
        var availableGb = Math.Round(availableBytes / 1024m / 1024m / 1024m, 2);
        var percentUsed = totalBytes > 0 ? Math.Round(usedBytes * 100m / totalBytes, 1) : 0m;

        return new MemoryStat(totalGb, usedGb, availableGb, percentUsed);
    }

    /// <summary>固定磁盘用量（仅返回就绪的本地固定磁盘）</summary>
    private static IReadOnlyList<DiskUsage> ReadDisks()
    {
        var result = new List<DiskUsage>(4);
        DriveInfo[] drives;
        try
        {
            drives = DriveInfo.GetDrives();
        }
        catch (Exception ex)
        {
            FileLogger.Warn("枚举磁盘失败：" + ex.Message, ex);
            return result;
        }

        foreach (var drive in drives)
        {
            try
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;

                var totalBytes = drive.TotalSize;
                if (totalBytes <= 0) continue;

                var freeBytes = drive.AvailableFreeSpace;
                var usedBytes = totalBytes - freeBytes;

                var label = string.Empty;
                try
                {
                    label = drive.VolumeLabel;
                }
                catch
                {
                    // 部分卷读取卷标需要额外权限，失败时留空
                }

                if (string.IsNullOrWhiteSpace(label))
                {
                    label = "本地磁盘(" + drive.Name.TrimEnd('\\') + ")";
                }

                var totalGb = Math.Round(totalBytes / 1024m / 1024m / 1024m, 2);
                var freeGb = Math.Round(freeBytes / 1024m / 1024m / 1024m, 2);
                var percentUsed = Math.Round(usedBytes * 100m / totalBytes, 1);

                result.Add(new DiskUsage(drive.Name[0], label, freeGb, totalGb, percentUsed));
            }
            catch (Exception ex)
            {
                FileLogger.Debug("读取磁盘 " + drive.Name + " 失败：" + ex.Message);
            }
        }

        return result;
    }
}
