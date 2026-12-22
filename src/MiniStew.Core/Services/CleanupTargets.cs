namespace MiniStew.Core.Services;

using MiniStew.Core.Models;

/// <summary>清理目标类型</summary>
public enum CleanupTargetKind
{
    /// <summary>删除目录内的全部内容（保留根目录本身）</summary>
    DirectoryContents = 0,

    /// <summary>通过 Shell API 清空回收站</summary>
    RecycleBin = 1
}

/// <summary>单个清理目标的静态定义（路径与风险等级由目录结构决定，不含大小）</summary>
public sealed record CleanupTarget(
    string Id,
    string DisplayName,
    string Path,
    CleanupCategory Category,
    CleanupRiskLevel Risk,
    CleanupTargetKind Kind
);

/// <summary>
/// 清理目标目录 —— 依据当前机器实际存在的目录动态生成，不存在的路径不会出现在结果中。
/// </summary>
public static class CleanupTargetCatalog
{
    /// <summary>回收站伪路径（仅用于展示）</summary>
    public const string RecycleBinPath = "Shell:RecycleBinFolder";

    /// <summary>构建默认清理目标集合</summary>
    public static IReadOnlyList<CleanupTarget> BuildDefault()
    {
        var targets = new List<CleanupTarget>(16);

        var userTemp = SafeGetTempPath();
        if (!string.IsNullOrWhiteSpace(userTemp))
        {
            targets.Add(new CleanupTarget(
                "user-temp",
                "用户临时文件（%TEMP%）",
                userTemp,
                CleanupCategory.UserTemp,
                CleanupRiskLevel.Low,
                CleanupTargetKind.DirectoryContents));
        }

        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (!string.IsNullOrWhiteSpace(windows))
        {
            targets.Add(new CleanupTarget(
                "system-temp",
                "系统临时文件（Windows\\Temp）",
                Path.Combine(windows, "Temp"),
                CleanupCategory.SystemTemp,
                CleanupRiskLevel.Low,
                CleanupTargetKind.DirectoryContents));
        }

        targets.Add(new CleanupTarget(
            "recycle-bin",
            "回收站",
            RecycleBinPath,
            CleanupCategory.RecycleBin,
            CleanupRiskLevel.High,
            CleanupTargetKind.RecycleBin));

        targets.AddRange(BuildBrowserCacheTargets());
        return targets;
    }

    private static string? SafeGetTempPath()
    {
        try
        {
            var path = Path.GetTempPath();
            return string.IsNullOrWhiteSpace(path) ? null : path.TrimEnd('\\', '/');
        }
        catch
        {
            return null;
        }
    }

    /// <summary>收集 Chrome / Edge / Brave / Firefox 的缓存目录（存在才加入）</summary>
    private static IEnumerable<CleanupTarget> BuildBrowserCacheTargets()
    {
        var targets = new List<CleanupTarget>(16);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData)) return targets;

        var chromiumBrowsers = new (string Label, string Root)[]
        {
            ("Chrome", Path.Combine(localAppData, "Google", "Chrome", "User Data")),
            ("Chrome Beta", Path.Combine(localAppData, "Google", "Chrome Beta", "User Data")),
            ("Edge", Path.Combine(localAppData, "Microsoft", "Edge", "User Data")),
            ("Brave", Path.Combine(localAppData, "BraveSoftware", "Brave-Browser", "User Data")),
            ("360极速浏览器", Path.Combine(localAppData, "360Chrome", "Chrome", "User Data"))
        };

        var cacheFolderNames = new[] { "Cache", "Code Cache", "GPUCache", "Service Worker\\CacheStorage" };

        foreach (var (label, root) in chromiumBrowsers)
        {
            if (!SafeDirectoryExists(root)) continue;

            foreach (var profile in SafeGetDirectories(root))
            {
                var profileName = Path.GetFileName(profile);
                if (string.IsNullOrEmpty(profileName)) continue;
                if (!profileName.Equals("Default", StringComparison.OrdinalIgnoreCase) &&
                    !profileName.StartsWith("Profile", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (var cacheFolder in cacheFolderNames)
                {
                    var cachePath = Path.Combine(profile, cacheFolder);
                    if (!SafeDirectoryExists(cachePath)) continue;

                    targets.Add(new CleanupTarget(
                        BuildId("browser", label, profileName, cacheFolder),
                        $"{label} 缓存 · {profileName} · {cacheFolder}",
                        cachePath,
                        CleanupCategory.BrowserCache,
                        CleanupRiskLevel.Low,
                        CleanupTargetKind.DirectoryContents));
                }
            }
        }

        var firefoxProfiles = Path.Combine(localAppData, "Mozilla", "Firefox", "Profiles");
        if (SafeDirectoryExists(firefoxProfiles))
        {
            foreach (var profile in SafeGetDirectories(firefoxProfiles))
            {
                var profileName = Path.GetFileName(profile);
                if (string.IsNullOrEmpty(profileName)) continue;

                var cachePath = Path.Combine(profile, "cache2");
                if (!SafeDirectoryExists(cachePath)) continue;

                targets.Add(new CleanupTarget(
                    BuildId("firefox", profileName),
                    $"Firefox 缓存 · {profileName}",
                    cachePath,
                    CleanupCategory.BrowserCache,
                    CleanupRiskLevel.Low,
                    CleanupTargetKind.DirectoryContents));
            }
        }

        return targets;
    }

    private static string BuildId(params string[] parts)
    {
        var builder = new System.Text.StringBuilder(64);
        foreach (var part in parts)
        {
            if (builder.Length > 0) builder.Append('-');
            foreach (var ch in part)
            {
                builder.Append(char.IsLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : '-');
            }
        }
        return builder.ToString();
    }

    private static bool SafeDirectoryExists(string path)
    {
        try
        {
            return Directory.Exists(path);
        }
        catch
        {
            return false;
        }
    }

    private static string[] SafeGetDirectories(string path)
    {
        try
        {
            return Directory.GetDirectories(path);
        }
        catch
        {
            return [];
        }
    }
}
