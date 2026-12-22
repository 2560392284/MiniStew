namespace MiniStew.Core.Services;

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using MiniStew.Core.Interop;
using MiniStew.Core.Logging;
using MiniStew.Core.Models;

/// <summary>
/// 存储分析器：目录体积聚合、大文件 Top N、重复文件检测、回收站删除。
/// 安全性约定：
/// 1. 一律不遍历系统保护目录（C:\Windows、$Recycle.Bin、System Volume Information 等），
///    跳过符号链接以避免目录环；
/// 2. 无权限目录只计数跳过，不抛异常中断整轮扫描；
/// 3. 删除只走回收站（SHFileOperation + FOF_ALLOWUNDO），永不永久删除，且拒绝删除受保护路径。
/// </summary>
public sealed class StorageAnalyzer
{
    /// <summary>参与重复检测的文件大小上限：超过 500MB 的文件不参与哈希，避免卡死</summary>
    public const long MaxDuplicateHashBytes = 500L * 1024 * 1024;

    /// <summary>大文件默认返回数量</summary>
    public const int DefaultLargeFileCount = 100;

    private const int HashBufferSize = 1024 * 1024;
    private const int ProgressReportInterval = 200;

    private static readonly HashSet<string> ExcludedDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "$Recycle.Bin",
        "System Volume Information",
        "Recovery",
        "$WinREAgent",
        "$Windows.~BT",
        "$Windows.~WS",
        "Config.Msi",
        "MSOCache"
    };

    private static readonly HashSet<string> ExcludedFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "pagefile.sys",
        "hiberfil.sys",
        "swapfile.sys",
        "DumpStack.log",
        "DumpStack.log.tmp"
    };

    /// <summary>禁止删除的受保护目录根（比较时为前缀匹配）</summary>
    private static readonly string[] ProtectedRoots =
    {
        @"C:\Windows",
        @"C:\Program Files",
        @"C:\Program Files (x86)",
        @"C:\ProgramData"
    };

    #region 盘符

    /// <summary>列出当前可用的、已就绪的盘符</summary>
    public static IReadOnlyList<DriveInfo> GetReadyDrives()
    {
        var drives = new List<DriveInfo>();
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (!drive.IsReady) continue;
                    drives.Add(drive);
                }
                catch (Exception ex)
                {
                    FileLogger.Debug("枚举盘符时跳过一项：" + ex.Message);
                }
            }
        }
        catch (Exception ex)
        {
            FileLogger.Warn("枚举盘符失败：" + ex.Message, ex);
        }

        return drives;
    }

    #endregion

    #region 分析入口

    /// <summary>后台线程执行完整分析（目录体积 + 大文件 + 重复文件）</summary>
    public Task<StorageAnalysisResult> AnalyzeAsync(
        string rootPath,
        IProgress<StorageScanProgress>? progress = null,
        int largeFileCount = DefaultLargeFileCount,
        CancellationToken cancellationToken = default)
        => Task.Run(() => Analyze(rootPath, progress, largeFileCount, cancellationToken), cancellationToken);

    /// <summary>
    /// 一次遍历完成三件事：目录体积聚合、大文件候选、重复文件候选分组，然后对候选做 SHA-256 分块哈希。
    /// </summary>
    public StorageAnalysisResult Analyze(
        string rootPath,
        IProgress<StorageScanProgress>? progress = null,
        int largeFileCount = DefaultLargeFileCount,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(rootPath))
            throw new ArgumentException("必须指定要分析的根目录", nameof(rootPath));
        if (largeFileCount <= 0) largeFileCount = DefaultLargeFileCount;

        var root = Path.GetFullPath(rootPath);
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException("目录不存在：" + root);

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var context = new ScanContext(progress, largeFileCount, cancellationToken);
        var directories = new List<DirectorySizeEntry>();

        long totalBytes = 0;
        int totalFiles = 0;
        int skippedDirectories = 0;

        var rootInfo = new DirectoryInfo(root);
        long rootLooseBytes = 0;
        int rootLooseFiles = 0;

        // 1) 根目录散落文件
        context.Report("统计目录大小", root);
        foreach (var file in SafeEnumerateFiles(rootInfo, context))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var size = SafeLength(file);
            if (size < 0) continue;
            rootLooseBytes += size;
            rootLooseFiles++;
            context.RegisterFile(file, size);
        }

        totalBytes += rootLooseBytes;
        totalFiles += rootLooseFiles;
        if (rootLooseFiles > 0)
        {
            directories.Add(new DirectorySizeEntry(root, "（根目录散落文件）", rootLooseBytes, rootLooseFiles));
        }

        // 2) 逐个子目录聚合（顶层目录各自统计后排序）
        foreach (var directory in SafeEnumerateDirectories(rootInfo, context))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (ShouldSkipDirectory(directory, rootInfo)) continue;

            context.Report("统计目录大小", directory.FullName);
            long bytes = 0;
            int files = 0;
            var skipped = 0;
            MeasureDirectory(directory, context, ref bytes, ref files, ref skipped);

            totalBytes += bytes;
            totalFiles += files;
            skippedDirectories += skipped;

            if (files == 0 && bytes == 0) continue;
            directories.Add(new DirectorySizeEntry(directory.FullName, directory.Name, bytes, files));
        }

        directories.Sort((left, right) => right.TotalBytes.CompareTo(left.TotalBytes));

        // 3) 重复文件：同大小分组后做分块 SHA-256
        var duplicateGroups = BuildDuplicateGroups(context, cancellationToken);

        var largeFiles = context.BuildLargeFiles();

        stopwatch.Stop();
        var result = new StorageAnalysisResult(
            root,
            totalBytes,
            totalFiles,
            skippedDirectories,
            directories,
            largeFiles,
            duplicateGroups,
            DateTime.Now,
            stopwatch.Elapsed);

        FileLogger.Info(
            $"存储分析完成：{root} 共 {FormatSize(totalBytes)} / {totalFiles} 个文件，" +
            $"重复组 {duplicateGroups.Count} 个（可释放 {FormatSize(result.DuplicateReclaimableBytes)}），" +
            $"跳过目录 {skippedDirectories} 个，耗时 {stopwatch.ElapsedMilliseconds} ms");

        return result;
    }

    /// <summary>递归统计单个目录的大小；无权限目录计入 skipped 后跳过</summary>
    private void MeasureDirectory(
        DirectoryInfo directory,
        ScanContext context,
        ref long bytes,
        ref int files,
        ref int skipped)
    {
        context.CancellationToken.ThrowIfCancellationRequested();

        if ((SafeAttributes(directory) & FileAttributes.ReparsePoint) != 0)
        {
            skipped++;
            return;
        }

        foreach (var file in SafeEnumerateFiles(directory, context))
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var size = SafeLength(file);
            if (size < 0) continue;
            bytes += size;
            files++;
            context.RegisterFile(file, size);
        }

        foreach (var child in SafeEnumerateDirectories(directory, context))
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (ShouldSkipDirectory(child, directory)) continue;
            if ((SafeAttributes(child) & FileAttributes.ReparsePoint) != 0)
            {
                skipped++;
                continue;
            }

            MeasureDirectory(child, context, ref bytes, ref files, ref skipped);
        }
    }

    #endregion

    #region 重复文件

    private static List<DuplicateFileGroup> BuildDuplicateGroups(ScanContext context, CancellationToken cancellationToken)
    {
        var groups = new List<DuplicateFileGroup>();

        foreach (var pair in context.SizeBuckets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var size = pair.Key;
            var candidates = pair.Value;
            if (candidates.Count < 2) continue;
            if (size <= 0 || size > MaxDuplicateHashBytes) continue;

            context.Report("比对重复文件", candidates[0]);
            var byHash = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var hash = TryComputeSha256(file, cancellationToken);
                if (hash is null) continue;

                if (!byHash.TryGetValue(hash, out var list))
                {
                    list = new List<string>();
                    byHash[hash] = list;
                }

                list.Add(file);
            }

            foreach (var entry in byHash)
            {
                if (entry.Value.Count < 2) continue;
                entry.Value.Sort(StringComparer.OrdinalIgnoreCase);
                groups.Add(new DuplicateFileGroup(entry.Key, size, entry.Value));
            }
        }

        groups.Sort((left, right) => right.ReclaimableBytes.CompareTo(left.ReclaimableBytes));
        return groups;
    }

    /// <summary>分块计算 SHA-256，避免一次性读入大文件占内存</summary>
    private static string? TryComputeSha256(string path, CancellationToken cancellationToken)
    {
        try
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite,
                HashBufferSize,
                FileOptions.SequentialScan);
            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[HashBufferSize];
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                hasher.AppendData(buffer, 0, read);
            }

            return Convert.ToHexString(hasher.GetHashAndReset());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            FileLogger.Debug($"哈希计算跳过 {path}：{ex.Message}");
            return null;
        }
    }

    #endregion

    #region 回收站删除

    /// <summary>后台线程把文件移入回收站（永不永久删除）</summary>
    public Task<RecycleDeleteResult> DeleteToRecycleBinAsync(
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default)
        => Task.Run(() => DeleteToRecycleBin(paths, cancellationToken), cancellationToken);

    /// <summary>把一组文件移入回收站，逐条返回结果</summary>
    public RecycleDeleteResult DeleteToRecycleBin(IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);

        var outcomes = new List<FileDeleteOutcome>(paths.Count);
        long attemptedBytes = 0;

        foreach (var path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(path))
            {
                outcomes.Add(new FileDeleteOutcome(path ?? string.Empty, false, "路径为空"));
                continue;
            }

            long size = 0;
            try
            {
                var info = new FileInfo(path);
                if (info.Exists) size = info.Length;
            }
            catch (Exception ex)
            {
                FileLogger.Debug("读取待删除文件大小失败：" + ex.Message);
            }

            attemptedBytes += size;
            var success = TryRecycle(path, out var error);
            outcomes.Add(new FileDeleteOutcome(path, success, error));
            if (success)
            {
                FileLogger.Info($"已移入回收站：{path}（{FormatSize(size)}）");
            }
            else
            {
                FileLogger.Warn($"移入回收站失败：{path} —— {error}");
            }
        }

        return new RecycleDeleteResult(outcomes, attemptedBytes);
    }

    /// <summary>调用 SHFileOperation + FOF_ALLOWUNDO 把单个文件移入回收站</summary>
    private static bool TryRecycle(string path, out string? error)
    {
        error = null;
        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception ex)
        {
            error = "路径非法：" + ex.Message;
            return false;
        }

        if (!File.Exists(fullPath) && !Directory.Exists(fullPath))
        {
            error = "目标已不存在";
            return false;
        }

        var driveRoot = Path.GetPathRoot(fullPath);
        if (!string.IsNullOrEmpty(driveRoot) &&
            string.Equals(driveRoot.TrimEnd('\\'), fullPath.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
        {
            error = "禁止删除盘符根目录";
            return false;
        }

        foreach (var protectedRoot in ProtectedRoots)
        {
            if (fullPath.StartsWith(protectedRoot + "\\", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(fullPath, protectedRoot, StringComparison.OrdinalIgnoreCase))
            {
                error = "受保护的系统路径，禁止删除";
                return false;
            }
        }

        IntPtr fromBuffer = IntPtr.Zero;
        try
        {
            // SHFileOperation 要求 pFrom 为「双 null 结尾」的字符串
            fromBuffer = Marshal.StringToHGlobalUni(fullPath + "\0");

            var operation = new NativeMethods.ShFileOpStruct
            {
                Window = IntPtr.Zero,
                Function = NativeMethods.FileOpDelete,
                From = fromBuffer,
                To = IntPtr.Zero,
                Flags = (ushort)(NativeMethods.FofAllowUndo |
                                 NativeMethods.FofNoConfirmation |
                                 NativeMethods.FofNoConfirmationMkdir |
                                 NativeMethods.FofNoErrorUi |
                                 NativeMethods.FofSilent),
                AnyOperationsAborted = 0,
                NameMappings = IntPtr.Zero,
                ProgressTitle = null
            };

            var code = NativeMethods.SHFileOperation(ref operation);
            if (code != 0)
            {
                error = "SHFileOperation 返回错误码 0x" + code.ToString("X");
                return false;
            }

            if (operation.AnyOperationsAborted != 0)
            {
                error = "操作被系统中止";
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
        finally
        {
            if (fromBuffer != IntPtr.Zero) Marshal.FreeHGlobal(fromBuffer);
        }
    }

    #endregion

    #region 目录遍历辅助

    private static bool ShouldSkipDirectory(DirectoryInfo directory, DirectoryInfo parent)
    {
        var name = directory.Name;

        foreach (var excluded in ExcludedDirectoryNames)
        {
            if (string.Equals(name, excluded, StringComparison.OrdinalIgnoreCase)) return true;
        }

        // 仅在盘符根目录下排除 Windows 目录，避免误伤用户自建的 Windows 命名的项目目录
        if (string.Equals(name, "Windows", StringComparison.OrdinalIgnoreCase) && IsDriveRoot(parent))
        {
            return true;
        }

        return false;
    }

    private static bool IsDriveRoot(DirectoryInfo? directory)
    {
        if (directory is null) return false;
        var root = directory.Parent;
        return root is null;
    }

    private static bool ShouldSkipFile(FileInfo file)
    {
        foreach (var excluded in ExcludedFileNames)
        {
            if (string.Equals(file.Name, excluded, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    private static List<FileInfo> SafeEnumerateFiles(DirectoryInfo directory, ScanContext context)
    {
        var result = new List<FileInfo>();
        try
        {
            foreach (var file in directory.EnumerateFiles())
            {
                if (ShouldSkipFile(file)) continue;
                result.Add(file);
            }
        }
        catch (UnauthorizedAccessException)
        {
            context.CountSkipped();
        }
        catch (DirectoryNotFoundException)
        {
            context.CountSkipped();
        }
        catch (IOException)
        {
            context.CountSkipped();
        }
        catch (Exception ex)
        {
            FileLogger.Debug($"枚举文件失败 {directory.FullName}：{ex.Message}");
            context.CountSkipped();
        }

        return result;
    }

    private static List<DirectoryInfo> SafeEnumerateDirectories(DirectoryInfo directory, ScanContext context)
    {
        var result = new List<DirectoryInfo>();
        try
        {
            foreach (var child in directory.EnumerateDirectories())
            {
                result.Add(child);
            }
        }
        catch (UnauthorizedAccessException)
        {
            context.CountSkipped();
        }
        catch (DirectoryNotFoundException)
        {
            context.CountSkipped();
        }
        catch (IOException)
        {
            context.CountSkipped();
        }
        catch (Exception ex)
        {
            FileLogger.Debug($"枚举子目录失败 {directory.FullName}：{ex.Message}");
            context.CountSkipped();
        }

        return result;
    }

    private static FileAttributes SafeAttributes(DirectoryInfo directory)
    {
        try
        {
            return directory.Attributes;
        }
        catch (Exception ex)
        {
            FileLogger.Debug($"读取目录属性失败 {directory.FullName}：{ex.Message}");
            return FileAttributes.Normal;
        }
    }

    private static long SafeLength(FileInfo file)
    {
        try
        {
            return file.Length;
        }
        catch (Exception ex)
        {
            FileLogger.Debug($"读取文件大小失败 {file.FullName}：{ex.Message}");
            return -1;
        }
    }

    /// <summary>把字节数格式化为易读文本</summary>
    public static string FormatSize(long bytes)
    {
        if (bytes < 0) return "0 B";
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double value = bytes;
        int index = 0;
        while (value >= 1024 && index < units.Length - 1)
        {
            value /= 1024;
            index++;
        }

        return index == 0 ? $"{bytes} B" : $"{value:F2} {units[index]}";
    }

    #endregion

    /// <summary>单轮扫描的累积状态（目录大小、大文件候选、同大小分组、跳过计数）</summary>
    private sealed class ScanContext
    {
        private readonly IProgress<StorageScanProgress>? _progress;
        private readonly List<(string Path, long Size, DateTime ModifiedUtc)> _largeCandidates = new();
        private readonly int _largeFileLimit;
        private int _reportCounter;
        private long _scannedBytes;
        private int _skippedDirectories;

        public ScanContext(IProgress<StorageScanProgress>? progress, int largeFileLimit, CancellationToken cancellationToken)
        {
            _progress = progress;
            _largeFileLimit = largeFileLimit;
            CancellationToken = cancellationToken;
        }

        public CancellationToken CancellationToken { get; }

        /// <summary>文件大小 → 具备相同大小的文件路径（用于第二阶段哈希比对）</summary>
        public Dictionary<long, List<string>> SizeBuckets { get; } = new();

        public int ScannedFiles { get; private set; }

        public void CountSkipped() => _skippedDirectories++;

        public void Report(string phase, string currentPath)
            => _progress?.Report(new StorageScanProgress(phase, currentPath, ScannedFiles, _scannedBytes));

        /// <summary>登记一个已统计的文件：更新大文件候选与同大小分组</summary>
        public void RegisterFile(FileInfo file, long size)
        {
            ScannedFiles++;
            _scannedBytes += size;

            if (size <= 0) return;

            // 大文件候选
            _largeCandidates.Add((file.FullName, size, SafeLastWrite(file)));
            if (_largeCandidates.Count > _largeFileLimit * 8)
            {
                TrimLargeCandidates();
            }

            // 重复文件候选：仅收集不超过 500MB 的文件
            if (size > MaxDuplicateHashBytes) return;
            if (!SizeBuckets.TryGetValue(size, out var list))
            {
                list = new List<string>(1);
                SizeBuckets[size] = list;
            }

            list.Add(file.FullName);

            if (++_reportCounter % ProgressReportInterval == 0)
            {
                Report("扫描文件", file.DirectoryName ?? file.FullName);
            }
        }

        public List<LargeFileEntry> BuildLargeFiles()
        {
            _largeCandidates.Sort((left, right) => right.Size.CompareTo(left.Size));
            var result = new List<LargeFileEntry>();
            var limit = Math.Min(_largeFileLimit, _largeCandidates.Count);
            for (var index = 0; index < limit; index++)
            {
                var candidate = _largeCandidates[index];
                result.Add(new LargeFileEntry(candidate.Path, candidate.Size, candidate.ModifiedUtc));
            }

            return result;
        }

        private void TrimLargeCandidates()
        {
            _largeCandidates.Sort((left, right) => right.Size.CompareTo(left.Size));
            if (_largeCandidates.Count > _largeFileLimit)
            {
                _largeCandidates.RemoveRange(_largeFileLimit, _largeCandidates.Count - _largeFileLimit);
            }
        }

        private static DateTime SafeLastWrite(FileInfo file)
        {
            try
            {
                return file.LastWriteTimeUtc;
            }
            catch (Exception ex)
            {
                FileLogger.Debug("读取文件修改时间失败：" + ex.Message);
                return DateTime.MinValue;
            }
        }
    }
}
