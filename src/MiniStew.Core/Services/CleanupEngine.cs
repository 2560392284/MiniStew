namespace MiniStew.Core.Services;

using System.Diagnostics;
using System.Runtime.InteropServices;
using MiniStew.Core.Interop;
using MiniStew.Core.Logging;
using MiniStew.Core.Models;

/// <summary>
/// 临时文件清理引擎 —— 严格两阶段：
///   阶段一 ScanAsync：只统计，不删除任何文件；
///   阶段二 ExecuteAsync：仅删除调用方明确选中的项，单条失败不影响整体流程。
/// </summary>
public sealed class CleanupEngine
{
    /// <summary>单个清理项最多统计的文件数，超出后停止统计（防止超大数据目录拖垮扫描）</summary>
    private const int MaxFilesPerItem = 400_000;

    private readonly IReadOnlyList<CleanupTarget> _targets;

    public CleanupEngine()
        : this(CleanupTargetCatalog.BuildDefault())
    {
    }

    public CleanupEngine(IReadOnlyList<CleanupTarget> targets)
    {
        _targets = targets ?? [];
    }

    /// <summary>当前清理目标集合</summary>
    public IReadOnlyList<CleanupTarget> Targets => _targets;

    #region 阶段一：扫描（只读）

    /// <summary>扫描全部清理目标，返回可释放空间预览；不删除任何文件</summary>
    public Task<CleanupScanResult> ScanAsync(CancellationToken cancellationToken = default)
        => Task.Run(() => Scan(cancellationToken), cancellationToken);

    private CleanupScanResult Scan(CancellationToken cancellationToken)
    {
        var startedUtc = DateTime.UtcNow;
        var stopwatch = Stopwatch.StartNew();
        var items = new List<CleanupItemInfo>(_targets.Count);

        foreach (var target in _targets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            items.Add(ScanSingleTarget(target, cancellationToken));
        }

        stopwatch.Stop();
        FileLogger.Info($"清理扫描完成：{items.Count} 个目标，耗时 {stopwatch.ElapsedMilliseconds} ms");
        return new CleanupScanResult(items, startedUtc, stopwatch.Elapsed);
    }

    private static CleanupItemInfo ScanSingleTarget(CleanupTarget target, CancellationToken cancellationToken)
    {
        try
        {
            return target.Kind == CleanupTargetKind.RecycleBin
                ? ScanRecycleBin(target)
                : ScanDirectory(target, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            FileLogger.Warn($"扫描 {target.DisplayName} 失败：{ex.Message}", ex);
            return new CleanupItemInfo(
                target.Id, target.DisplayName, target.Path, target.Category,
                0, 0, false, "扫描异常：" + ex.Message, target.Risk);
        }
    }

    private static CleanupItemInfo ScanRecycleBin(CleanupTarget target)
    {
        var info = new NativeMethods.ShQueryRbInfo
        {
            Size = Marshal.SizeOf<NativeMethods.ShQueryRbInfo>()
        };

        var hr = NativeMethods.SHQueryRecycleBin(null, ref info);
        if (hr != 0)
        {
            return new CleanupItemInfo(
                target.Id, target.DisplayName, target.Path, target.Category,
                0, 0, false, $"读取回收站信息失败（HRESULT 0x{hr:X8}）", target.Risk);
        }

        var itemCount = info.ItemCount > int.MaxValue ? int.MaxValue : (int)info.ItemCount;
        var canClean = info.SizeBytes > 0;
        return new CleanupItemInfo(
            target.Id,
            target.DisplayName,
            target.Path,
            target.Category,
            info.SizeBytes,
            itemCount,
            canClean,
            canClean ? null : "回收站为空",
            target.Risk);
    }

    private static CleanupItemInfo ScanDirectory(CleanupTarget target, CancellationToken cancellationToken)
    {
        if (!SafeDirectoryExists(target.Path))
        {
            return new CleanupItemInfo(
                target.Id, target.DisplayName, target.Path, target.Category,
                0, 0, false, "目录不存在", target.Risk);
        }

        try
        {
            // 权限探测：读取一层目录项，权限不足时直接标记为不可清理
            _ = Directory.GetFileSystemEntries(target.Path);
        }
        catch (UnauthorizedAccessException)
        {
            return new CleanupItemInfo(
                target.Id, target.DisplayName, target.Path, target.Category,
                0, 0, false, "权限不足（需要管理员权限），已跳过", target.Risk);
        }
        catch (Exception ex) when (ex is IOException or System.Security.SecurityException)
        {
            return new CleanupItemInfo(
                target.Id, target.DisplayName, target.Path, target.Category,
                0, 0, false, "目录无法访问：" + ex.Message, target.Risk);
        }

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            ReturnSpecialDirectories = false
        };

        long totalBytes = 0;
        var fileCount = 0;

        try
        {
            foreach (var file in Directory.EnumerateFiles(target.Path, "*", options))
            {
                if ((fileCount & 0x7FF) == 0) cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    totalBytes += new FileInfo(file).Length;
                    fileCount++;
                }
                catch
                {
                    // 单个文件信息读取失败（被占用/已删除）不影响整体统计
                }

                if (fileCount >= MaxFilesPerItem) break;
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 部分子目录无法访问：保留已统计结果
            FileLogger.Warn($"扫描 {target.Path} 部分内容失败：{ex.Message}");
        }

        var canClean = totalBytes > 0;
        return new CleanupItemInfo(
            target.Id,
            target.DisplayName,
            target.Path,
            target.Category,
            totalBytes,
            fileCount,
            canClean,
            canClean ? null : "没有可清理的内容",
            target.Risk);
    }

    #endregion

    #region 阶段二：执行（仅处理调用方选中的项）

    /// <summary>执行清理；仅处理 <paramref name="selectedIds"/> 中明确选中的项</summary>
    public Task<CleanupExecutionResult> ExecuteAsync(
        IEnumerable<string> selectedIds,
        CancellationToken cancellationToken = default)
    {
        var idSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (selectedIds is not null)
        {
            foreach (var id in selectedIds)
            {
                if (!string.IsNullOrWhiteSpace(id)) idSet.Add(id);
            }
        }

        return Task.Run(() => Execute(idSet, cancellationToken), cancellationToken);
    }

    private CleanupExecutionResult Execute(HashSet<string> selectedIds, CancellationToken cancellationToken)
    {
        var outcomes = new List<CleanupItemOutcome>();
        long releasedBytes = 0;
        var filesDeleted = 0;
        var failedItems = 0;

        foreach (var target in _targets)
        {
            if (!selectedIds.Contains(target.Id)) continue;
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                if (target.Kind == CleanupTargetKind.RecycleBin)
                {
                    var outcome = EmptyRecycleBin(target);
                    outcomes.Add(outcome);
                    if (outcome.Success)
                    {
                        releasedBytes += outcome.ReleasedBytes;
                    }
                    else
                    {
                        failedItems++;
                    }
                    continue;
                }

                var (bytes, files, failures) = DeleteDirectoryContents(target.Path, cancellationToken);
                var success = failures == 0 || files > 0;
                outcomes.Add(new CleanupItemOutcome(
                    target.Id,
                    target.DisplayName,
                    success,
                    bytes,
                    files,
                    failures == 0 ? null : $"{failures} 个文件/目录被占用或无权限，已跳过"));
                releasedBytes += bytes;
                filesDeleted += files;
                if (!success) failedItems++;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                failedItems++;
                outcomes.Add(new CleanupItemOutcome(target.Id, target.DisplayName, false, 0, 0, ex.Message));
                FileLogger.Error($"清理 {target.DisplayName} 失败", ex);
            }
        }

        FileLogger.Info($"清理执行完成：释放 {releasedBytes / 1024 / 1024} MB，删除 {filesDeleted} 个文件，失败项 {failedItems}");
        return new CleanupExecutionResult(outcomes, releasedBytes, filesDeleted, failedItems);
    }

    private static CleanupItemOutcome EmptyRecycleBin(CleanupTarget target)
    {
        var before = new NativeMethods.ShQueryRbInfo
        {
            Size = Marshal.SizeOf<NativeMethods.ShQueryRbInfo>()
        };
        var queryHr = NativeMethods.SHQueryRecycleBin(null, ref before);
        var bytesBefore = queryHr == 0 ? before.SizeBytes : 0;
        var itemsBefore = queryHr == 0 ? before.ItemCount : 0;

        var flags = NativeMethods.RecycleBinNoConfirmation | NativeMethods.RecycleBinNoProgressUi | NativeMethods.RecycleBinNoSound;
        var hr = NativeMethods.SHEmptyRecycleBin(IntPtr.Zero, null, flags);

        if (hr < 0)
        {
            FileLogger.Warn($"清空回收站失败：HRESULT 0x{hr:X8}");
            return new CleanupItemOutcome(
                target.Id, target.DisplayName, false, 0, 0, $"清空回收站失败（HRESULT 0x{hr:X8}）");
        }

        // 清空后复查实际释放量，避免清空失败或部分失败时误报
        var after = new NativeMethods.ShQueryRbInfo
        {
            Size = Marshal.SizeOf<NativeMethods.ShQueryRbInfo>()
        };
        var afterHr = NativeMethods.SHQueryRecycleBin(null, ref after);
        var actualBytes = afterHr == 0 && after.SizeBytes < bytesBefore
            ? bytesBefore - after.SizeBytes
            : 0;
        var actualItems = afterHr == 0 && after.ItemCount < itemsBefore
            ? itemsBefore - after.ItemCount
            : 0;
        var fileCount = actualItems > int.MaxValue ? int.MaxValue : (int)actualItems;
        return new CleanupItemOutcome(target.Id, target.DisplayName, true, actualBytes, fileCount, null);
    }

    /// <summary>
    /// 删除目录内的全部内容（保留根目录本身）。
    /// 逐文件容错：被占用或无权限的文件计入失败数，不中断整体流程。
    /// </summary>
    private static (long Bytes, int Files, int Failures) DeleteDirectoryContents(
        string root,
        CancellationToken cancellationToken)
    {
        long bytes = 0;
        var files = 0;
        var failures = 0;

        if (!SafeDirectoryExists(root))
        {
            return (0, 0, 1);
        }

        var pendingDirectories = new Stack<string>();
        var visitedDirectories = new List<string>();
        pendingDirectories.Push(root);

        while (pendingDirectories.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var current = pendingDirectories.Pop();
            visitedDirectories.Add(current);

            string[] subDirectories;
            string[] filePaths;
            try
            {
                subDirectories = Directory.GetDirectories(current);
                filePaths = Directory.GetFiles(current);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failures++;
                continue;
            }

            foreach (var filePath in filePaths)
            {
                long length = 0;
                try
                {
                    length = new FileInfo(filePath).Length;
                }
                catch
                {
                    // 无法读取大小时按 0 计，仍尝试删除
                }

                try
                {
                    File.Delete(filePath);
                    bytes += length;
                    files++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    failures++;
                }
            }

            foreach (var subDirectory in subDirectories)
            {
                pendingDirectories.Push(subDirectory);
            }
        }

        // 由深到浅删除已清空的子目录（保留根目录）
        visitedDirectories.Sort((left, right) => right.Length.CompareTo(left.Length));
        foreach (var directory in visitedDirectories)
        {
            if (string.Equals(directory, root, StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                Directory.Delete(directory, recursive: false);
            }
            catch
            {
                // 目录中仍有被占用文件时保留该目录，不影响清理结果统计
            }
        }

        return (bytes, files, failures);
    }

    #endregion

    private static bool SafeDirectoryExists(string path)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(path) && Directory.Exists(path);
        }
        catch
        {
            return false;
        }
    }
}
