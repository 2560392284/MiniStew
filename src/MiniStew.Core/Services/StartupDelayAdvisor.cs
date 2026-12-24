namespace MiniStew.Core.Services;

using System;
using System.Collections.Generic;
using System.IO;
using MiniStew.Core.Models;

/// <summary>
/// 启动项延迟启动建议引擎（纯规则，无副作用）。
/// 规则目标：非系统进程、非安全 / 驱动 / 输入法组件、可手动启动的工具或更新器，
/// 延迟 30 秒可以错开开机时的磁盘与 CPU 峰值；系统关键项、安全软件建议保持不变。
/// </summary>
public static class StartupDelayAdvisor
{
    /// <summary>建议延迟的秒数</summary>
    public const int RecommendedDelaySeconds = 30;

    private enum Advice
    {
        Keep,
        Delay,
        NotApplicable
    }

    /// <summary>对单条启动项给出中文建议文案</summary>
    public static string Suggest(StartupItem item)
    {
        if (item is null) throw new ArgumentNullException(nameof(item));
        if (!item.IsEnabled) return "已禁用，无需延迟";
        if (item.Source == StartupSourceKind.RegistryRunOnce || item.Source == StartupSourceKind.RegistryRunOnceWow6432)
            return "仅执行一次，无需延迟";

        var (advice, reason) = Classify(item);
        return advice switch
        {
            Advice.Delay => $"建议延迟 {RecommendedDelaySeconds} 秒：{reason}",
            Advice.Keep => "建议保持立即启动：" + reason,
            _ => "无需延迟：计划任务按自身计划触发"
        };
    }

    /// <summary>建议延迟的启动项数量</summary>
    public static int CountDelayed(IEnumerable<StartupItem> items)
    {
        if (items is null) throw new ArgumentNullException(nameof(items));
        var count = 0;
        foreach (var item in items)
        {
            if (item.IsEnabled && item.Source != StartupSourceKind.ScheduledTask && Classify(item).Advice == Advice.Delay)
                count++;
        }

        return count;
    }

    private static (Advice Advice, string Reason) Classify(StartupItem item)
    {
        if (item.Source == StartupSourceKind.ScheduledTask) return (Advice.NotApplicable, string.Empty);

        var command = item.Command ?? string.Empty;
        var exe = ExtractExecutable(command);
        var fileName = string.IsNullOrWhiteSpace(exe) ? string.Empty : Path.GetFileName(exe);
        var publisher = item.Publisher ?? string.Empty;
        var haystack = (item.Name + " " + fileName + " " + exe + " " + publisher).ToLowerInvariant();

        if (ContainsAny(haystack, "security", "defender", "antivirus", "360", "huorong", "kaspersky", "bitdefender", "安全", "杀毒", "火绒"))
            return (Advice.Keep, "安全软件需要在开机时最先运行");

        if (ContainsAny(haystack, "ctfmon", "ime", "输入法", "language", "textservice"))
            return (Advice.Keep, "输入法 / 语言栏组件，保持立即启动");

        if (ContainsAny(haystack, "onedrive", "dropbox", "googledrive", "icloud", "坚果云", "云盘", "同步", "synology", "baidunetdisk"))
            return (Advice.Delay, "文件同步工具，延迟后不影响系统与日常使用");

        if (ContainsAny(haystack, "updater", "update", "更新", "升级"))
            return (Advice.Delay, "更新程序，延迟可避开开机磁盘峰值");

        if (ContainsAny(haystack, "steam", "epic", "wechat", "weixin", "qq", "dingtalk", "feishu", "lark", "telegram", "discord", "slack", "spotify", "网易云", "cloudmusic"))
            return (Advice.Delay, "日常应用，需要时手动打开即可");

        if (ContainsAny(haystack, "nvidia", "nvcontainer", "amd", "radeon", "intel", "igfx", "realtek", "audio", "audio", "synaptics", "touchpad", "bluetooth"))
            return (Advice.Keep, "硬件驱动 / 显卡控制面板相关组件");

        if (ContainsAny(haystack, "microsoft corporation", "windows", "system32", "syswow64"))
            return (Advice.Keep, "系统组件，保持立即启动");

        return (Advice.Delay, "非系统必备项，延迟后可按需手动启动");
    }

    private static bool ContainsAny(string text, params string[] keywords)
    {
        foreach (var keyword in keywords)
        {
            if (text.Contains(keyword, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    private static string? ExtractExecutable(string command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        var text = command.Trim();
        if (text[0] == '"')
        {
            var end = text.IndexOf('"', 1);
            return end > 1 ? text[1..end] : text.Trim('"');
        }

        var space = text.IndexOf(' ');
        return space > 0 ? text[..space] : text;
    }
}
