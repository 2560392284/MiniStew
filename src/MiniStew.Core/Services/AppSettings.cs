namespace MiniStew.Core.Services;

using System;
using System.IO;
using System.Text.Json;
using MiniStew.Core.Logging;

/// <summary>
/// MiniStew 应用设置（持久化到 %LocalAppData%\MiniStew\settings.json）。
/// 使用源生成序列化上下文，NativeAOT 兼容。
/// </summary>
public sealed class AppSettings
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MiniStew",
        "settings.json");

    private static AppSettings? _instance;
    private static readonly object Sync = new();

    /// <summary>是否启用高对比度主题</summary>
    public bool HighContrast { get; set; }

    /// <summary>是否开机自动启动 MiniStew 守护进程</summary>
    public bool AutoStartService { get; set; }

    /// <summary>首页仪表盘刷新间隔（毫秒），默认 1500</summary>
    public int HomeRefreshIntervalMs { get; set; } = 1500;

    public static AppSettings Current
    {
        get
        {
            lock (Sync)
            {
                _instance ??= Load();
                return _instance;
            }
        }
    }

    private static AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return new AppSettings();
            var json = File.ReadAllText(SettingsPath);
            var settings = JsonSerializer.Deserialize(json, MiniStewJsonContext.Default.AppSettings);
            return settings ?? new AppSettings();
        }
        catch (Exception ex)
        {
            FileLogger.Warn("读取应用设置失败，使用默认值：" + ex.Message);
            return new AppSettings();
        }
    }

    public void Save()
    {
        try
        {
            var directory = Path.GetDirectoryName(SettingsPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            var json = JsonSerializer.Serialize(this, MiniStewJsonContext.Default.AppSettings);
            File.WriteAllText(SettingsPath, json);
        }
        catch (Exception ex)
        {
            FileLogger.Error("保存应用设置失败", ex);
        }
    }

    /// <summary>强制重新加载（测试或外部修改后使用）</summary>
    public static void Reload()
    {
        lock (Sync)
        {
            _instance = Load();
        }
    }
}
