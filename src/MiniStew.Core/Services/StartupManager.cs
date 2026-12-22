namespace MiniStew.Core.Services;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.Win32;
using MiniStew.Core.Logging;
using MiniStew.Core.Models;

/// <summary>
/// 启动项管理器。
/// 设计原则：
/// 1. 采集阶段严格只读，不做任何写入；
/// 2. 禁用一律采用「移动」而非「删除」：注册表项移动到 MiniStew 自己的备份键
///    （HKCU\Software\MiniStew\DisabledStartup\&lt;位置&gt;），启动文件夹项移动到
///    %LocalAppData%\MiniStew\DisabledStartup\&lt;user|common&gt;，计划任务用 ChangeState 切换；
/// 3. 每一项都可通过备份位置完整还原，并提供 RestoreAll 一次性恢复全部；
/// 4. 权限不足或系统级项目标记为不可操作并给出原因，绝不抛异常中断整轮采集。
/// </summary>
public sealed class StartupManager
{
    private const string RunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunOnceSubKey = @"Software\Microsoft\Windows\CurrentVersion\RunOnce";

    /// <summary>MiniStew 的禁用项备份键根路径（固定放在 HKCU，写入不需要管理员权限）</summary>
    private const string BackupRegistryRoot = @"Software\MiniStew\DisabledStartup";

    /// <summary>注册表备份中记录原值类型的后缀标记</summary>
    private const string ValueKindSuffix = "#kind";

    private const string KindString = "String";
    private const string KindExpandString = "ExpandString";

    /// <summary>计划任务枚举上限，防止个别机器任务过多导致启动项页面过慢</summary>
    private const int MaxScheduledTasks = 80;

    private const int SchtasksQueryTimeoutMs = 40000;
    private const int SchtasksChangeTimeoutMs = 15000;

    private readonly string _backupRootDirectory;
    private readonly string _taskManifestPath;

    public StartupManager()
    {
        _backupRootDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MiniStew",
            "DisabledStartup");
        _taskManifestPath = Path.Combine(_backupRootDirectory, "disabled-tasks.txt");
    }

    /// <summary>启动文件夹项与计划任务清单的备份根目录</summary>
    public string BackupRootDirectory => _backupRootDirectory;

    #region 注册表位置定义

    /// <summary>一个需要采集的注册表启动项位置</summary>
    private sealed record RegistryLocation(
        string Key,
        RegistryHive Hive,
        RegistryView View,
        string SubKey,
        StartupSourceKind Source,
        bool MachineLevel,
        string Label);

    private static readonly RegistryLocation[] RegistryLocations =
    {
        new(
            "HKCU_Run",
            RegistryHive.CurrentUser,
            RegistryView.Registry64,
            RunSubKey,
            StartupSourceKind.RegistryRun,
            false,
            @"HKCU\Software\Microsoft\Windows\CurrentVersion\Run"),
        new(
            "HKCU_RunOnce",
            RegistryHive.CurrentUser,
            RegistryView.Registry64,
            RunOnceSubKey,
            StartupSourceKind.RegistryRunOnce,
            false,
            @"HKCU\Software\Microsoft\Windows\CurrentVersion\RunOnce"),
        new(
            "HKLM_Run",
            RegistryHive.LocalMachine,
            RegistryView.Registry64,
            RunSubKey,
            StartupSourceKind.RegistryRun,
            true,
            @"HKLM\Software\Microsoft\Windows\CurrentVersion\Run"),
        new(
            "HKLM_RunOnce",
            RegistryHive.LocalMachine,
            RegistryView.Registry64,
            RunOnceSubKey,
            StartupSourceKind.RegistryRunOnce,
            true,
            @"HKLM\Software\Microsoft\Windows\CurrentVersion\RunOnce"),
        new(
            "HKLM_Run32",
            RegistryHive.LocalMachine,
            RegistryView.Registry32,
            RunSubKey,
            StartupSourceKind.RegistryRunWow6432,
            true,
            @"HKLM\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run"),
        new(
            "HKLM_RunOnce32",
            RegistryHive.LocalMachine,
            RegistryView.Registry32,
            RunOnceSubKey,
            StartupSourceKind.RegistryRunOnceWow6432,
            true,
            @"HKLM\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\RunOnce")
    };

    private static RegistryLocation? FindLocation(string key)
    {
        foreach (var location in RegistryLocations)
        {
            if (string.Equals(location.Key, key, StringComparison.Ordinal)) return location;
        }

        return null;
    }

    #endregion

    #region 采集

    /// <summary>
    /// 采集全部启动项（后台线程执行，UI 不冻结）。
    /// </summary>
    public Task<StartupEnumerationResult> EnumerateAsync(CancellationToken cancellationToken = default)
        => Task.Run(() => Enumerate(cancellationToken), cancellationToken);

    /// <summary>
    /// 同步采集全部启动项：注册表 6 个位置 + 用户/公共启动文件夹 + 计划任务，
    /// 并补充展示「已禁用」的备份项（便于逐项恢复）。
    /// </summary>
    public StartupEnumerationResult Enumerate(CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();
        var items = new List<StartupItem>();
        var warnings = new List<string>();
        var machineWritable = CanWriteMachineRun();

        foreach (var location in RegistryLocations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                CollectRegistryLocation(location, machineWritable, items);
            }
            catch (Exception ex)
            {
                FileLogger.Warn($"采集启动项 {location.Label} 失败：{ex.Message}", ex);
                warnings.Add($"{location.Label} 采集失败：{ex.Message}");
            }
        }

        CollectStartupFolder(StartupSourceKind.StartupFolderUser, items, warnings);
        cancellationToken.ThrowIfCancellationRequested();
        CollectStartupFolder(StartupSourceKind.StartupFolderCommon, items, warnings);

        CollectBackupRegistryItems(items, warnings);
        CollectBackupFolderItems(items, warnings);
        CollectScheduledTasks(items, warnings, cancellationToken);

        stopwatch.Stop();
        FileLogger.Info(
            $"启动项采集完成：共 {items.Count} 项（启用 {CountEnabled(items)} 项，禁用备份可见），耗时 {stopwatch.ElapsedMilliseconds} ms");

        return new StartupEnumerationResult(items, DateTime.Now, stopwatch.Elapsed, warnings);
    }

    private static int CountEnabled(List<StartupItem> items)
    {
        int count = 0;
        foreach (var item in items)
        {
            if (item.IsEnabled) count++;
        }

        return count;
    }

    private static void CollectRegistryLocation(
        RegistryLocation location,
        bool machineWritable,
        List<StartupItem> items)
    {
        using var baseKey = RegistryKey.OpenBaseKey(location.Hive, location.View);
        using var runKey = baseKey.OpenSubKey(location.SubKey, writable: false);
        if (runKey is null) return;

        bool canToggle = !location.MachineLevel || machineWritable;
        string? blockReason = canToggle ? null : "需要以管理员身份运行 MiniStew 才能修改 HKLM 启动项";

        foreach (var rawName in runKey.GetValueNames())
        {
            if (string.IsNullOrWhiteSpace(rawName)) continue;
            if (rawName.EndsWith(ValueKindSuffix, StringComparison.Ordinal)) continue;

            var command = ReadCommand(runKey, rawName);
            items.Add(new StartupItem(
                Id: $"{location.Key}|{rawName}",
                Name: rawName,
                Source: location.Source,
                SourceLabel: location.Label,
                Command: command,
                Publisher: ResolvePublisher(command),
                IsEnabled: true,
                CanToggle: canToggle,
                BlockReason: blockReason,
                BackupLocation: null));
        }
    }

    /// <summary>读取注册表值并统一为字符串（兼容 REG_SZ / REG_EXPAND_SZ / 其他类型）</summary>
    private static string ReadCommand(RegistryKey key, string name)
    {
        try
        {
            var value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            return value switch
            {
                null => string.Empty,
                string text => text,
                string[] parts => string.Join(" ", parts),
                _ => value.ToString() ?? string.Empty
            };
        }
        catch (Exception ex)
        {
            FileLogger.Warn($"读取注册表值 {name} 失败：{ex.Message}");
            return string.Empty;
        }
    }

    private void CollectStartupFolder(StartupSourceKind kind, List<StartupItem> items, List<string> warnings)
    {
        try
        {
            var folder = GetStartupFolderPath(kind);
            if (folder is null || !Directory.Exists(folder))
            {
                warnings.Add($"{DescribeFolder(kind)} 不存在，已跳过");
                return;
            }

            var canToggle = kind == StartupSourceKind.StartupFolderUser || CanWriteFolder(folder);
            string? blockReason = canToggle ? null : "需要以管理员身份运行 MiniStew 才能修改公共启动文件夹";

            foreach (var file in Directory.EnumerateFiles(folder))
            {
                var fileName = Path.GetFileName(file);
                if (string.Equals(fileName, "desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                if (fileName.EndsWith(".ministew.txt", StringComparison.OrdinalIgnoreCase)) continue;

                items.Add(new StartupItem(
                    Id: $"{FolderKeyPrefix(kind)}|{fileName}",
                    Name: fileName,
                    Source: kind,
                    SourceLabel: $"{DescribeFolder(kind)}（{folder}）",
                    Command: file,
                    Publisher: ResolvePublisherFromLink(file),
                    IsEnabled: true,
                    CanToggle: canToggle,
                    BlockReason: blockReason,
                    BackupLocation: null));
            }
        }
        catch (Exception ex)
        {
            FileLogger.Warn($"采集 {DescribeFolder(kind)} 失败：{ex.Message}", ex);
            warnings.Add($"{DescribeFolder(kind)} 采集失败：{ex.Message}");
        }
    }

    /// <summary>把 MiniStew 备份键中已禁用的注册表项也还原到列表中，状态标记为未启用</summary>
    private void CollectBackupRegistryItems(List<StartupItem> items, List<string> warnings)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            using var backupRoot = baseKey.OpenSubKey(BackupRegistryRoot, writable: false);
            if (backupRoot is null) return;

            foreach (var locationKey in backupRoot.GetSubKeyNames())
            {
                var location = FindLocation(locationKey);
                if (location is null)
                {
                    warnings.Add($"备份键中存在未知来源 {locationKey}，已跳过");
                    continue;
                }

                using var backupKey = backupRoot.OpenSubKey(locationKey, writable: false);
                if (backupKey is null) continue;

                foreach (var rawName in backupKey.GetValueNames())
                {
                    if (string.IsNullOrWhiteSpace(rawName)) continue;
                    if (rawName.EndsWith(ValueKindSuffix, StringComparison.Ordinal)) continue;

                    var command = ReadCommand(backupKey, rawName);
                    items.Add(new StartupItem(
                        Id: $"{location.Key}|{rawName}",
                        Name: rawName,
                        Source: location.Source,
                        SourceLabel: location.Label + "（已禁用）",
                        Command: command,
                        Publisher: ResolvePublisher(command),
                        IsEnabled: false,
                        CanToggle: true,
                        BlockReason: null,
                        BackupLocation: $@"HKEY_CURRENT_USER\{BackupRegistryRoot}\{locationKey}"));
                }
            }
        }
        catch (Exception ex)
        {
            FileLogger.Warn($"读取启动项备份键失败：{ex.Message}", ex);
            warnings.Add("读取 MiniStew 启动项备份键失败：" + ex.Message);
        }
    }

    /// <summary>把备份目录中已禁用的启动文件夹项还原到列表中</summary>
    private void CollectBackupFolderItems(List<StartupItem> items, List<string> warnings)
    {
        foreach (var kind in new[] { StartupSourceKind.StartupFolderUser, StartupSourceKind.StartupFolderCommon })
        {
            try
            {
                var backupFolder = GetBackupFolder(kind);
                if (backupFolder is null || !Directory.Exists(backupFolder)) continue;

                foreach (var file in Directory.EnumerateFiles(backupFolder))
                {
                    if (file.EndsWith(".ministew.txt", StringComparison.OrdinalIgnoreCase)) continue;

                    var fileName = Path.GetFileName(file);
                    var originalPath = ReadSidecar(file);
                    items.Add(new StartupItem(
                        Id: $"{FolderKeyPrefix(kind)}|{fileName}",
                        Name: fileName,
                        Source: kind,
                        SourceLabel: $"{DescribeFolder(kind)}（已禁用，已移至 MiniStew 备份目录）",
                        Command: originalPath ?? file,
                        Publisher: ResolvePublisherFromLink(originalPath ?? file),
                        IsEnabled: false,
                        CanToggle: true,
                        BlockReason: null,
                        BackupLocation: backupFolder));
                }
            }
            catch (Exception ex)
            {
                FileLogger.Warn($"读取 {DescribeFolder(kind)} 备份目录失败：{ex.Message}", ex);
                warnings.Add($"{DescribeFolder(kind)} 备份目录读取失败：{ex.Message}");
            }
        }
    }

    #endregion

    #region 计划任务采集（schtasks XML，字段为英文，不受系统语言影响）

    private void CollectScheduledTasks(List<StartupItem> items, List<string> warnings, CancellationToken cancellationToken)
    {
        try
        {
            var document = QueryScheduledTasksXml();
            if (document is null)
            {
                warnings.Add("计划任务枚举失败：schtasks 未返回可解析的 XML");
                return;
            }

            XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var collected = 0;
            var truncated = false;

            foreach (var task in document.Descendants(ns + "Task"))
            {
                cancellationToken.ThrowIfCancellationRequested();

                var registration = task.Element(ns + "RegistrationInfo");
                var uri = (string?)registration?.Element(ns + "URI");
                if (string.IsNullOrWhiteSpace(uri)) continue;
                if (uri.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase)) continue;

                var settingsEnabled = (string?)task.Element(ns + "Settings")?.Element(ns + "Enabled");
                var enabled = !string.Equals(settingsEnabled, "false", StringComparison.OrdinalIgnoreCase);
                if (!enabled) continue;

                if (!seen.Add(uri)) continue;

                if (collected >= MaxScheduledTasks)
                {
                    truncated = true;
                    continue;
                }

                var author = (string?)registration?.Element(ns + "Author");
                var exec = task.Element(ns + "Actions")?.Element(ns + "Exec");
                var command = (string?)exec?.Element(ns + "Command") ?? string.Empty;
                var arguments = (string?)exec?.Element(ns + "Arguments");
                var fullCommand = string.IsNullOrWhiteSpace(arguments) ? command : command + " " + arguments;

                items.Add(new StartupItem(
                    Id: $"TASK|{uri}",
                    Name: uri,
                    Source: StartupSourceKind.ScheduledTask,
                    SourceLabel: "计划任务（用户级）",
                    Command: fullCommand.Trim(),
                    Publisher: string.IsNullOrWhiteSpace(author) ? null : author.Trim(),
                    IsEnabled: true,
                    CanToggle: true,
                    BlockReason: null,
                    BackupLocation: null));

                collected++;
            }

            if (truncated)
            {
                warnings.Add($"计划任务数量超过 {MaxScheduledTasks} 个，仅展示前 {MaxScheduledTasks} 个");
            }

            foreach (var disabledTask in ReadDisabledTaskManifest())
            {
                items.Add(new StartupItem(
                    Id: $"TASK|{disabledTask}",
                    Name: disabledTask,
                    Source: StartupSourceKind.ScheduledTask,
                    SourceLabel: "计划任务（已禁用）",
                    Command: string.Empty,
                    Publisher: null,
                    IsEnabled: false,
                    CanToggle: true,
                    BlockReason: null,
                    BackupLocation: _taskManifestPath));
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            FileLogger.Warn($"计划任务采集失败：{ex.Message}", ex);
            warnings.Add("计划任务采集失败：" + ex.Message);
        }
    }

    private static XDocument? QueryScheduledTasksXml()
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = "/Query /XML ONE",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = Process.Start(startInfo);
            if (process is null) return null;

            // 重定向时 schtasks 使用系统 ANSI 代码页输出，不能直接交给 XmlReader 按 UTF-8 解析，
            // 必须先完整取回字节流、按 BOM/UTF-8/ACP 智能解码，再解析字符串。
            using var buffer = new MemoryStream(256 * 1024);
            var readTask = process.StandardOutput.BaseStream.CopyToAsync(buffer);
            var errorText = process.StandardError.ReadToEnd();
            readTask.GetAwaiter().GetResult();

            if (!process.WaitForExit(SchtasksQueryTimeoutMs))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (Exception ex)
                {
                    FileLogger.Warn("终止 schtasks 查询进程失败：" + ex.Message);
                }
            }

            if (buffer.Length == 0)
            {
                if (!string.IsNullOrWhiteSpace(errorText))
                {
                    FileLogger.Warn("schtasks 无标准输出，错误信息：" + errorText.Trim());
                }

                return null;
            }

            var text = MiniStew.Core.Interop.NativeMethods.DecodeExternalOutput(buffer.ToArray());
            text = StripXmlDeclaration(text);
            if (string.IsNullOrWhiteSpace(text)) return null;

            return XDocument.Parse(text, LoadOptions.None);
        }
        catch (Exception ex)
        {
            FileLogger.Warn($"执行 schtasks /Query /XML 失败：{ex.Message}", ex);
            return null;
        }
    }

    /// <summary>
    /// 去掉 XML 声明。schtasks 在不同系统上可能声明 encoding="UTF-16"，而我们已经解码成字符串，
    /// 保留声明会让 XDocument.Parse 按声明的编码重新解码而报错。
    /// </summary>
    private static string StripXmlDeclaration(string text)
    {
        var trimmed = text.TrimStart();
        if (!trimmed.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase)) return text;

        var end = trimmed.IndexOf("?>", StringComparison.Ordinal);
        if (end < 0) return text;

        return trimmed[(end + 2)..].TrimStart();
    }

    #endregion

    #region 禁用 / 启用

    /// <summary>
    /// 批量设置启用状态。禁用 = 移动到 MiniStew 备份位置；启用 = 从备份位置还原。
    /// 单条失败只记录在结果里，不影响其它条目。
    /// </summary>
    public Task<StartupToggleResult> SetEnabledAsync(
        IReadOnlyList<string> ids,
        bool enable,
        CancellationToken cancellationToken = default)
        => Task.Run(() => SetEnabled(ids, enable, cancellationToken), cancellationToken);

    /// <summary>同步版本：批量设置启用状态</summary>
    public StartupToggleResult SetEnabled(IReadOnlyList<string> ids, bool enable, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ids);

        var outcomes = new List<StartupToggleOutcome>(ids.Count);
        foreach (var id in ids)
        {
            cancellationToken.ThrowIfCancellationRequested();
            outcomes.Add(ToggleOne(id, enable));
        }

        FileLogger.Info($"启动项{(enable ? "启用" : "禁用")}完成：成功 {outcomes.Count - CountFailed(outcomes)} 项，失败 {CountFailed(outcomes)} 项");
        return new StartupToggleResult(outcomes);
    }

    private static int CountFailed(List<StartupToggleOutcome> outcomes)
    {
        int count = 0;
        foreach (var outcome in outcomes)
        {
            if (!outcome.Success) count++;
        }

        return count;
    }

    /// <summary>逐项恢复全部备份（注册表备份键 + 启动文件夹备份目录 + 计划任务清单）</summary>
    public Task<StartupToggleResult> RestoreAllAsync(CancellationToken cancellationToken = default)
        => Task.Run(() => RestoreAll(cancellationToken), cancellationToken);

    /// <summary>同步恢复全部备份</summary>
    public StartupToggleResult RestoreAll(CancellationToken cancellationToken = default)
    {
        var outcomes = new List<StartupToggleOutcome>();

        // 1. 注册表备份键
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            using var backupRoot = baseKey.OpenSubKey(BackupRegistryRoot, writable: false);
            if (backupRoot is not null)
            {
                foreach (var locationKey in backupRoot.GetSubKeyNames())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    using var backupKey = backupRoot.OpenSubKey(locationKey, writable: false);
                    if (backupKey is null) continue;

                    foreach (var rawName in backupKey.GetValueNames())
                    {
                        if (string.IsNullOrWhiteSpace(rawName)) continue;
                        if (rawName.EndsWith(ValueKindSuffix, StringComparison.Ordinal)) continue;
                        outcomes.Add(ToggleOne($"{locationKey}|{rawName}", enable: true));
                    }
                }
            }
        }
        catch (Exception ex)
        {
            FileLogger.Error("恢复注册表启动项备份失败", ex);
            outcomes.Add(new StartupToggleOutcome("RESTORE_REGISTRY", "注册表启动项备份", false, false, ex.Message));
        }

        // 2. 启动文件夹备份目录
        foreach (var kind in new[] { StartupSourceKind.StartupFolderUser, StartupSourceKind.StartupFolderCommon })
        {
            try
            {
                var backupFolder = GetBackupFolder(kind);
                if (backupFolder is null || !Directory.Exists(backupFolder)) continue;

                foreach (var file in Directory.EnumerateFiles(backupFolder))
                {
                    if (file.EndsWith(".ministew.txt", StringComparison.OrdinalIgnoreCase)) continue;
                    outcomes.Add(ToggleOne($"{FolderKeyPrefix(kind)}|{Path.GetFileName(file)}", enable: true));
                }
            }
            catch (Exception ex)
            {
                FileLogger.Error($"恢复 {DescribeFolder(kind)} 备份失败", ex);
                outcomes.Add(new StartupToggleOutcome($"RESTORE_{kind}", DescribeFolder(kind) + "备份", false, false, ex.Message));
            }
        }

        // 3. 计划任务清单
        foreach (var taskName in ReadDisabledTaskManifest())
        {
            outcomes.Add(ToggleOne($"TASK|{taskName}", enable: true));
        }

        FileLogger.Info($"启动项全部恢复完成：成功 {outcomes.Count - CountFailed(outcomes)} 项，失败 {CountFailed(outcomes)} 项");
        return new StartupToggleResult(outcomes);
    }

    private StartupToggleOutcome ToggleOne(string id, bool enable)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(id))
                return new StartupToggleOutcome(id ?? string.Empty, string.Empty, false, !enable, "启动项标识为空");

            var separator = id.IndexOf('|');
            if (separator <= 0)
                return new StartupToggleOutcome(id, id, false, !enable, "无法解析启动项标识");

            var prefix = id[..separator];
            var name = id[(separator + 1)..];

            if (prefix == "TASK")
            {
                return enable ? EnableScheduledTask(name) : DisableScheduledTask(name);
            }

            if (prefix is "FOLDER_USER" or "FOLDER_COMMON")
            {
                var kind = prefix == "FOLDER_USER"
                    ? StartupSourceKind.StartupFolderUser
                    : StartupSourceKind.StartupFolderCommon;
                return enable ? EnableFolderItem(kind, name) : DisableFolderItem(kind, name);
            }

            var location = FindLocation(prefix);
            if (location is null)
                return new StartupToggleOutcome(id, name, false, !enable, $"未知的启动项来源：{prefix}");

            return enable ? EnableRegistryItem(location, name) : DisableRegistryItem(location, name);
        }
        catch (UnauthorizedAccessException ex)
        {
            FileLogger.Warn($"启动项 {id} 操作权限不足：{ex.Message}");
            return new StartupToggleOutcome(id, id, false, !enable, "权限不足：请以管理员身份运行 MiniStew 后重试");
        }
        catch (Exception ex)
        {
            FileLogger.Error($"启动项 {id} 操作失败", ex);
            return new StartupToggleOutcome(id, id, false, !enable, ex.Message);
        }
    }

    private static StartupToggleOutcome DisableRegistryItem(RegistryLocation location, string name)
    {
        using var baseKey = RegistryKey.OpenBaseKey(location.Hive, location.View);
        using var sourceKey = baseKey.OpenSubKey(location.SubKey, writable: true)
                              ?? throw new InvalidOperationException("注册表启动项键不存在：" + location.Label);

        var value = sourceKey.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (value is null)
            throw new InvalidOperationException("启动项已不存在，可能刚被其它程序移除");

        var kind = sourceKey.GetValueKind(name);
        var kindText = kind == RegistryValueKind.ExpandString ? KindExpandString : KindString;

        using var backupRoot = CreateBackupRegistryRoot();
        using (var backupKey = backupRoot.CreateSubKey(location.Key, writable: true)
                               ?? throw new InvalidOperationException("无法创建备份注册表键"))
        {
            backupKey.SetValue(name, value, RegistryValueKind.String);
            backupKey.SetValue(name + ValueKindSuffix, kindText, RegistryValueKind.String);
        }

        sourceKey.DeleteValue(name, throwOnMissingValue: false);
        FileLogger.Info($"已禁用启动项 {name}（{location.Label}），备份于 HKCU\\{BackupRegistryRoot}\\{location.Key}");
        return new StartupToggleOutcome($"{location.Key}|{name}", name, true, false, null);
    }

    private static StartupToggleOutcome EnableRegistryItem(RegistryLocation location, string name)
    {
        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
        using var backupRoot = baseKey.OpenSubKey(BackupRegistryRoot, writable: true)
                               ?? throw new InvalidOperationException("MiniStew 启动项备份键不存在");

        using var backupKey = backupRoot.OpenSubKey(location.Key, writable: true)
                              ?? throw new InvalidOperationException("该启动项在备份中不存在：" + name);

        var value = backupKey.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames)
                    ?? throw new InvalidOperationException("备份中找不到启动项数据：" + name);
        var kindText = backupKey.GetValue(name + ValueKindSuffix) as string ?? KindString;
        var valueKind = string.Equals(kindText, KindExpandString, StringComparison.Ordinal)
            ? RegistryValueKind.ExpandString
            : RegistryValueKind.String;

        using var targetBase = RegistryKey.OpenBaseKey(location.Hive, location.View);
        using var targetKey = targetBase.OpenSubKey(location.SubKey, writable: true)
                              ?? targetBase.CreateSubKey(location.SubKey, writable: true)
                              ?? throw new InvalidOperationException("无法打开目标注册表键：" + location.Label);

        targetKey.SetValue(name, value, valueKind);
        backupKey.DeleteValue(name, throwOnMissingValue: false);
        backupKey.DeleteValue(name + ValueKindSuffix, throwOnMissingValue: false);

        // 恢复后若该位置备份键已空，顺手清理，避免残留空键干扰后续判断
        if (backupKey.ValueCount == 0 && backupKey.SubKeyCount == 0)
        {
            backupKey.Dispose();
            backupRoot.DeleteSubKey(location.Key, throwOnMissingSubKey: false);
        }

        FileLogger.Info($"已恢复启动项 {name}（{location.Label}）");
        return new StartupToggleOutcome($"{location.Key}|{name}", name, true, true, null);
    }

    private StartupToggleOutcome DisableFolderItem(StartupSourceKind kind, string fileName)
    {
        var folder = GetStartupFolderPath(kind)
                     ?? throw new InvalidOperationException(DescribeFolder(kind) + " 路径不可用");
        var sourcePath = Path.Combine(folder, fileName);
        if (!File.Exists(sourcePath))
            throw new FileNotFoundException("启动文件夹中找不到该文件", sourcePath);

        var backupFolder = GetBackupFolder(kind)
                           ?? throw new InvalidOperationException("备份目录不可用");
        Directory.CreateDirectory(backupFolder);

        var targetPath = MakeUniquePath(backupFolder, fileName);
        File.Move(sourcePath, targetPath);

        // 侧车文件记录原始路径，供逐项恢复使用（纯文本，AOT 友好，不依赖 JSON 反射）
        File.WriteAllText(targetPath + ".ministew.txt", sourcePath, Encoding.UTF8);
        FileLogger.Info($"已禁用启动文件夹项 {fileName}，备份于 {targetPath}");
        return new StartupToggleOutcome($"{FolderKeyPrefix(kind)}|{fileName}", fileName, true, false, null);
    }

    private StartupToggleOutcome EnableFolderItem(StartupSourceKind kind, string fileName)
    {
        var backupFolder = GetBackupFolder(kind)
                           ?? throw new InvalidOperationException("备份目录不可用");
        var backupPath = Path.Combine(backupFolder, fileName);
        if (!File.Exists(backupPath))
            throw new FileNotFoundException("备份目录中找不到该文件", backupPath);

        var originalPath = ReadSidecar(backupPath)
                           ?? Path.Combine(GetStartupFolderPath(kind) ?? backupFolder, fileName);

        var targetFolder = Path.GetDirectoryName(originalPath);
        if (!string.IsNullOrEmpty(targetFolder)) Directory.CreateDirectory(targetFolder);

        var targetPath = MakeUniquePath(targetFolder ?? backupFolder, Path.GetFileName(originalPath));
        File.Move(backupPath, targetPath);

        try
        {
            var sidecar = backupPath + ".ministew.txt";
            if (File.Exists(sidecar)) File.Delete(sidecar);
        }
        catch (Exception ex)
        {
            FileLogger.Warn("删除启动项备份侧车文件失败：" + ex.Message, ex);
        }

        FileLogger.Info($"已恢复启动文件夹项 {fileName} 到 {targetPath}");
        return new StartupToggleOutcome($"{FolderKeyPrefix(kind)}|{fileName}", fileName, true, true, null);
    }

    private StartupToggleOutcome DisableScheduledTask(string taskName)
    {
        var exitCode = RunSchtasks($"/Change /TN \"{taskName}\" /DISABLE", SchtasksChangeTimeoutMs);
        if (exitCode != 0)
            throw new InvalidOperationException($"schtasks 禁用任务失败，退出码 {exitCode}（可能需要管理员权限）");

        AppendDisabledTask(taskName);
        FileLogger.Info($"已禁用计划任务 {taskName}");
        return new StartupToggleOutcome($"TASK|{taskName}", taskName, true, false, null);
    }

    private StartupToggleOutcome EnableScheduledTask(string taskName)
    {
        var exitCode = RunSchtasks($"/Change /TN \"{taskName}\" /ENABLE", SchtasksChangeTimeoutMs);
        if (exitCode != 0)
            throw new InvalidOperationException($"schtasks 启用任务失败，退出码 {exitCode}（可能需要管理员权限）");

        RemoveDisabledTask(taskName);
        FileLogger.Info($"已启用计划任务 {taskName}");
        return new StartupToggleOutcome($"TASK|{taskName}", taskName, true, true, null);
    }

    private static int RunSchtasks(string arguments, int timeoutMilliseconds)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "schtasks.exe",
            Arguments = arguments,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(startInfo);
        if (process is null) return -1;

        process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();

        if (!process.WaitForExit(timeoutMilliseconds))
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (Exception ex)
            {
                FileLogger.Warn("终止 schtasks 进程失败：" + ex.Message);
            }

            return -1;
        }

        return process.ExitCode;
    }

    #endregion

    #region 辅助

    private static RegistryKey CreateBackupRegistryRoot()
    {
        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
        return baseKey.CreateSubKey(BackupRegistryRoot, writable: true)
               ?? throw new InvalidOperationException("无法创建 MiniStew 启动项备份键");
    }

    /// <summary>探测当前进程能否写入 HKLM 的 Run 键（不依赖 WindowsIdentity，避免额外 API 依赖）</summary>
    private static bool CanWriteMachineRun()
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(RunSubKey, writable: true);
            return key is not null;
        }
        catch (Exception ex)
        {
            FileLogger.Debug("HKLM Run 键不可写：" + ex.Message);
            return false;
        }
    }

    private static bool CanWriteFolder(string folder)
    {
        try
        {
            var probe = Path.Combine(folder, ".ministew-probe-" + Guid.NewGuid().ToString("N") + ".tmp");
            using (var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
                stream.WriteByte(0);
            }

            return true;
        }
        catch (Exception ex)
        {
            FileLogger.Debug($"启动文件夹不可写 {folder}：{ex.Message}");
            return false;
        }
    }

    private static string? GetStartupFolderPath(StartupSourceKind kind) => kind switch
    {
        StartupSourceKind.StartupFolderUser => Environment.GetFolderPath(Environment.SpecialFolder.Startup),
        StartupSourceKind.StartupFolderCommon => Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup),
        _ => null
    };

    private string? GetBackupFolder(StartupSourceKind kind) => kind switch
    {
        StartupSourceKind.StartupFolderUser => Path.Combine(_backupRootDirectory, "user"),
        StartupSourceKind.StartupFolderCommon => Path.Combine(_backupRootDirectory, "common"),
        _ => null
    };

    private static string FolderKeyPrefix(StartupSourceKind kind)
        => kind == StartupSourceKind.StartupFolderUser ? "FOLDER_USER" : "FOLDER_COMMON";

    private static string DescribeFolder(StartupSourceKind kind)
        => kind == StartupSourceKind.StartupFolderUser ? "用户启动文件夹" : "公共启动文件夹";

    private static string MakeUniquePath(string folder, string fileName)
    {
        var candidate = Path.Combine(folder, fileName);
        if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;

        var stem = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);
        for (var index = 2; index < 1000; index++)
        {
            candidate = Path.Combine(folder, $"{stem} ({index}){extension}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;
        }

        return Path.Combine(folder, $"{stem} ({DateTime.Now:yyyyMMddHHmmss}){extension}");
    }

    private static string? ReadSidecar(string backupFilePath)
    {
        try
        {
            var sidecar = backupFilePath + ".ministew.txt";
            if (!File.Exists(sidecar)) return null;
            var text = File.ReadAllText(sidecar, Encoding.UTF8).Trim();
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch (Exception ex)
        {
            FileLogger.Warn("读取启动项备份侧车文件失败：" + ex.Message, ex);
            return null;
        }
    }

    private List<string> ReadDisabledTaskManifest()
    {
        var result = new List<string>();
        try
        {
            if (!File.Exists(_taskManifestPath)) return result;
            foreach (var line in File.ReadAllLines(_taskManifestPath, Encoding.UTF8))
            {
                var text = line.Trim();
                if (text.Length > 0) result.Add(text);
            }
        }
        catch (Exception ex)
        {
            FileLogger.Warn("读取已禁用计划任务清单失败：" + ex.Message, ex);
        }

        return result;
    }

    private void AppendDisabledTask(string taskName)
    {
        var existing = ReadDisabledTaskManifest();
        foreach (var item in existing)
        {
            if (string.Equals(item, taskName, StringComparison.OrdinalIgnoreCase)) return;
        }

        Directory.CreateDirectory(_backupRootDirectory);
        File.AppendAllText(_taskManifestPath, taskName + Environment.NewLine, Encoding.UTF8);
    }

    private void RemoveDisabledTask(string taskName)
    {
        var existing = ReadDisabledTaskManifest();
        var remaining = new List<string>(existing.Count);
        foreach (var item in existing)
        {
            if (!string.Equals(item, taskName, StringComparison.OrdinalIgnoreCase)) remaining.Add(item);
        }

        try
        {
            Directory.CreateDirectory(_backupRootDirectory);
            File.WriteAllLines(_taskManifestPath, remaining, Encoding.UTF8);
        }
        catch (Exception ex)
        {
            FileLogger.Warn("更新已禁用计划任务清单失败：" + ex.Message, ex);
        }
    }

    /// <summary>从命令行中提取可执行文件路径（支持环境变量、引号包裹、带参数三种常见写法）</summary>
    internal static string? ExtractExecutablePath(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;

        var text = Environment.ExpandEnvironmentVariables(command.Trim());
        if (text.Length == 0) return null;

        if (text[0] == '"')
        {
            var end = text.IndexOf('"', 1);
            if (end > 1) return CleanPath(text[1..end]);
        }

        var space = text.IndexOf(' ');
        if (space > 0)
        {
            var head = text[..space];
            if (head.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                head.EndsWith(".com", StringComparison.OrdinalIgnoreCase) ||
                head.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) ||
                head.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase))
            {
                return CleanPath(head);
            }
        }

        return CleanPath(text);
    }

    private static string CleanPath(string path)
    {
        var cleaned = path.Trim();
        if (cleaned.StartsWith(@"\\?\", StringComparison.Ordinal)) cleaned = cleaned[4..];
        return cleaned;
    }

    private static string? ResolvePublisher(string? command)
    {
        var exePath = ExtractExecutablePath(command);
        return ResolvePublisherFromFile(exePath);
    }

    private static string? ResolvePublisherFromLink(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        if (!File.Exists(path)) return ResolvePublisherFromFile(path);
        if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return ResolvePublisherFromFile(path);

        // 快捷方式不解析 IShellLink（避免引入额外 COM 依赖），退化为文件名作为发布者提示
        return null;
    }

    private static string? ResolvePublisherFromFile(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return null;

        try
        {
            if (!File.Exists(filePath)) return null;
            var info = FileVersionInfo.GetVersionInfo(filePath);
            var company = info.CompanyName;
            if (string.IsNullOrWhiteSpace(company)) company = info.ProductName;
            return string.IsNullOrWhiteSpace(company) ? null : company.Trim();
        }
        catch (Exception ex)
        {
            FileLogger.Debug($"读取发布者失败 {filePath}：{ex.Message}");
            return null;
        }
    }

    #endregion
}
