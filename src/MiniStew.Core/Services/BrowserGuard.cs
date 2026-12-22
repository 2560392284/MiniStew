namespace MiniStew.Core.Services;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using MiniStew.Core.Interop;
using MiniStew.Core.Logging;
using MiniStew.Core.Models;

/// <summary>
/// 浏览器主页保护。
/// 只读检测主流浏览器的常见劫持点：
/// 1. 浏览器快捷方式命令行是否被追加网址、快捷方式目标是否被改成第三方程序/导航站；
/// 2. 浏览器启动页 / 主页相关注册表项与策略项；
/// 3. 浏览器配置文件（Chrome / Edge Preferences、Firefox prefs.js）中的启动页设置。
/// 修复前必须先把原快捷方式备份到 %LocalAppData%\MiniStew\backup\shortcuts，禁止无备份改写。
/// </summary>
public sealed class BrowserGuard
{
    /// <summary>快捷方式备份子目录名</summary>
    public const string ShortcutBackupFolderName = "shortcuts";

    /// <summary>注册表备份子目录名</summary>
    public const string RegistryBackupFolderName = "registry";

    /// <summary>单次扫描最多处理的快捷方式数量</summary>
    private const int MaxShortcuts = 400;

    /// <summary>快捷方式枚举最大目录深度</summary>
    private const int MaxShortcutDepth = 3;

    private const uint ProcessQueryLimitedInformation = 0x1000;

    /// <summary>常见导航站 / 捆绑首页域名：命中即判定为第三方导航站劫持</summary>
    private static readonly string[] NavSiteHosts =
    {
        "hao123.com",
        "2345.com",
        "duba.com",
        "newduba.com",
        "9991.com",
        "so.com",
        "hao.360.cn",
        "hao123",
        "265.com",
        "w130",
        "navi.com",
        "sogou.com/web?ie",
        "qutao",
        "yisou.com"
    };

    private static readonly BrowserDefinition[] Browsers =
    {
        new(
            "Chrome",
            "Google Chrome",
            "chrome.exe",
            new[]
            {
                @"%ProgramFiles%\Google\Chrome\Application\chrome.exe",
                @"%ProgramFiles(x86)%\Google\Chrome\Application\chrome.exe",
                @"%LocalAppData%\Google\Chrome\Application\chrome.exe"
            }),
        new(
            "Edge",
            "Microsoft Edge",
            "msedge.exe",
            new[]
            {
                @"%ProgramFiles(x86)%\Microsoft\Edge\Application\msedge.exe",
                @"%ProgramFiles%\Microsoft\Edge\Application\msedge.exe"
            }),
        new(
            "Firefox",
            "Mozilla Firefox",
            "firefox.exe",
            new[]
            {
                @"%ProgramFiles%\Mozilla Firefox\firefox.exe",
                @"%ProgramFiles(x86)%\Mozilla Firefox\firefox.exe"
            }),
        new(
            "360Browser",
            "360 安全浏览器",
            "360se.exe",
            new[]
            {
                @"%ProgramFiles(x86)%\360\360se6\Application\360se.exe",
                @"%ProgramFiles%\360\360se6\Application\360se.exe",
                @"%AppData%\360se6\Application\360se.exe"
            }),
        new(
            "QQBrowser",
            "QQ 浏览器",
            "QQBrowser.exe",
            new[]
            {
                @"%ProgramFiles(x86)%\Tencent\QQBrowser\QQBrowser.exe",
                @"%ProgramFiles%\Tencent\QQBrowser\QQBrowser.exe",
                @"%LocalAppData%\Tencent\QQBrowser\Application\QQBrowser.exe"
            })
    };

    /// <summary>快捷方式备份根目录</summary>
    public string BackupRootDirectory { get; }

    public BrowserGuard()
        : this(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MiniStew",
            "backup"))
    {
    }

    public BrowserGuard(string backupRootDirectory)
    {
        BackupRootDirectory = string.IsNullOrWhiteSpace(backupRootDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MiniStew", "backup")
            : backupRootDirectory;
    }

    /// <summary>快捷方式备份目录</summary>
    public string ShortcutBackupDirectory => Path.Combine(BackupRootDirectory, ShortcutBackupFolderName);

    #region 扫描

    /// <summary>执行一次完整只读扫描，不修改任何系统设置</summary>
    public BrowserGuardReport Scan()
    {
        var stopwatch = Stopwatch.StartNew();
        var items = new List<BrowserCheckItem>();
        var warnings = new List<string>();

        try
        {
            ScanShortcuts(items, warnings);
        }
        catch (Exception ex)
        {
            warnings.Add("扫描浏览器快捷方式失败：" + ex.Message);
            FileLogger.Error("扫描浏览器快捷方式失败", ex);
        }

        try
        {
            ScanRegistry(items, warnings);
        }
        catch (Exception ex)
        {
            warnings.Add("扫描浏览器注册表项失败：" + ex.Message);
            FileLogger.Error("扫描浏览器注册表项失败", ex);
        }

        try
        {
            ScanPreferenceFiles(items, warnings);
        }
        catch (Exception ex)
        {
            warnings.Add("扫描浏览器配置文件失败：" + ex.Message);
            FileLogger.Error("扫描浏览器配置文件失败", ex);
        }

        warnings.Add("360 安全浏览器 / QQ 浏览器的启动页为私有加密格式，本工具仅检测其快捷方式与系统策略项。");

        stopwatch.Stop();
        FileLogger.Info(
            $"浏览器主页保护扫描完成：检查点 {items.Count} 个，命中 {CountTampered(items)} 个，耗时 {stopwatch.ElapsedMilliseconds} ms");

        return new BrowserGuardReport(items, warnings, DateTime.UtcNow, stopwatch.Elapsed);
    }

    private static int CountTampered(List<BrowserCheckItem> items)
    {
        var count = 0;
        foreach (var item in items)
        {
            if (item.Status == BrowserHijackStatus.Tampered) count++;
        }

        return count;
    }

    #endregion

    #region 快捷方式扫描

    private void ScanShortcuts(List<BrowserCheckItem> items, List<string> warnings)
    {
        var roots = EnumerateShortcutRoots();
        var processed = 0;

        foreach (var root in roots)
        {
            if (!Directory.Exists(root)) continue;

            foreach (var shortcutPath in EnumerateShortcuts(root, MaxShortcutDepth))
            {
                if (processed >= MaxShortcuts)
                {
                    warnings.Add($"快捷方式数量超过 {MaxShortcuts} 个，已截断扫描范围。");
                    break;
                }

                processed++;
                var item = BuildShortcutCheckItem(shortcutPath);
                if (item is not null) items.Add(item);
            }
        }
    }

    private static IEnumerable<string> EnumerateShortcutRoots()
    {
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (!string.IsNullOrEmpty(desktop)) yield return desktop;

        var commonDesktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
        if (!string.IsNullOrEmpty(commonDesktop)) yield return commonDesktop;

        var startMenu = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        if (!string.IsNullOrEmpty(startMenu)) yield return startMenu;

        var commonStartMenu = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);
        if (!string.IsNullOrEmpty(commonStartMenu)) yield return commonStartMenu;

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (!string.IsNullOrEmpty(appData))
        {
            yield return Path.Combine(appData, @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
            yield return Path.Combine(appData, @"Microsoft\Windows\Start Menu\Programs");
        }
    }

    private static IEnumerable<string> EnumerateShortcuts(string root, int maxDepth)
    {
        var results = new List<string>();
        CollectShortcuts(root, 0, maxDepth, results);
        return results;
    }

    private static void CollectShortcuts(string directory, int depth, int maxDepth, List<string> results)
    {
        try
        {
            results.AddRange(Directory.EnumerateFiles(directory, "*.lnk", SearchOption.TopDirectoryOnly));
        }
        catch (Exception ex)
        {
            FileLogger.Debug($"枚举快捷方式失败：{directory} —— {ex.Message}");
            return;
        }

        if (depth >= maxDepth) return;

        string[] subDirectories;
        try
        {
            subDirectories = Directory.GetDirectories(directory);
        }
        catch (Exception ex)
        {
            FileLogger.Debug($"枚举子目录失败：{directory} —— {ex.Message}");
            return;
        }

        foreach (var subDirectory in subDirectories)
        {
            CollectShortcuts(subDirectory, depth + 1, maxDepth, results);
        }
    }

    private static BrowserCheckItem? BuildShortcutCheckItem(string shortcutPath)
    {
        var fileStem = Path.GetFileNameWithoutExtension(shortcutPath);
        if (!TryReadShortcut(shortcutPath, out var targetPath, out var arguments, out var readError))
        {
            var guessed = MatchBrowserByName(fileStem);
            if (guessed is null) return null;

            return new BrowserCheckItem(
                Id: "shortcut:" + shortcutPath,
                BrowserName: guessed.DisplayName,
                Kind: BrowserCheckKind.Shortcut,
                Location: shortcutPath,
                Status: BrowserHijackStatus.Unknown,
                Evidence: "快捷方式解析失败：" + (readError ?? "未知原因"),
                ExpectedValue: null,
                CanRepair: false,
                RepairHint: "请手动检查该快捷方式属性");
        }

        var targetDefinition = MatchBrowserByExecutable(targetPath);
        var nameDefinition = MatchBrowserByName(fileStem) ?? MatchBrowserByName(Path.GetFileName(targetPath));
        var definition = targetDefinition ?? nameDefinition;

        // 与浏览器无关的快捷方式直接忽略
        if (definition is null) return null;

        if (targetDefinition is not null)
        {
            var embeddedUrl = FindUrlInArguments(arguments);
            if (embeddedUrl is not null)
            {
                return new BrowserCheckItem(
                    Id: "shortcut:" + shortcutPath,
                    BrowserName: definition.DisplayName,
                    Kind: BrowserCheckKind.Shortcut,
                    Location: shortcutPath,
                    Status: BrowserHijackStatus.Tampered,
                    Evidence: $"快捷方式命令行被追加网址：{embeddedUrl}（原始参数：{arguments}）",
                    ExpectedValue: "浏览器快捷方式命令行不应包含网址参数",
                    CanRepair: true,
                    RepairHint: "备份后清除附加的网址参数");
            }

            return new BrowserCheckItem(
                Id: "shortcut:" + shortcutPath,
                BrowserName: definition.DisplayName,
                Kind: BrowserCheckKind.Shortcut,
                Location: shortcutPath,
                Status: BrowserHijackStatus.Clean,
                Evidence: $"目标：{targetPath}；参数：{(string.IsNullOrWhiteSpace(arguments) ? "（无）" : arguments)}",
                ExpectedValue: null,
                CanRepair: false,
                RepairHint: null);
        }

        // 快捷方式名字是浏览器，目标却不是浏览器程序 —— 典型"目标被改写为第三方导航站/推广程序"
        var expectedExecutable = ResolveBrowserExecutable(definition);
        return new BrowserCheckItem(
            Id: "shortcut:" + shortcutPath,
            BrowserName: definition.DisplayName,
            Kind: BrowserCheckKind.Shortcut,
            Location: shortcutPath,
            Status: BrowserHijackStatus.Tampered,
            Evidence: $"快捷方式名称为「{fileStem}」，但目标指向：{(string.IsNullOrWhiteSpace(targetPath) ? "（空）" : targetPath)}",
            ExpectedValue: expectedExecutable ?? definition.ExecutableName,
            CanRepair: expectedExecutable is not null,
            RepairHint: expectedExecutable is null
                ? "未找到浏览器安装路径，请手动修正快捷方式目标"
                : "备份后把快捷方式目标还原为浏览器主程序并清空参数");
    }

    #endregion

    #region 注册表扫描

    private static void ScanRegistry(List<BrowserCheckItem> items, List<string> warnings)
    {
        var checks = new[]
        {
            new RegistryCheck("ie-start-page-hkcu", "Internet Explorer", RegistryHive.CurrentUser, RegistryView.Default, @"Software\Microsoft\Internet Explorer\Main", "Start Page", "IE 起始页", true),
            new RegistryCheck("ie-search-page-hkcu", "Internet Explorer", RegistryHive.CurrentUser, RegistryView.Default, @"Software\Microsoft\Internet Explorer\Main", "Search Page", "IE 搜索页", true),
            new RegistryCheck("ie-start-page-hklm", "Internet Explorer", RegistryHive.LocalMachine, RegistryView.Default, @"SOFTWARE\Microsoft\Internet Explorer\Main", "Start Page", "IE 起始页（全局）", false),
            new RegistryCheck("chrome-policy-homepage", "Google Chrome", RegistryHive.CurrentUser, RegistryView.Default, @"Software\Policies\Google\Chrome", "HomepageLocation", "Chrome 策略主页", false),
            new RegistryCheck("chrome-policy-startup-hklm", "Google Chrome", RegistryHive.LocalMachine, RegistryView.Default, @"SOFTWARE\Policies\Google\Chrome\RestoreOnStartupURLs", "1", "Chrome 策略启动页", false),
            new RegistryCheck("edge-policy-homepage", "Microsoft Edge", RegistryHive.CurrentUser, RegistryView.Default, @"Software\Policies\Microsoft\Edge", "HomepageLocation", "Edge 策略主页", false),
            new RegistryCheck("edge-policy-startup-hklm", "Microsoft Edge", RegistryHive.LocalMachine, RegistryView.Default, @"SOFTWARE\Policies\Microsoft\Edge\RestoreOnStartupURLs", "1", "Edge 策略启动页", false)
        };

        foreach (var check in checks)
        {
            try
            {
                var item = EvaluateRegistryCheck(check);
                if (item is not null) items.Add(item);
            }
            catch (Exception ex)
            {
                warnings.Add($"读取注册表项失败：{check.Hive}\\{check.SubKey}\\{check.ValueName} —— {ex.Message}");
            }
        }
    }

    private static BrowserCheckItem? EvaluateRegistryCheck(RegistryCheck check)
    {
        using var baseKey = RegistryKey.OpenBaseKey(check.Hive, check.View);
        using var key = baseKey.OpenSubKey(check.SubKey, writable: false);
        if (key is null) return null;

        var rawValue = key.GetValue(check.ValueName);
        if (rawValue is null) return null;

        var value = rawValue.ToString() ?? string.Empty;
        var location = $"{HiveName(check.Hive)}\\{check.SubKey}\\{check.ValueName}";

        if (check.IsUrlValue)
        {
            var suspicious = IsNavigationSite(value);
            return new BrowserCheckItem(
                Id: check.Id,
                BrowserName: check.BrowserName,
                Kind: BrowserCheckKind.Registry,
                Location: location,
                Status: suspicious ? BrowserHijackStatus.Tampered : BrowserHijackStatus.Clean,
                Evidence: $"当前值：{value}",
                ExpectedValue: suspicious ? "系统默认或用户自选的非导航站首页" : null,
                CanRepair: suspicious,
                RepairHint: suspicious ? "备份后删除被篡改的注册表值，恢复系统默认" : null);
        }

        // 数值型策略项：RestoreOnStartup = 4 表示"打开一个或多个特定页面"，需结合 URL 项判断
        return new BrowserCheckItem(
            Id: check.Id,
            BrowserName: check.BrowserName,
            Kind: BrowserCheckKind.Registry,
            Location: location,
            Status: BrowserHijackStatus.Clean,
            Evidence: $"当前值：{value}",
            ExpectedValue: null,
            CanRepair: false,
            RepairHint: null);
    }

    private static string HiveName(RegistryHive hive)
        => hive == RegistryHive.LocalMachine ? "HKLM" : "HKCU";

    #endregion

    #region 配置文件扫描

    private void ScanPreferenceFiles(List<BrowserCheckItem> items, List<string> warnings)
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roamingAppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        var preferencesFiles = new[]
        {
            (Browser: "Google Chrome", Path: Path.Combine(localAppData, @"Google\Chrome\User Data\Default\Preferences")),
            (Browser: "Microsoft Edge", Path: Path.Combine(localAppData, @"Microsoft\Edge\User Data\Default\Preferences"))
        };

        foreach (var (browser, path) in preferencesFiles)
        {
            if (!File.Exists(path)) continue;

            try
            {
                var item = EvaluateChromiumPreferences(browser, path);
                if (item is not null) items.Add(item);
            }
            catch (Exception ex)
            {
                warnings.Add($"解析 {browser} 配置文件失败：{ex.Message}");
            }
        }

        var firefoxProfilesRoot = Path.Combine(roamingAppData, @"Mozilla\Firefox\Profiles");
        if (File.Exists(Path.Combine(roamingAppData, @"Mozilla\Firefox\profiles.ini")) || Directory.Exists(firefoxProfilesRoot))
        {
            if (!Directory.Exists(firefoxProfilesRoot)) return;

            foreach (var profileDirectory in Directory.GetDirectories(firefoxProfilesRoot))
            {
                var prefsPath = Path.Combine(profileDirectory, "prefs.js");
                if (!File.Exists(prefsPath)) continue;

                try
                {
                    var item = EvaluateFirefoxPrefs(prefsPath);
                    if (item is not null) items.Add(item);
                }
                catch (Exception ex)
                {
                    warnings.Add($"解析 Firefox prefs.js 失败：{ex.Message}");
                }
            }
        }
    }

    private static BrowserCheckItem? EvaluateChromiumPreferences(string browserName, string preferencesPath)
    {
        using var stream = File.OpenRead(preferencesPath);
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;

        var homepage = string.Empty;
        if (root.TryGetProperty("homepage", out var homepageElement) && homepageElement.ValueKind == JsonValueKind.String)
        {
            homepage = homepageElement.GetString() ?? string.Empty;
        }

        var startupUrls = new List<string>();
        if (root.TryGetProperty("session", out var session) &&
            session.TryGetProperty("startup_urls", out var urlsElement) &&
            urlsElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var urlElement in urlsElement.EnumerateArray())
            {
                if (urlElement.ValueKind == JsonValueKind.String)
                {
                    var value = urlElement.GetString();
                    if (!string.IsNullOrWhiteSpace(value)) startupUrls.Add(value);
                }
            }
        }

        var suspiciousHomepage = IsNavigationSite(homepage);
        var suspiciousStartupUrl = string.Empty;
        foreach (var url in startupUrls)
        {
            if (IsNavigationSite(url))
            {
                suspiciousStartupUrl = url;
                break;
            }
        }

        var suspicious = suspiciousHomepage || suspiciousStartupUrl.Length > 0;
        var evidence = new StringBuilder();
        evidence.Append("主页：").Append(homepage.Length == 0 ? "（未设置）" : homepage);
        evidence.Append("；启动页：");
        evidence.Append(startupUrls.Count == 0 ? "（未设置）" : string.Join(" | ", startupUrls));

        return new BrowserCheckItem(
            Id: "pref:" + preferencesPath,
            BrowserName: browserName,
            Kind: BrowserCheckKind.PreferenceFile,
            Location: preferencesPath,
            Status: suspicious ? BrowserHijackStatus.Tampered : BrowserHijackStatus.Clean,
            Evidence: evidence.ToString(),
            ExpectedValue: suspicious ? "用户自选的首页 / 启动页" : null,
            CanRepair: false,
            RepairHint: suspicious
                ? "浏览器运行中直接改配置文件会被覆盖，请打开浏览器设置页修改启动页，或使用 --guard 查看详情后手工处理"
                : null);
    }

    private static BrowserCheckItem? EvaluateFirefoxPrefs(string prefsPath)
    {
        string? homepage = null;
        foreach (var line in File.ReadLines(prefsPath))
        {
            if (!line.StartsWith("user_pref(\"browser.startup.homepage\"", StringComparison.Ordinal)) continue;
            var commaIndex = line.IndexOf(',');
            if (commaIndex < 0) continue;

            var rest = line[(commaIndex + 1)..].Trim().TrimEnd(')').Trim().TrimEnd(';').Trim();
            if (rest.Length >= 2 && rest[0] == '"') rest = rest[1..];
            if (rest.Length >= 1 && rest[^1] == '"') rest = rest[..^1];

            homepage = rest.Trim();
            break;
        }

        if (homepage is null) return null;

        var suspicious = IsNavigationSite(homepage);
        return new BrowserCheckItem(
            Id: "pref:" + prefsPath,
            BrowserName: "Mozilla Firefox",
            Kind: BrowserCheckKind.PreferenceFile,
            Location: prefsPath,
            Status: suspicious ? BrowserHijackStatus.Tampered : BrowserHijackStatus.Clean,
            Evidence: "browser.startup.homepage = " + (homepage.Length == 0 ? "（空）" : homepage),
            ExpectedValue: suspicious ? "用户自选的首页" : null,
            CanRepair: false,
            RepairHint: suspicious
                ? "Firefox 退出时会重写 prefs.js，请打开 Firefox 设置页修改主页"
                : null);
    }

    #endregion

    #region 修复

    /// <summary>按报告一键修复（仅处理"被篡改且可修复"的检查点，修复前自动备份）</summary>
    public BrowserRepairResult Repair(BrowserGuardReport report) => Repair(report.Items);

    /// <summary>按检查点集合一键修复</summary>
    public BrowserRepairResult Repair(IReadOnlyList<BrowserCheckItem> items)
    {
        var timestamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var shortcutBackupDirectory = Path.Combine(ShortcutBackupDirectory, timestamp);
        var outcomes = new List<BrowserRepairOutcome>();

        Directory.CreateDirectory(BackupRootDirectory);

        foreach (var item in items)
        {
            if (item.Status != BrowserHijackStatus.Tampered || !item.CanRepair) continue;

            try
            {
                var outcome = item.Kind switch
                {
                    BrowserCheckKind.Shortcut => RepairShortcut(item, shortcutBackupDirectory),
                    BrowserCheckKind.Registry => RepairRegistryValue(item, timestamp),
                    _ => new BrowserRepairOutcome(item.Id, item.Location, false, null, "该类检查点不支持自动修复")
                };

                outcomes.Add(outcome);
            }
            catch (Exception ex)
            {
                FileLogger.Error("修复浏览器劫持项失败：" + item.Location, ex);
                outcomes.Add(new BrowserRepairOutcome(item.Id, item.Location, false, null, ex.Message));
            }
        }

        var result = new BrowserRepairResult(outcomes, BackupRootDirectory);
        FileLogger.Info($"浏览器主页修复完成：成功 {result.SuccessCount} 项，失败 {result.FailedCount} 项");
        return result;
    }

    private static BrowserRepairOutcome RepairShortcut(BrowserCheckItem item, string backupDirectory)
    {
        var shortcutPath = item.Location;
        if (!File.Exists(shortcutPath))
        {
            return new BrowserRepairOutcome(item.Id, shortcutPath, false, null, "快捷方式不存在");
        }

        var definition = MatchBrowserByName(item.BrowserName) ?? MatchBrowserByName(Path.GetFileNameWithoutExtension(shortcutPath));
        if (definition is null)
        {
            return new BrowserRepairOutcome(item.Id, shortcutPath, false, null, "无法识别对应的浏览器类型");
        }

        var executable = ResolveBrowserExecutable(definition);
        if (executable is null)
        {
            return new BrowserRepairOutcome(item.Id, shortcutPath, false, null, "未找到浏览器安装路径");
        }

        // 1) 先备份原始快捷方式（带相对目录结构，便于人工还原）
        Directory.CreateDirectory(backupDirectory);
        var backupName = DateTime.Now.ToString("HHmmss") + "-" + Path.GetFileName(shortcutPath);
        var backupPath = Path.Combine(backupDirectory, backupName);
        var counter = 1;
        while (File.Exists(backupPath))
        {
            backupPath = Path.Combine(backupDirectory, $"{Path.GetFileNameWithoutExtension(backupName)}-{counter++}.lnk");
        }

        File.Copy(shortcutPath, backupPath, overwrite: false);

        // 2) 备份成功后才改写：目标还原为浏览器主程序，参数清空
        if (!TryWriteShortcut(shortcutPath, executable, string.Empty, out var error))
        {
            return new BrowserRepairOutcome(item.Id, shortcutPath, false, backupPath, error);
        }

        return new BrowserRepairOutcome(item.Id, shortcutPath, true, backupPath, null);
    }

    private BrowserRepairOutcome RepairRegistryValue(BrowserCheckItem item, string timestamp)
    {
        var parts = item.Location.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3)
        {
            return new BrowserRepairOutcome(item.Id, item.Location, false, null, "注册表位置无法解析");
        }

        var hive = string.Equals(parts[0], "HKLM", StringComparison.OrdinalIgnoreCase)
            ? RegistryHive.LocalMachine
            : RegistryHive.CurrentUser;

        var subKey = string.Join('\\', parts[1..^1]);
        var valueName = parts[^1];

        var backupDirectory = Path.Combine(BackupRootDirectory, RegistryBackupFolderName);
        Directory.CreateDirectory(backupDirectory);
        var backupPath = Path.Combine(backupDirectory, $"browserguard-{timestamp}.json");

        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default);

            string? oldValue;
            using (var readKey = baseKey.OpenSubKey(subKey, writable: false))
            {
                oldValue = readKey?.GetValue(valueName)?.ToString();
            }

            // 备份原始值，再删除被篡改的项（删除即恢复系统默认）
            var backupJson = JsonSerializer.Serialize(
                new Dictionary<string, string>
                {
                    ["location"] = item.Location ?? string.Empty,
                    ["browser"] = item.BrowserName ?? string.Empty,
                    ["oldValue"] = oldValue ?? "(未设置)",
                    ["evidence"] = item.Evidence ?? string.Empty,
                    ["backupTime"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
                },
                MiniStewJsonContext.Default.DictionaryStringString);

            File.AppendAllText(backupPath, backupJson + Environment.NewLine, Encoding.UTF8);

            using var writeKey = baseKey.OpenSubKey(subKey, writable: true);
            if (writeKey is null)
            {
                return new BrowserRepairOutcome(item.Id, item.Location ?? string.Empty, false, backupPath, "注册表项无写入权限（可能需要管理员身份）");
            }

            writeKey.DeleteValue(valueName, throwOnMissingValue: false);
            return new BrowserRepairOutcome(item.Id, item.Location ?? string.Empty, true, backupPath, null);
        }
        catch (UnauthorizedAccessException ex)
        {
            return new BrowserRepairOutcome(item.Id, item.Location ?? string.Empty, false, backupPath, "无写入权限：" + ex.Message);
        }
    }

    #endregion

    #region 快捷方式读写

    /// <summary>读取快捷方式的目标、参数（COM IShellLinkW）</summary>
    public static bool TryReadShortcut(string shortcutPath, out string targetPath, out string arguments, out string? error)
    {
        targetPath = string.Empty;
        arguments = string.Empty;
        error = null;

        var initialized = false;
        object? linkObject = null;
        var hr = NativeMethods.CoInitializeEx(IntPtr.Zero, 0x2 /* APARTMENTTHREADED */);
        if (hr >= 0) initialized = true;

        try
        {
            var clsid = NativeMethods.ClsidShellLink;
            var iid = NativeMethods.IidShellLinkW;
            var createResult = NativeMethods.CoCreateInstance(
                ref clsid,
                IntPtr.Zero,
                NativeMethods.ClsctxInprocServer,
                ref iid,
                out var link);

            if (createResult != 0 || link is null)
            {
                error = "创建 ShellLink 实例失败，HRESULT=0x" + createResult.ToString("X8");
                return false;
            }

            linkObject = link;
            var persist = (NativeMethods.IPersistFile)link;
            var loadResult = persist.Load(shortcutPath, 0 /* STGM_READ */);
            if (loadResult != 0)
            {
                error = "加载快捷方式失败，HRESULT=0x" + loadResult.ToString("X8");
                return false;
            }

            var pathBuffer = new StringBuilder(1024);
            if (link.GetPath(pathBuffer, pathBuffer.Capacity, IntPtr.Zero, NativeMethods.SlgpRawPath) == 0)
            {
                targetPath = pathBuffer.ToString();
            }

            var argumentBuffer = new StringBuilder(2048);
            if (link.GetArguments(argumentBuffer, argumentBuffer.Capacity) == 0)
            {
                arguments = argumentBuffer.ToString();
            }

            return targetPath.Length > 0 || arguments.Length > 0;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
        finally
        {
            if (linkObject is not null && Marshal.IsComObject(linkObject))
            {
                Marshal.ReleaseComObject(linkObject);
            }

            if (initialized) NativeMethods.CoUninitialize();
        }
    }

    /// <summary>改写快捷方式的目标与参数（调用方必须先完成备份）</summary>
    public static bool TryWriteShortcut(string shortcutPath, string targetPath, string arguments, out string? error)
    {
        error = null;
        var initialized = false;
        object? linkObject = null;
        var hr = NativeMethods.CoInitializeEx(IntPtr.Zero, 0x2 /* APARTMENTTHREADED */);
        if (hr >= 0) initialized = true;

        try
        {
            var clsid = NativeMethods.ClsidShellLink;
            var iid = NativeMethods.IidShellLinkW;
            var createResult = NativeMethods.CoCreateInstance(
                ref clsid,
                IntPtr.Zero,
                NativeMethods.ClsctxInprocServer,
                ref iid,
                out var link);

            if (createResult != 0 || link is null)
            {
                error = "创建 ShellLink 实例失败，HRESULT=0x" + createResult.ToString("X8");
                return false;
            }

            linkObject = link;
            var persist = (NativeMethods.IPersistFile)link;
            var loadResult = persist.Load(shortcutPath, 0 /* STGM_READ */);
            if (loadResult != 0)
            {
                error = "加载快捷方式失败，HRESULT=0x" + loadResult.ToString("X8");
                return false;
            }

            if (link.SetPath(targetPath) != 0)
            {
                error = "设置快捷方式目标失败";
                return false;
            }

            if (link.SetArguments(arguments) != 0)
            {
                error = "设置快捷方式参数失败";
                return false;
            }

            var saveResult = persist.Save(shortcutPath, true);
            if (saveResult != 0)
            {
                error = "保存快捷方式失败，HRESULT=0x" + saveResult.ToString("X8");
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
            if (linkObject is not null && Marshal.IsComObject(linkObject))
            {
                Marshal.ReleaseComObject(linkObject);
            }

            if (initialized) NativeMethods.CoUninitialize();
        }
    }

    #endregion

    #region 辅助判定

    private static BrowserDefinition? MatchBrowserByExecutable(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var fileName = Path.GetFileName(path.Trim().Trim('"'));
        if (fileName.Length == 0) return null;

        foreach (var definition in Browsers)
        {
            if (string.Equals(fileName, definition.ExecutableName, StringComparison.OrdinalIgnoreCase))
            {
                return definition;
            }
        }

        return null;
    }

    private static BrowserDefinition? MatchBrowserByName(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        foreach (var definition in Browsers)
        {
            if (text.IndexOf(definition.DisplayName, StringComparison.OrdinalIgnoreCase) >= 0) return definition;
            if (text.IndexOf(definition.Key, StringComparison.OrdinalIgnoreCase) >= 0) return definition;

            var simpleName = Path.GetFileNameWithoutExtension(definition.ExecutableName);
            if (text.IndexOf(simpleName, StringComparison.OrdinalIgnoreCase) >= 0) return definition;
        }

        if (text.IndexOf("chrome", StringComparison.OrdinalIgnoreCase) >= 0) return Browsers[0];
        if (text.IndexOf("edge", StringComparison.OrdinalIgnoreCase) >= 0) return Browsers[1];
        if (text.IndexOf("firefox", StringComparison.OrdinalIgnoreCase) >= 0) return Browsers[2];
        if (text.IndexOf("360", StringComparison.OrdinalIgnoreCase) >= 0) return Browsers[3];
        if (text.IndexOf("QQ浏览器", StringComparison.OrdinalIgnoreCase) >= 0) return Browsers[4];
        return null;
    }

    /// <summary>在快捷方式参数中查找网址（http/https/www 开头）</summary>
    private static string? FindUrlInArguments(string? arguments)
    {
        if (string.IsNullOrWhiteSpace(arguments)) return null;

        foreach (var token in arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var value = token.Trim('"');
            if (value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                value.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                value.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
            {
                return value;
            }
        }

        return null;
    }

    /// <summary>判断一个网址是否属于常见导航站 / 捆绑首页</summary>
    private static bool IsNavigationSite(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;

        foreach (var host in NavSiteHosts)
        {
            if (url.IndexOf(host, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        }

        return false;
    }

    /// <summary>解析浏览器主程序安装路径（注册表 App Paths 优先，其次常见安装目录）</summary>
    private static string? ResolveBrowserExecutable(BrowserDefinition definition)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + definition.ExecutableName);
            var value = key?.GetValue(null)?.ToString();
            if (!string.IsNullOrWhiteSpace(value) && File.Exists(value.Trim('"'))) return value.Trim('"');
        }
        catch (Exception ex)
        {
            FileLogger.Debug("读取 App Paths 失败：" + ex.Message);
        }

        foreach (var candidate in definition.DefaultPaths)
        {
            var expanded = Environment.ExpandEnvironmentVariables(candidate);
            if (File.Exists(expanded)) return expanded;
        }

        return null;
    }

    #endregion

    private sealed record BrowserDefinition(
        string Key,
        string DisplayName,
        string ExecutableName,
        IReadOnlyList<string> DefaultPaths);

    private sealed record RegistryCheck(
        string Id,
        string BrowserName,
        RegistryHive Hive,
        RegistryView View,
        string SubKey,
        string ValueName,
        string Description,
        bool IsUrlValue);
}
