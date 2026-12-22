namespace MiniStew.Core.Models;

using System;

#region 弹窗拦截

/// <summary>
/// 弹窗拦截工作模式
/// </summary>
public enum PopupBlockerMode
{
    /// <summary>观察模式：只记录日志，不关闭任何窗口（默认）</summary>
    Observe = 0,

    /// <summary>拦截模式：命中规则后发送 WM_CLOSE（不结束进程）</summary>
    Block = 1
}

/// <summary>
/// 一条弹窗特征规则：进程名关键字 + 窗口标题关键字，两个条件同时满足才判定命中。
/// 空字符串表示该条件不参与判定。
/// </summary>
public sealed class PopupRule
{
    /// <summary>规则标识（内置规则固定，自定义规则自动生成）</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>规则展示名称</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>进程名关键字（不区分大小写，包含匹配）</summary>
    public string ProcessName { get; set; } = string.Empty;

    /// <summary>窗口标题关键字（不区分大小写，包含匹配）</summary>
    public string TitleKeyword { get; set; } = string.Empty;

    /// <summary>是否内置规则（内置规则不可删除，可停用）</summary>
    public bool IsBuiltIn { get; set; }

    /// <summary>规则是否参与匹配</summary>
    public bool Enabled { get; set; } = true;
}

/// <summary>
/// 白名单条目：命中后一律放行，不再关闭窗口
/// </summary>
public sealed class PopupWhitelistEntry
{
    /// <summary>进程名关键字（空表示匹配所有进程）</summary>
    public string ProcessName { get; set; } = string.Empty;

    /// <summary>窗口标题关键字（空表示匹配所有标题）</summary>
    public string TitleKeyword { get; set; } = string.Empty;

    /// <summary>备注（记录加入白名单的原因）</summary>
    public string Note { get; set; } = string.Empty;
}

/// <summary>
/// 弹窗拦截持久化配置（%LocalAppData%\MiniStew\popup-rules.json）
/// </summary>
public sealed class PopupBlockerSettings
{
    /// <summary>功能总开关，默认关闭，需用户显式开启</summary>
    public bool Enabled { get; set; }

    /// <summary>工作模式：Observe（默认）/ Block</summary>
    public string Mode { get; set; } = "Observe";

    /// <summary>规则库</summary>
    public List<PopupRule> Rules { get; set; } = new();

    /// <summary>白名单</summary>
    public List<PopupWhitelistEntry> Whitelist { get; set; } = new();

    /// <summary>内存中保留的最近拦截记录条数</summary>
    public int MaxRecentEvents { get; set; } = 200;
}

/// <summary>
/// 一次弹窗命中记录
/// </summary>
public sealed record PopupEventInfo(
    DateTime Time,
    int ProcessId,
    string ProcessName,
    string WindowTitle,
    string RuleId,
    string RuleName,
    string Action        // Observed / Closed / Whitelisted
);

/// <summary>
/// 弹窗拦截运行状态
/// </summary>
public sealed record PopupBlockerStatus(
    bool Running,
    bool Enabled,
    PopupBlockerMode Mode,
    int RuleCount,
    int EnabledRuleCount,
    int WhitelistCount,
    string RulesFilePath
);

#endregion

#region 浏览器主页保护

/// <summary>检查点类型</summary>
public enum BrowserCheckKind
{
    /// <summary>浏览器快捷方式（.lnk）</summary>
    Shortcut = 0,

    /// <summary>注册表启动页 / 主页 / 策略项</summary>
    Registry = 1,

    /// <summary>浏览器配置文件（Preferences / prefs.js）</summary>
    PreferenceFile = 2
}

/// <summary>检查结论</summary>
public enum BrowserHijackStatus
{
    /// <summary>正常</summary>
    Clean = 0,

    /// <summary>被篡改</summary>
    Tampered = 1,

    /// <summary>无法判定（未安装 / 无访问权限 / 解析失败）</summary>
    Unknown = 2
}

/// <summary>
/// 单个检查点结果
/// </summary>
public sealed record BrowserCheckItem(
    string Id,
    string BrowserName,
    BrowserCheckKind Kind,
    string Location,
    BrowserHijackStatus Status,
    string Evidence,
    string? ExpectedValue,
    bool CanRepair,
    string? RepairHint
);

/// <summary>
/// 浏览器主页保护检测报告
/// </summary>
public sealed record BrowserGuardReport(
    IReadOnlyList<BrowserCheckItem> Items,
    IReadOnlyList<string> Warnings,
    DateTime ScannedUtc,
    TimeSpan Duration)
{
    /// <summary>被篡改的检查点数量</summary>
    public int TamperedCount
    {
        get
        {
            int count = 0;
            foreach (var item in Items)
            {
                if (item.Status == BrowserHijackStatus.Tampered) count++;
            }
            return count;
        }
    }

    /// <summary>正常的检查点数量</summary>
    public int CleanCount
    {
        get
        {
            int count = 0;
            foreach (var item in Items)
            {
                if (item.Status == BrowserHijackStatus.Clean) count++;
            }
            return count;
        }
    }

    /// <summary>可直接一键修复的检查点数量</summary>
    public int RepairableCount
    {
        get
        {
            int count = 0;
            foreach (var item in Items)
            {
                if (item.Status == BrowserHijackStatus.Tampered && item.CanRepair) count++;
            }
            return count;
        }
    }

    /// <summary>是否存在被篡改项</summary>
    public bool IsHijacked => TamperedCount > 0;
}

/// <summary>
/// 单个检查点的修复结果
/// </summary>
public sealed record BrowserRepairOutcome(
    string Id,
    string Location,
    bool Success,
    string? BackupPath,
    string? Error
);

/// <summary>
/// 浏览器主页修复汇总结果
/// </summary>
public sealed record BrowserRepairResult(
    IReadOnlyList<BrowserRepairOutcome> Outcomes,
    string BackupDirectory)
{
    /// <summary>成功数量</summary>
    public int SuccessCount
    {
        get
        {
            int count = 0;
            foreach (var outcome in Outcomes)
            {
                if (outcome.Success) count++;
            }
            return count;
        }
    }

    /// <summary>失败数量</summary>
    public int FailedCount => Outcomes.Count - SuccessCount;
}

#endregion

#region 工具箱

/// <summary>截图模式</summary>
public enum CaptureMode
{
    /// <summary>全屏（含多显示器）</summary>
    FullScreen = 0,

    /// <summary>拖拽选区</summary>
    Region = 1,

    /// <summary>指定窗口</summary>
    Window = 2
}

/// <summary>
/// 屏幕抓取结果：BGRA 像素缓冲（32 位），由 UI 层转换为 Bitmap，Core 不依赖 GDI+。
/// </summary>
public sealed record ScreenCaptureResult(
    bool Success,
    int Width,
    int Height,
    byte[] Pixels,
    string Description,
    string? Error
);

/// <summary>可截图的顶层窗口描述</summary>
public sealed record WindowDescriptor(
    IntPtr Handle,
    string Title,
    string ProcessName
);

/// <summary>
/// 文件粉碎的单个文件结果
/// </summary>
public sealed record ShredFileOutcome(
    string Path,
    long SizeBytes,
    bool Success,
    string? Error
);

/// <summary>
/// 文件粉碎汇总结果
/// </summary>
public sealed record ShredResult(
    IReadOnlyList<ShredFileOutcome> Outcomes,
    int Passes,
    TimeSpan Duration)
{
    /// <summary>成功数量</summary>
    public int SuccessCount
    {
        get
        {
            int count = 0;
            foreach (var outcome in Outcomes)
            {
                if (outcome.Success) count++;
            }
            return count;
        }
    }

    /// <summary>失败数量</summary>
    public int FailedCount => Outcomes.Count - SuccessCount;

    /// <summary>已粉碎的字节数合计</summary>
    public long ShreddedBytes
    {
        get
        {
            long sum = 0;
            foreach (var outcome in Outcomes)
            {
                if (outcome.Success) sum += outcome.SizeBytes;
            }
            return sum;
        }
    }
}

/// <summary>
/// 一条剪贴板历史记录
/// </summary>
public sealed record ClipboardEntry(
    int Sequence,
    DateTime CapturedAt,
    string Preview,
    string Text
)
{
    /// <summary>字符数</summary>
    public int Length => Text.Length;
}

#endregion
