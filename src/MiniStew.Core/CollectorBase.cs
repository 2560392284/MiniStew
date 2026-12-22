using MiniStew.Core.Interfaces;
using MiniStew.Core.Models;

namespace MiniStew.Core.Collectors;

/// <summary>
/// 采集器抽象基类 —— 子类实现具体数据源读取，本类提供通用工具与默认行为。
/// </summary>
public abstract class CollectorBase : IDisposable
{
    private bool _disposed;

    protected void ThrowIfDisposed() => GuardDisposed();

    private void GuardDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(CollectorBase));
    }

    public virtual void Dispose()
    {
        if (_disposed) return;
        Dispose(true);
        _disposed = true;
    }

    /// <summary>子类释放非托管资源时重写此方法</summary>
    protected virtual void Dispose(bool disposing) { }

    /// <summary>将浮点数四舍五入到指定位数</summary>
    protected static decimal Round(decimal value, int decimals) => Math.Round(value, decimals);

    /// <summary>字节转 GB</summary>
    protected static decimal BytesToGigabytes(long bytes) => Round(bytes / 1024m / 1024m / 1024m, 2);

    /// <summary>百分比安全转换，避免除零异常</summary>
    protected static double Percent(long used, long total) => total > 0 ? used * 100d / total : 0;

    /// <summary>取列表前 N 个元素并按指定选择器排序后返回新数组；不足 N 则全量返回</summary>
    protected static T[] TakeTop<T>(IReadOnlyList<T> source, Func<T, double> selector, int n)
    {
        if (n <= 0 || source == null) return [];
        var list = new List<T>(source);
        list.Sort((a, b) => selector(b).CompareTo(selector(a))); // descending
        return list.Take(n).ToArray();
    }
}

/// <summary>
/// 基于内存与 CPU 阈值的健康状态判定 —— 供守护进程心跳使用
/// </summary>
public sealed class HealthChecker
{
    /// <summary>
    /// 依据内存与磁盘占用率判定整体健康状态。
    /// </summary>
    /// <param name="memory">当前内存统计</param>
    /// <param name="disks">磁盘用量集合；为 null 时仅依据内存判定</param>
    public HealthStatus Determine(MemoryStat memory, IReadOnlyList<DiskUsage>? disks = null)
    {
        if (memory.PercentUsed >= 95m) return HealthStatus.Critical;
        if (disks is not null && disks.Any(d => d.PercentUsed >= 95m)) return HealthStatus.Critical;
        if (disks is not null && disks.Any(d => d.PercentUsed >= 85m)) return HealthStatus.Warning;
        if (memory.PercentUsed >= 85m) return HealthStatus.Warning;
        return HealthStatus.Healthy;
    }
}
