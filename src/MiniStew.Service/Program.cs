using MiniStew.Core.Collectors;
using MiniStew.Core.Interfaces;
using MiniStew.Core.Ipc;
using MiniStew.Core.Logging;
using MiniStew.Core.Models;
using MiniStew.Core.Services;
using MiniStew.Service.Logging;
using Microsoft.Win32;
using System.ServiceProcess;
using System.Security.Principal;

namespace MiniStew.Service;

/// <summary>
/// 守护进程入口 —— 支持三种运行模式：
///   --install     注册为 Windows 服务（自动启动 + 延迟自启）并退出（需管理员权限）
///   --uninstall   删除服务注册信息并退出
///   --service-run 由 SCM 启动时使用，进入常驻采集循环
///   （无参数）    以前台模式启动采集循环，便于调试，按 Ctrl+C 退出
/// </summary>
internal sealed class Program : ServiceBase, IDisposable
{
    private const string WindowsServiceName = "MiniStew";
    private const string DisplayName = "MiniStew PC Manager Service";
    private const string ServiceKeyPath = @"SYSTEM\CurrentControlSet\Services";
    private const int SampleIntervalSeconds = 1;

    private readonly CancellationTokenSource _cts = new();
    private Task? _runTask;
    private SystemSnapshot? _latestSnapshot;

    /// <summary>采集循环是否处于运行状态</summary>
    public bool IsRunning { get; private set; }

    internal static int Main(string[] args)
    {
        var mode = args.Length > 0 ? args[0] : string.Empty;

        switch (mode)
        {
            case "--install":
                if (!IsAdmin())
                {
                    Console.Error.WriteLine("Administrator rights required to register the Windows service.");
                    return 1;
                }
                return InstallService();
            case "--uninstall":
                if (!IsAdmin())
                {
                    Console.Error.WriteLine("Administrator rights required to unregister the Windows service.");
                    return 1;
                }
                return UninstallService();
            case "--service-run":
                using (var service = new Program())
                {
                    ServiceBase.Run(service);
                }
                return 0;
            case "--accelerate":
                return RunAccelerateOnceAsync().GetAwaiter().GetResult();
            case "--scan":
                return RunScanOnceAsync().GetAwaiter().GetResult();
            case "--status":
                return RunStatusOnce();
            case "--startup":
                return RunStartupOnceAsync().GetAwaiter().GetResult();
            case "--storage":
                return RunStorageOnceAsync(args.Length > 1 ? args[1] : null).GetAwaiter().GetResult();
            case "--startup-toggle":
                return RunStartupToggleAsync(
                    args.Length > 2 ? args[1] : string.Empty,
                    args.Length > 2 && args[2].Equals("on", StringComparison.OrdinalIgnoreCase))
                    .GetAwaiter().GetResult();
        }

        // 前台调试模式（--service-run 或无参数）
        using var app = new Program();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            app.Stop();
        };

        if (!IsAdmin())
        {
            Logger.Warn("Running without administrator rights; some operations may fail.");
        }

        Logger.Info("Service starting (mode: " + (mode.Length == 0 ? "foreground" : mode) + ")");
        app.RunAsync().GetAwaiter().GetResult();
        Logger.Info("Service stopped");
        return 0;
    }

    /// <summary>SCM 启动回调：启动采集与 IPC 后台循环</summary>
    protected override void OnStart(string[] args)
    {
        ServiceName = WindowsServiceName;
        _runTask = RunAsync();
    }

    /// <summary>SCM 停止回调：触发取消并等待循环退出，避免服务被强制终止</summary>
    protected override void OnStop()
    {
        Stop();
        try
        {
            _runTask?.Wait(TimeSpan.FromSeconds(10));
        }
        catch (AggregateException ex)
        {
            Logger.Error("Service stop waited with exceptions", ex);
        }
    }

    #region 生命周期控制

    /// <summary>启动采集、心跳与快照 IPC 循环，直到 <see cref="Stop"/> 或进程收到取消信号</summary>
    public async Task RunAsync()
    {
        IsRunning = true;
        var heartbeat = new HeartbeatWrapper();
        heartbeat.Ping();

        using var collector = new SystemMetricsCollector();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(SampleIntervalSeconds));
        // 首帧立即采集，避免 UI 在第一个采样周期前读到空快照
        await CollectAndReportAsync(heartbeat, collector).ConfigureAwait(false);
        var ipcTask = SnapshotIpc.ServeAsync(() => _latestSnapshot!, _cts.Token);
        FileLogger.Info("快照 IPC 服务器已启动");
        FileLogger.Debug("IPC 管道名：" + SnapshotIpc.PipeName);
        try
        {
            while (await timer.WaitForNextTickAsync(_cts.Token).ConfigureAwait(false))
            {
                try
                {
                    await CollectAndReportAsync(heartbeat, collector).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Logger.Error("Collection cycle error", ex);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 正常退出路径
        }
        finally
        {
            try
            {
                await ipcTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            IsRunning = false;
        }
    }

    /// <summary>请求停止采集循环</summary>
    public new void Stop()
    {
        if (!_cts.IsCancellationRequested)
        {
            _cts.Cancel();
        }
    }

    /// <summary>执行一次真实采集：CPU / 内存 / 磁盘 / Top 进程，并刷新心跳</summary>
    private async ValueTask CollectAndReportAsync(IHealthHeartbeat heartbeat, SystemMetricsCollector collector)
    {
        var snapshot = await collector.CollectAsync(5).ConfigureAwait(false);
        _latestSnapshot = snapshot;

        Logger.Debug(
            "tick cpu=" + snapshot.CpuPercent.ToString("F1") + "% mem=" + snapshot.Memory.PercentUsed.ToString("F1") +
            "% disks=" + snapshot.Disks.Count + " status=" + snapshot.Status);

        heartbeat.Ping();
    }

    /// <summary>命令行一次性状态输出（便于无 UI 环境下验证真实采集）</summary>
    private static int RunStatusOnce()
    {
        using var collector = new SystemMetricsCollector();
        var snapshot = collector.Collect(5);

        Console.WriteLine("MiniStew 状态 : " + snapshot.Status);
        Console.WriteLine("CPU           : " + snapshot.CpuPercent.ToString("F1") + " %");
        Console.WriteLine("内存          : " + snapshot.Memory.UsedGB + " / " + snapshot.Memory.TotalGB +
                          " GB (" + snapshot.Memory.PercentUsed + " %)");
        foreach (var disk in snapshot.Disks)
        {
            Console.WriteLine("磁盘 " + disk.DriveLetter + ":      : " + disk.FreeGB + " GB 可用 / " + disk.TotalGB +
                              " GB (" + disk.PercentUsed + " % 已用)");
        }

        Console.WriteLine("Top 进程      :");
        foreach (var process in snapshot.TopMemoryProcesses)
        {
            Console.WriteLine("  " + process.Name + "(" + process.Id + ") " +
                              (process.WorkingSetBytes / 1024d / 1024d).ToString("F0") + " MB");
        }

        return 0;
    }

    /// <summary>命令行一次性扫描预览（只读，不删除任何文件）</summary>
    private static async Task<int> RunScanOnceAsync()
    {
        var service = new AccelerationService();
        var plan = await service.ScanAsync(5).ConfigureAwait(false);

        Console.WriteLine("扫描耗时 : " + plan.ScanDuration.TotalMilliseconds.ToString("F0") + " ms");
        Console.WriteLine("可释放总览 : " + (plan.TotalReleasableBytes / 1024d / 1024d).ToString("F1") + " MB");
        Console.WriteLine("清理项 :");
        foreach (var item in plan.CleanupItems)
        {
            Console.WriteLine("  [" + item.Risk + "][" + (item.CanClean ? "可清理" : "跳过") + "] " + item.DisplayName +
                              "  " + (item.ReleasableBytes / 1024d / 1024d).ToString("F1") + " MB / " +
                              item.FileCount + " 个文件  " + item.Path +
                              (string.IsNullOrEmpty(item.SkipReason) ? string.Empty : "  原因：" + item.SkipReason));
        }

        Console.WriteLine("候选进程（非系统关键，可按内存占用排序）：");
        foreach (var process in plan.CandidateProcesses)
        {
            Console.WriteLine("  " + process.Name + "(" + process.Id + ") " +
                              (process.WorkingSetBytes / 1024d / 1024d).ToString("F0") + " MB");
        }

        return 0;
    }

    /// <summary>命令行一次性一键加速（仅低风险项 + 工作集裁剪），用于验证闭环</summary>
    private static async Task<int> RunAccelerateOnceAsync()
    {
        var service = new AccelerationService();

        Console.WriteLine("正在扫描…");
        var plan = await service.ScanAsync(5).ConfigureAwait(false);
        foreach (var item in plan.CleanupItems)
        {
            Console.WriteLine("  [" + (item.CanClean ? "可清理" : "跳过") + "] " + item.DisplayName + "  " +
                              (item.ReleasableBytes / 1024d / 1024d).ToString("F1") + " MB  " +
                              (item.SkipReason ?? string.Empty));
        }

        var report = await service.AccelerateLowRiskAsync().ConfigureAwait(false);

        Console.WriteLine("加速完成：");
        Console.WriteLine("  磁盘释放 : " + (report.ReleasedDiskBytes / 1024d / 1024d).ToString("F1") + " MB");
        Console.WriteLine("  内存释放 : " + (report.ReleasedMemoryBytes / 1024d / 1024d).ToString("F1") + " MB");
        Console.WriteLine("  清理项数 : " + report.CleanedItemCount + "（文件 " + report.FilesDeleted + " 个）");
        Console.WriteLine("  耗时     : " + report.Duration.TotalSeconds.ToString("F1") + " 秒");

        if (report.Failures.Count > 0)
        {
            Console.WriteLine("  失败/跳过明细：");
            foreach (var failure in report.Failures)
            {
                Console.WriteLine("    - " + failure);
            }
        }

        return 0;
    }

    /// <summary>命令行一次性枚举启动项（只读，不修改任何启动项）</summary>
    private static async Task<int> RunStartupOnceAsync()
    {
        var manager = new StartupManager();
        var result = await manager.EnumerateAsync().ConfigureAwait(false);

        Console.WriteLine("启动项总数 : " + result.Items.Count + "（已启用 " + result.EnabledCount + " / 已禁用 " + result.DisabledCount + "）");
        Console.WriteLine("枚举耗时   : " + result.Duration.TotalMilliseconds.ToString("F0") + " ms");
        Console.WriteLine("备份位置   : " + manager.BackupRootDirectory);
        Console.WriteLine("启动项明细 : ");

        foreach (var item in result.Items)
        {
            Console.WriteLine("  [" + item.SourceLabel + "][" + (item.IsEnabled ? "启用" : "已禁用") + "][" +
                              (item.CanToggle ? "可操作" : "不可操作") + "] " + item.Name +
                              (string.IsNullOrEmpty(item.Publisher) ? string.Empty : "  发布者：" + item.Publisher));
            Console.WriteLine("      命令：" + item.Command);
            if (!item.CanToggle && !string.IsNullOrEmpty(item.BlockReason))
            {
                Console.WriteLine("      原因：" + item.BlockReason);
            }
        }

        foreach (var warning in result.Warnings)
        {
            Console.WriteLine("  警告：" + warning);
        }

        return 0;
    }

    /// <summary>命令行切换单个启动项的启用状态（禁用 = 移动到 MiniStew 备份位置，启用 = 还原）</summary>
    private static async Task<int> RunStartupToggleAsync(string itemId, bool enable)
    {
        if (string.IsNullOrWhiteSpace(itemId))
        {
            Console.WriteLine("用法：MiniStew.Service --startup-toggle <启动项Id> <on|off>");
            Console.WriteLine("启动项 Id 可通过 --startup 查看（格式如 HKCU_Run|Weixin）");
            return 2;
        }

        var manager = new StartupManager();
        var result = await manager.SetEnabledAsync(new[] { itemId }, enable).ConfigureAwait(false);

        foreach (var outcome in result.Outcomes)
        {
            Console.WriteLine((outcome.Success ? "成功" : "失败") + "  " + outcome.Name +
                              "  当前状态：" + (outcome.Enabled ? "启用" : "已禁用") +
                              (string.IsNullOrEmpty(outcome.Error) ? string.Empty : "  原因：" + outcome.Error));
        }

        Console.WriteLine("汇总：成功 " + result.SuccessCount + "，失败 " + result.FailedCount);
        Console.WriteLine("备份目录：" + manager.BackupRootDirectory);
        return result.FailedCount == 0 ? 0 : 1;
    }

    /// <summary>命令行一次性存储分析（只读，不删除任何文件）</summary>
    private static async Task<int> RunStorageOnceAsync(string? rootPath)
    {
        var root = string.IsNullOrWhiteSpace(rootPath) ? "C:\\" : rootPath;
        Console.WriteLine("分析目录   : " + root);

        if (!Directory.Exists(root))
        {
            Console.Error.WriteLine("目录不存在或不可访问：" + root);
            return 1;
        }

        var analyzer = new StorageAnalyzer();
        var lastTick = DateTime.UtcNow;
        var progress = new Progress<StorageScanProgress>(p =>
        {
            var now = DateTime.UtcNow;
            if ((now - lastTick).TotalSeconds < 1) return;
            lastTick = now;
            Console.WriteLine("  " + p.Phase + "：" + p.CurrentPath + "  已扫描 " + p.ScannedFiles + " 个文件 / " +
                              StorageAnalyzer.FormatSize(p.ScannedBytes));
        });

        var result = await analyzer
            .AnalyzeAsync(root, progress, StorageAnalyzer.DefaultLargeFileCount)
            .ConfigureAwait(false);

        Console.WriteLine("分析耗时   : " + result.Duration.TotalSeconds.ToString("F1") + " 秒");
        Console.WriteLine("文件总数   : " + result.FileCount + "，总大小 " + StorageAnalyzer.FormatSize(result.TotalBytes) +
                          "，跳过无权限目录 " + result.SkippedDirectoryCount + " 个");

        Console.WriteLine("目录大小 Top 10 : ");
        var top = 0;
        foreach (var entry in result.Directories)
        {
            if (top++ >= 10) break;
            Console.WriteLine("  " + StorageAnalyzer.FormatSize(entry.TotalBytes).PadLeft(10) + "  " + entry.FullPath +
                              "  (" + entry.FileCount + " 个文件)");
        }

        Console.WriteLine("大文件 Top 10（共 " + result.LargeFiles.Count + " 条）: ");
        var largeTop = 0;
        foreach (var file in result.LargeFiles)
        {
            if (largeTop++ >= 10) break;
            Console.WriteLine("  " + StorageAnalyzer.FormatSize(file.SizeBytes).PadLeft(10) + "  " + file.FullPath);
        }

        Console.WriteLine("重复文件组 : " + result.DuplicateGroups.Count + " 组，可释放 " +
                          StorageAnalyzer.FormatSize(result.DuplicateReclaimableBytes));
        var groupTop = 0;
        foreach (var group in result.DuplicateGroups)
        {
            if (groupTop++ >= 5) break;
            Console.WriteLine("  " + StorageAnalyzer.FormatSize(group.FileSizeBytes) + " × " + group.FilePaths.Count +
                              " 份，可释放 " + StorageAnalyzer.FormatSize(group.ReclaimableBytes));
            foreach (var path in group.FilePaths)
            {
                Console.WriteLine("      " + path);
            }
        }

        return 0;
    }

    public new void Dispose()
    {
        Stop();
        _cts.Dispose();
        base.Dispose();
        Logger.Flush();
    }

    #endregion

    #region SCM 注册 / 卸载

    private static int InstallService()
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exePath))
        {
            exePath = Path.Combine(AppContext.BaseDirectory, "MiniStew.Service.exe");
        }

        var binPath = "\"" + exePath + "\" --service-run";

        try
        {
            using var servicesKey = Registry.LocalMachine.OpenSubKey(ServiceKeyPath, writable: true);
            if (servicesKey is null)
            {
                Console.Error.WriteLine("Cannot open registry key " + ServiceKeyPath + "; administrator rights required.");
                return 1;
            }

            using var svcKey = servicesKey.CreateSubKey(WindowsServiceName);
            if (svcKey is null)
            {
                Console.Error.WriteLine("Failed to create service registry key: " + WindowsServiceName);
                return 1;
            }

            if (ServiceExists(servicesKey, WindowsServiceName))
            {
                Console.Error.WriteLine("Service '" + WindowsServiceName + "' is already registered. Run --uninstall first to re-register.");
                return 1;
            }

            svcKey.SetValue("DisplayName", DisplayName);
            svcKey.SetValue("Type", 16);                                    // SERVICE_WIN32_OWN_PROCESS
            svcKey.SetValue("Start", 2);                                     // SERVICE_AUTO_START
            svcKey.SetValue("DelayedAutoStart", 1);                          // 延迟自启
            svcKey.SetValue("ImagePath", binPath);
            svcKey.SetValue("Description", "MiniStew lightweight PC manager daemon (constraint: <10 MB working set at idle).");
            svcKey.SetValue("FailureActionsOnNonCrashFailures", 0);

            Logger.Info("SCM registration complete: " + WindowsServiceName + " -> " + binPath);
            Console.WriteLine("Service '" + WindowsServiceName + "' registered. Start it with: net start " + WindowsServiceName);
            return 0;
        }
        catch (UnauthorizedAccessException ex)
        {
            Console.Error.WriteLine("Access denied while writing to " + ServiceKeyPath + "; run this command as administrator.");
            Logger.Error("Service install failed: access denied", ex);
            return 1;
        }
        catch (System.Security.SecurityException ex)
        {
            Console.Error.WriteLine("Security exception while writing registry; run this command as administrator.");
            Logger.Error("Service install failed: security exception", ex);
            return 1;
        }
    }

    private static int UninstallService()
    {
        try
        {
            using var servicesKey = Registry.LocalMachine.OpenSubKey(ServiceKeyPath, writable: true);
            if (servicesKey is null)
            {
                Console.Error.WriteLine("Cannot open registry key " + ServiceKeyPath + "; administrator rights required.");
                return 1;
            }

            if (ServiceExists(servicesKey, WindowsServiceName))
            {
                servicesKey.DeleteSubKeyTree(WindowsServiceName, throwOnMissingSubKey: false);
                Logger.Info("Service unregistered: " + WindowsServiceName);
                Console.WriteLine("Service '" + WindowsServiceName + "' unregistered.");
            }
            else
            {
                Console.WriteLine("Service '" + WindowsServiceName + "' is not registered; nothing to do.");
            }

            return 0;
        }
        catch (UnauthorizedAccessException ex)
        {
            Console.Error.WriteLine("Access denied while deleting service key; run this command as administrator.");
            Logger.Error("Service uninstall failed: access denied", ex);
            return 1;
        }
    }

    private static bool ServiceExists(RegistryKey servicesKey, string name)
        => servicesKey.GetSubKeyNames().Contains(name, StringComparer.OrdinalIgnoreCase);

    #endregion

    #region 权限检查

    private static bool IsAdmin()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    #endregion
}
