namespace MiniStew.Core.Services;

using System;
using System.IO;
using MiniStew.Core.Logging;

/// <summary>
/// MiniStew 统一数据目录解析。
///
/// 默认安装/数据根目录为 D:\MiniStew（由安装包写入 HKCU\Software\MiniStew 的 DataRoot 指定），
/// 所有日志、设置、启动项备份、浏览器修复备份与弹窗规则均放在 &lt;DataRoot&gt;\Data 下，
/// 避免在 C 盘用户目录产生数据。若 D 盘不可用（无 D 盘、无写入权限或用户通过环境变量指定），
/// 自动回退到 %LOCALAPPDATA%\MiniStew。
///
/// 优先级：环境变量 MINISTEW_DATA_ROOT &gt; 注册表 DataRoot &gt; D:\MiniStew &gt; %LOCALAPPDATA%\MiniStew。
/// </summary>
public static class AppDataPaths
{
    private const string RegistrySubKey = @"Software\MiniStew";
    private const string RegistryValueName = "DataRoot";
    private const string FallbackDrive = @"D:\MiniStew";

    private static readonly object Sync = new();
    private static string? _root;

    /// <summary>MiniStew 数据根目录（例如 D:\MiniStew\Data 或 %LOCALAPPDATA%\MiniStew）</summary>
    public static string Root
    {
        get
        {
            lock (Sync)
            {
                _root ??= ResolveRoot();
                return _root;
            }
        }
    }

    /// <summary>当前是否为 D 盘默认数据目录</summary>
    public static bool IsOnDDrive => Root.StartsWith("D:\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>日志目录</summary>
    public static string Logs => Path.Combine(Root, "Logs");

    /// <summary>启动项备份目录</summary>
    public static string DisabledStartup => Path.Combine(Root, "DisabledStartup");

    /// <summary>浏览器修复备份目录</summary>
    public static string Backups => Path.Combine(Root, "backup");

    /// <summary>应用设置文件</summary>
    public static string SettingsFile => Path.Combine(Root, "settings.json");

    /// <summary>弹窗拦截规则文件</summary>
    public static string PopupRulesFile => Path.Combine(Root, PopupBlocker.RulesFileName);

    /// <summary>确保目录存在（best-effort，不抛异常）</summary>
    public static void EnsureRoot()
    {
        try
        {
            Directory.CreateDirectory(Root);
        }
        catch (Exception ex)
        {
            FileLogger.Warn("创建数据目录失败：" + ex.Message);
        }
    }

    /// <summary>重新解析数据根目录（环境变量或注册表更改后使用）</summary>
    public static void Reload()
    {
        lock (Sync)
        {
            _root = ResolveRoot();
        }
    }

    private static string ResolveRoot()
    {
        var env = Environment.GetEnvironmentVariable("MINISTEW_DATA_ROOT");
        if (!string.IsNullOrWhiteSpace(env))
        {
            var normalized = Normalize(env);
            if (normalized is not null && IsWritable(normalized)) return normalized;
        }

        var configured = ReadRegistryRoot();
        if (!string.IsNullOrWhiteSpace(configured))
        {
            var normalized = Normalize(configured);
            if (normalized is not null && IsWritable(normalized)) return normalized;
        }

        if (IsWritable(FallbackDrive))
        {
            var dataDir = Path.Combine(FallbackDrive, "Data");
            return IsWritable(dataDir) ? dataDir : FallbackDrive;
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MiniStew");
    }

    private static string? Normalize(string path)
    {
        try
        {
            var full = Path.GetFullPath(path.Trim().TrimEnd('"'));
            return Directory.Exists(full) || File.Exists(full) ? full : null;
        }
        catch
        {
            return null;
        }
    }

    private static string? ReadRegistryRoot()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RegistrySubKey, writable: false);
            return key?.GetValue(RegistryValueName) as string;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>通过创建并删除临时探针文件验证目录可写</summary>
    private static bool IsWritable(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var probe = Path.Combine(directory, ".ministew-probe-" + Guid.NewGuid().ToString("N") + ".tmp");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
