namespace MiniStew.Core.Models;

/// <summary>
/// 系统健康状态（用于仪表盘与心跳上报）
/// </summary>
public enum HealthStatus
{
    Healthy = 0,
    Warning = 1,
    Critical = 2
}

/// <summary>
/// 清理项风险等级 —— 决定 UI 默认勾选状态
/// </summary>
public enum CleanupRiskLevel
{
    /// <summary>低风险：临时文件、浏览器缓存，默认勾选</summary>
    Low = 0,

    /// <summary>中风险：需要管理员权限或可能影响正在运行的程序</summary>
    Medium = 1,

    /// <summary>高风险：不可恢复（如回收站），默认不勾选</summary>
    High = 2
}

/// <summary>
/// 清理项分类
/// </summary>
public enum CleanupCategory
{
    UserTemp = 0,
    SystemTemp = 1,
    RecycleBin = 2,
    BrowserCache = 3
}

/// <summary>
/// 进程信息 DTO —— 采集器返回的基本单元
/// </summary>
public sealed record ProcessInfo(
    int Id,
    string Name,
    string FilePath,
    double CpuPercent,       // CPU 占用百分比，保留一位小数
    long WorkingSetBytes,     // 工作集字节数
    bool IsStartupItem        // 是否为开机自启项（由采集器结合注册表判断）
);

/// <summary>
/// 进程内存信息 DTO —— 一键加速的候选进程单元
/// </summary>
public sealed record ProcessMemoryInfo(
    int Id,
    string Name,
    string FilePath,
    long WorkingSetBytes,
    double CpuPercent,
    bool IsProtected         // true 表示系统关键进程，禁止结束
);

/// <summary>
/// 内存统计 DTO
/// </summary>
public sealed record MemoryStat(
    decimal TotalGB,          // 物理内存总量 GB
    decimal UsedGB,           // 已用内存 GB
    decimal AvailableGB,      // 可用内存 GB
    decimal PercentUsed       // 使用率百分比 [0..100]
);

/// <summary>
/// 磁盘用量 DTO
/// </summary>
public sealed record DiskUsage(
    char DriveLetter,         // 盘符 A-Z
    string Label,             // 卷标，如 "本地磁盘(C)"
    decimal FreeGB,           // 剩余空间 GB
    decimal TotalGB,          // 总容量 GB
    decimal PercentUsed       // 使用率百分比 [0..100]
);

/// <summary>
/// 单个清理项的扫描结果 —— 扫描阶段只读，绝不删除
/// </summary>
public sealed record CleanupItemInfo(
    string Id,                     // 稳定标识，供 UI 勾选与执行阶段引用
    string DisplayName,            // 展示名称
    string Path,                   // 目标路径（回收站为 Shell 伪路径）
    CleanupCategory Category,      // 分类
    long ReleasableBytes,          // 可释放字节数
    int FileCount,                 // 可释放文件数量
    bool CanClean,                 // 是否可清理（权限不足 / 目录不存在时为 false）
    string? SkipReason,            // 不可清理的原因
    CleanupRiskLevel Risk          // 风险等级
);

/// <summary>
/// 扫描阶段汇总结果
/// </summary>
public sealed record CleanupScanResult(
    IReadOnlyList<CleanupItemInfo> Items,
    DateTime StartedUtc,
    TimeSpan Duration)
{
    /// <summary>全部可清理项的可释放字节数合计</summary>
    public long TotalReleasableBytes
    {
        get
        {
            long sum = 0;
            foreach (var item in Items)
            {
                if (item.CanClean) sum += item.ReleasableBytes;
            }
            return sum;
        }
    }
}

/// <summary>
/// 单个清理项的执行结果
/// </summary>
public sealed record CleanupItemOutcome(
    string Id,
    string DisplayName,
    bool Success,
    long ReleasedBytes,
    int FilesDeleted,
    string? Error
);

/// <summary>
/// 清理执行结果汇总
/// </summary>
public sealed record CleanupExecutionResult(
    IReadOnlyList<CleanupItemOutcome> Outcomes,
    long ReleasedBytes,
    int FilesDeleted,
    int FailedItems
)
{
    /// <summary>成功完成清理的项目数量</summary>
    public int CleanedItemCount
    {
        get
        {
            int count = 0;
            foreach (var outcome in Outcomes)
            {
                if (outcome.Success) count++;
            }
            return count;
        }
    }
}

/// <summary>
/// 结束进程结果
/// </summary>
public sealed record ProcessTerminationResult(
    int ProcessId,
    string ProcessName,
    bool Success,
    string Message
);

/// <summary>
/// 工作集裁剪结果
/// </summary>
public sealed record MemoryTrimResult(
    int ProcessCount,
    long ReleasedBytes
);

/// <summary>
/// 一键加速扫描方案：可清理项 + 高占用进程候选
/// </summary>
public sealed record AcceleratePlan(
    IReadOnlyList<CleanupItemInfo> CleanupItems,
    IReadOnlyList<ProcessMemoryInfo> CandidateProcesses,
    DateTime ScannedUtc,
    TimeSpan ScanDuration)
{
    /// <summary>全部可清理项的可释放字节数合计</summary>
    public long TotalReleasableBytes
    {
        get
        {
            long sum = 0;
            foreach (var item in CleanupItems)
            {
                if (item.CanClean) sum += item.ReleasableBytes;
            }
            return sum;
        }
    }
}

/// <summary>
/// 一键加速执行请求 —— 由 UI 勾选产生
/// </summary>
public sealed record AccelerateRequest(
    IReadOnlyCollection<string> CleanupItemIds,        // 要清理的项
    IReadOnlyCollection<int> ProcessIdsToTerminate,    // 要结束的进程
    bool TrimWorkingSets                               // 是否执行内存工作集裁剪
);

/// <summary>
/// 一键加速执行报告
/// </summary>
public sealed record AccelerateReport(
    bool Success,
    long ReleasedDiskBytes,
    long ReleasedMemoryBytes,
    int CleanedItemCount,
    int FilesDeleted,
    IReadOnlyList<string> TerminatedProcesses,
    IReadOnlyList<string> Failures,
    TimeSpan Duration)
{
    /// <summary>磁盘 + 内存释放总量</summary>
    public long ReleasedTotalBytes => ReleasedDiskBytes + ReleasedMemoryBytes;
}

/// <summary>
/// 单次采集快照：将各项指标聚合为一个原子对象供 UI 渲染
/// </summary>
public sealed record SystemSnapshot(
    DateTime Timestamp,
    HealthStatus Status,
    double CpuPercent,                                // 系统整体 CPU 使用率 [0..100]
    IReadOnlyList<ProcessInfo> TopCpuProcesses,       // Top-N CPU 进程
    IReadOnlyList<ProcessInfo> TopMemoryProcesses,    // Top-N 内存进程
    MemoryStat Memory,
    IReadOnlyList<DiskUsage> Disks
);

#region 启动项管理

/// <summary>
/// 启动项来源类型
/// </summary>
public enum StartupSourceKind
{
    /// <summary>HKCU / HKLM 的 Run 键（64 位视图）</summary>
    RegistryRun = 0,

    /// <summary>HKCU / HKLM 的 RunOnce 键（64 位视图）</summary>
    RegistryRunOnce = 1,

    /// <summary>HKCU / HKLM 的 Run 键（32 位视图，即 WOW6432Node）</summary>
    RegistryRunWow6432 = 2,

    /// <summary>HKCU / HKLM 的 RunOnce 键（32 位视图，即 WOW6432Node）</summary>
    RegistryRunOnceWow6432 = 3,

    /// <summary>当前用户启动文件夹（shell:startup）</summary>
    StartupFolderUser = 4,

    /// <summary>公共启动文件夹（shell:common startup）</summary>
    StartupFolderCommon = 5,

    /// <summary>计划任务（仅用户级、已启用的任务）</summary>
    ScheduledTask = 6
}

/// <summary>
/// 单个启动项 —— 采集阶段只读，不修改任何系统状态
/// </summary>
/// <param name="Id">稳定标识（来源 + 名称），供 UI 勾选与操作阶段引用</param>
/// <param name="Name">启动项名称（注册表值名 / 启动文件夹文件名 / 计划任务名）</param>
/// <param name="Source">来源类型</param>
/// <param name="SourceLabel">来源的中文描述，包含具体注册表路径或文件路径</param>
/// <param name="Command">命令行（注册表数据 / 快捷方式所在路径 / 计划任务运行的任务）</param>
/// <param name="Publisher">发布者，取不到时为 null</param>
/// <param name="IsEnabled">是否已启用；禁用项从 MiniStew 备份位置还原展示</param>
/// <param name="CanToggle">是否允许启用 / 禁用（权限不足或系统级项目为 false）</param>
/// <param name="BlockReason">不可操作的原因，CanToggle 为 true 时为 null</param>
/// <param name="BackupLocation">已禁用项的备份存放位置，启用项为 null</param>
public sealed record StartupItem(
    string Id,
    string Name,
    StartupSourceKind Source,
    string SourceLabel,
    string Command,
    string? Publisher,
    bool IsEnabled,
    bool CanToggle,
    string? BlockReason,
    string? BackupLocation
);

/// <summary>
/// 启动项采集结果
/// </summary>
public sealed record StartupEnumerationResult(
    IReadOnlyList<StartupItem> Items,
    DateTime ScannedUtc,
    TimeSpan Duration,
    IReadOnlyList<string> Warnings
)
{
    /// <summary>已启用项数量</summary>
    public int EnabledCount
    {
        get
        {
            int count = 0;
            foreach (var item in Items)
            {
                if (item.IsEnabled) count++;
            }
            return count;
        }
    }

    /// <summary>已禁用（在备份中）项数量</summary>
    public int DisabledCount => Items.Count - EnabledCount;
}

/// <summary>
/// 单个启动项的启用 / 禁用结果
/// </summary>
public sealed record StartupToggleOutcome(
    string Id,
    string Name,
    bool Success,
    bool Enabled,
    string? Error
);

/// <summary>
/// 启动项批量操作结果
/// </summary>
public sealed record StartupToggleResult(IReadOnlyList<StartupToggleOutcome> Outcomes)
{
    /// <summary>成功数量</summary>
    public int SuccessCount
    {
        get
        {
            int count = 0;
            foreach (var outcome in Outcomes)
            {
                if (outcome.Success) count++;
            }
            return count;
        }
    }

    /// <summary>失败数量</summary>
    public int FailedCount => Outcomes.Count - SuccessCount;
}

#endregion

#region 存储分析

/// <summary>
/// 目录大小聚合条目
/// </summary>
public sealed record DirectorySizeEntry(
    string FullPath,
    string Name,
    long TotalBytes,
    int FileCount
);

/// <summary>
/// 大文件条目
/// </summary>
public sealed record LargeFileEntry(
    string FullPath,
    long SizeBytes,
    DateTime LastWriteUtc
);

/// <summary>
/// 重复文件分组（同大小 + 同 SHA-256）
/// </summary>
public sealed record DuplicateFileGroup(
    string HashSha256,
    long FileSizeBytes,
    IReadOnlyList<string> FilePaths
)
{
    /// <summary>保留一份后可释放的字节数</summary>
    public long ReclaimableBytes
    {
        get
        {
            var extraCopies = FilePaths.Count - 1;
            return extraCopies > 0 ? FileSizeBytes * extraCopies : 0;
        }
    }
}

/// <summary>
/// 扫描进度（用于 UI 进度条与当前路径显示）
/// </summary>
public sealed record StorageScanProgress(
    string Phase,
    string CurrentPath,
    int ScannedFiles,
    long ScannedBytes
);

/// <summary>
/// 存储分析汇总结果
/// </summary>
public sealed record StorageAnalysisResult(
    string RootPath,
    long TotalBytes,
    int FileCount,
    int SkippedDirectoryCount,
    IReadOnlyList<DirectorySizeEntry> Directories,
    IReadOnlyList<LargeFileEntry> LargeFiles,
    IReadOnlyList<DuplicateFileGroup> DuplicateGroups,
    DateTime CompletedUtc,
    TimeSpan Duration
)
{
    /// <summary>重复文件可释放空间合计</summary>
    public long DuplicateReclaimableBytes
    {
        get
        {
            long sum = 0;
            foreach (var group in DuplicateGroups) sum += group.ReclaimableBytes;
            return sum;
        }
    }
}

/// <summary>
/// 单个文件的回收站删除结果
/// </summary>
public sealed record FileDeleteOutcome(
    string Path,
    bool Success,
    string? Error
);

/// <summary>
/// 批量移入回收站结果
/// </summary>
public sealed record RecycleDeleteResult(
    IReadOnlyList<FileDeleteOutcome> Outcomes,
    long AttemptedBytes
)
{
    /// <summary>成功数量</summary>
    public int SuccessCount
    {
        get
        {
            int count = 0;
            foreach (var outcome in Outcomes)
            {
                if (outcome.Success) count++;
            }
            return count;
        }
    }

    /// <summary>失败数量</summary>
    public int FailedCount => Outcomes.Count - SuccessCount;
}

#endregion
