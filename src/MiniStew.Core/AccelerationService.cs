namespace MiniStew.Core.Services;

using System.Diagnostics;
using MiniStew.Core.Collectors;
using MiniStew.Core.Logging;
using MiniStew.Core.Models;

/// <summary>
/// 一键加速编排服务 —— 扫描（只读预览）与执行（按用户选择）两阶段严格分离。
///   1. ScanAsync：汇总可清理项 + 高占用进程候选，不产生任何副作用；
///   2. ExecuteAsync：仅执行 UI 明确勾选的清理项 / 结束进程 / 工作集裁剪；
///   3. 全过程异常逐条捕获写日志，单条失败不会中断整体流程。
/// </summary>
public sealed class AccelerationService
{
    private readonly CleanupEngine _cleanupEngine;
    private readonly ProcessManager _processManager;
    private readonly MemoryOptimizer _memoryOptimizer;

    public AccelerationService()
        : this(new CleanupEngine(), new ProcessManager())
    {
    }

    public AccelerationService(CleanupEngine cleanupEngine, ProcessManager processManager)
    {
        _cleanupEngine = cleanupEngine ?? new CleanupEngine();
        _processManager = processManager ?? new ProcessManager();
        _memoryOptimizer = new MemoryOptimizer(_processManager);
    }

    /// <summary>扫描阶段：只统计不清理</summary>
    public async Task<AcceleratePlan> ScanAsync(int candidateProcessCount = 8, CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();

        var scanResult = await _cleanupEngine.ScanAsync(cancellationToken).ConfigureAwait(false);
        var candidates = await Task.Run(
            () => _processManager.SnapshotCandidates(candidateProcessCount),
            cancellationToken).ConfigureAwait(false);

        stopwatch.Stop();
        FileLogger.Info(
            $"一键加速扫描完成：{scanResult.Items.Count} 个清理项，候选进程 {candidates.Count} 个，耗时 {stopwatch.ElapsedMilliseconds} ms");

        return new AcceleratePlan(scanResult.Items, candidates, DateTime.Now, stopwatch.Elapsed);
    }

    /// <summary>
    /// 执行阶段：按请求执行清理 / 结束进程 / 工作集裁剪，并汇总结果。
    /// 调用方（UI）必须在调用前完成二次确认。
    /// </summary>
    public async Task<AccelerateReport> ExecuteAsync(
        AcceleratePlan plan,
        AccelerateRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(request);

        var stopwatch = Stopwatch.StartNew();
        var failures = new List<string>();

        // 1) 清理磁盘垃圾
        CleanupExecutionResult cleanupResult;
        try
        {
            cleanupResult = await _cleanupEngine
                .ExecuteAsync(request.CleanupItemIds, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            FileLogger.Error("一键加速：清理阶段失败", ex);
            cleanupResult = new CleanupExecutionResult([], 0, 0, request.CleanupItemIds.Count);
            failures.Add("清理阶段整体失败：" + ex.Message);
        }

        foreach (var outcome in cleanupResult.Outcomes)
        {
            if (!outcome.Success && !string.IsNullOrWhiteSpace(outcome.Error))
            {
                failures.Add($"{outcome.DisplayName}：{outcome.Error}");
            }
        }

        // 2) 结束用户选中的进程（受保护进程由 ProcessManager 拒绝）
        var terminated = new List<string>();
        foreach (var processId in request.ProcessIdsToTerminate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var result = _processManager.Terminate(processId);
                if (result.Success)
                {
                    terminated.Add($"{result.ProcessName}({result.ProcessId})");
                }
                else
                {
                    failures.Add($"结束进程 {result.ProcessName}({result.ProcessId}) 失败：{result.Message}");
                }
            }
            catch (Exception ex)
            {
                FileLogger.Error($"一键加速：结束进程 {processId} 异常", ex);
                failures.Add($"结束进程 {processId} 异常：{ex.Message}");
            }
        }

        // 3) 内存工作集裁剪（非破坏性）
        long memoryReleased = 0;
        if (request.TrimWorkingSets)
        {
            try
            {
                var trim = await Task.Run(
                    () => _memoryOptimizer.TrimAllNonCritical(request.ProcessIdsToTerminate),
                    cancellationToken).ConfigureAwait(false);
                memoryReleased = trim.ReleasedBytes;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                FileLogger.Error("一键加速：工作集裁剪失败", ex);
                failures.Add("内存优化失败：" + ex.Message);
            }
        }

        stopwatch.Stop();
        var report = new AccelerateReport(
            Success: failures.Count == 0,
            ReleasedDiskBytes: cleanupResult.ReleasedBytes,
            ReleasedMemoryBytes: memoryReleased,
            CleanedItemCount: cleanupResult.CleanedItemCount,
            FilesDeleted: cleanupResult.FilesDeleted,
            TerminatedProcesses: terminated,
            Failures: failures,
            Duration: stopwatch.Elapsed);

        FileLogger.Info(
            $"一键加速完成：磁盘释放 {report.ReleasedDiskBytes / 1024 / 1024} MB，内存释放 {report.ReleasedMemoryBytes / 1024 / 1024} MB，结束进程 {terminated.Count} 个，耗时 {report.Duration.TotalSeconds:F1}s");

        return report;
    }

    /// <summary>
    /// 便捷入口：扫描后仅执行低风险清理项并做内存优化（供守护进程命令行 / 自动化调用）。
    /// UI 场景请显式走 ScanAsync + ExecuteAsync 两段式，以保证用户可预览与二次确认。
    /// </summary>
    public async Task<AccelerateReport> AccelerateLowRiskAsync(CancellationToken cancellationToken = default)
    {
        var plan = await ScanAsync(8, cancellationToken).ConfigureAwait(false);

        var ids = new List<string>();
        foreach (var item in plan.CleanupItems)
        {
            if (item.CanClean && item.Risk == CleanupRiskLevel.Low) ids.Add(item.Id);
        }

        return await ExecuteAsync(
            plan,
            new AccelerateRequest(ids, Array.Empty<int>(), TrimWorkingSets: true),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>便捷入口：采集一次系统快照（供守护进程与 UI 复用）</summary>
    public static SystemSnapshot CaptureSnapshot(int topN = 8)
    {
        using var collector = new SystemMetricsCollector();
        return collector.Collect(topN);
    }
}
