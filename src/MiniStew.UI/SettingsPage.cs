namespace MiniStew.UI;

using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using MiniStew.Core.Logging;
using MiniStew.Core.Services;

/// <summary>
/// 设置页 —— 高对比度主题、开机自启、日志目录、启动项备份位置与安全策略说明。
/// </summary>
public class SettingsPage : UserControl
{
    /// <summary>主题切换后触发，由主窗口重建界面配色</summary>
    public event EventHandler? ThemeChangeRequested;

    private readonly Button _btnHighContrast = new();
    private readonly Button _btnAutoStart = new();
    private readonly Label _lblThemeState = new();
    private readonly Label _lblAutoStartState = new();

    public SettingsPage()
    {
        Dock = DockStyle.Fill;
        BackColor = Theme.Background;
        ForeColor = Theme.TextPrimary;
        Font = Theme.BodyFont;

        BuildLayout();
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            ColumnCount = 1,
            RowCount = 5,
            BackColor = Theme.Background,
            Padding = new Padding(20, 16, 20, 16)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58f));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 156f));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 156f));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 210f));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 160f));

        var header = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background };
        var headerTitle = Theme.CreateLabel("设置与关于", Theme.TitleFont, Theme.TextPrimary, autoSize: false);
        headerTitle.Dock = DockStyle.Top;
        headerTitle.Height = 34;
        headerTitle.TextAlign = ContentAlignment.MiddleLeft;
        var headerSub = Theme.CreateLabel("外观、开机自启、数据目录、安全策略与版本信息", Theme.SmallFont, Theme.TextSecondary, autoSize: false);
        headerSub.Dock = DockStyle.Top;
        headerSub.Height = 18;
        headerSub.TextAlign = ContentAlignment.MiddleLeft;
        header.Controls.Add(headerSub);
        header.Controls.Add(headerTitle);
        root.Controls.Add(header, 0, 0);

        root.Controls.Add(BuildGeneralCard(), 0, 1);
        root.Controls.Add(BuildPathCard(), 0, 2);
        root.Controls.Add(BuildSafetyCard(), 0, 3);
        root.Controls.Add(BuildAboutCard(), 0, 4);

        Controls.Add(root);
    }

    /// <summary>通用设置卡片 —— 高对比度主题 + 开机自启守护进程</summary>
    private Control BuildGeneralCard()
    {
        var card = Theme.CreateCard();
        card.Dock = DockStyle.Fill;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 3,
            BackColor = Theme.Surface
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34f));

        layout.Controls.Add(Theme.CreateLabel("外观", Theme.SectionFont, Theme.TextPrimary), 0, 0);
        layout.Controls.Add(Theme.CreateLabel("开机自启", Theme.SectionFont, Theme.TextPrimary), 1, 0);

        // 高对比度主题开关
        _lblThemeState.Text = Theme.HighContrast ? "已开启 · 文字与边框更亮" : "已关闭 · 使用 Codex 深色主题";
        _lblThemeState.ForeColor = Theme.TextSecondary;
        _lblThemeState.AutoSize = false;
        _lblThemeState.Dock = DockStyle.Fill;
        _lblThemeState.TextAlign = ContentAlignment.MiddleLeft;

        Theme.StyleToggleButton(_btnHighContrast, Theme.HighContrast ? "关闭高对比度" : "开启高对比度");
        _btnHighContrast.Click += (_, _) => ToggleHighContrast();

        // 开机自启守护进程开关
        var autoStartOn = AppSettings.Current.AutoStartService;
        _lblAutoStartState.Text = "开机时自动启动 MiniStew 守护进程";
        _lblAutoStartState.ForeColor = Theme.TextSecondary;
        _lblAutoStartState.AutoSize = false;
        _lblAutoStartState.Dock = DockStyle.Fill;
        _lblAutoStartState.TextAlign = ContentAlignment.MiddleLeft;

        Theme.StyleToggleButton(_btnAutoStart, autoStartOn ? "已开启 · 点击关闭" : "已关闭 · 点击开启");
        _btnAutoStart.Click += (_, _) => ToggleAutoStart();

        layout.Controls.Add(_lblThemeState, 0, 1);
        layout.Controls.Add(_lblAutoStartState, 1, 1);
        layout.Controls.Add(_btnHighContrast, 0, 2);
        layout.Controls.Add(_btnAutoStart, 1, 2);

        card.Controls.Add(layout);
        return card;
    }

    private void ToggleHighContrast()
    {
        Theme.HighContrast = !Theme.HighContrast;
        AppSettings.Current.HighContrast = Theme.HighContrast;
        AppSettings.Current.Save();
        FileLogger.Info("高对比度主题：" + (Theme.HighContrast ? "开启" : "关闭"));
        ThemeChangeRequested?.Invoke(this, EventArgs.Empty);
    }

    private void ToggleAutoStart()
    {
        var enable = AppSettings.Current.AutoStartService ? false : true;
        if (!AutostartManager.SetEnabled(enable, out var error))
        {
            MessageBox.Show(FindForm(), "设置开机自启失败：" + error, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        AppSettings.Current.AutoStartService = enable;
        AppSettings.Current.Save();
        _btnAutoStart.Text = enable ? "已开启 · 点击关闭" : "已关闭 · 点击开启";
    }

    private Control BuildPathCard()
    {
        var card = Theme.CreateCard();
        card.Dock = DockStyle.Fill;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            BackColor = Theme.Surface
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36f));

        layout.Controls.Add(Theme.CreateLabel("数据目录（默认 D:\\MiniStew\\Data，日志、设置与备份均存放于此）", Theme.SectionFont, Theme.TextPrimary), 0, 0);

        var logRow = new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.Surface, WrapContents = false };
        var logPath = Theme.CreateLabel(SafePath(() => FileLogger.LogDirectory), Theme.SmallFont, Theme.TextSecondary, autoSize: false);
        logPath.Width = 460;
        logPath.Height = 30;
        logPath.TextAlign = ContentAlignment.MiddleLeft;
        var openLog = Theme.CreateButton("打开日志目录", Theme.SurfaceAlt, 130, 30);
        openLog.ForeColor = Theme.TextPrimary;
        openLog.Click += (_, _) => OpenPath(SafePath(() => FileLogger.LogDirectory));
        logRow.Controls.Add(logPath);
        logRow.Controls.Add(openLog);
        layout.Controls.Add(logRow, 0, 1);

        layout.Controls.Add(Theme.CreateLabel("启动项备份目录（被禁用的启动项存放于此，可原样恢复）", Theme.SectionFont, Theme.TextPrimary), 0, 2);

        var backupRow = new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.Surface, WrapContents = false };
        var backupPath = Theme.CreateLabel(SafePath(() => new StartupManager().BackupRootDirectory), Theme.SmallFont, Theme.TextSecondary, autoSize: false);
        backupPath.Width = 460;
        backupPath.Height = 30;
        backupPath.TextAlign = ContentAlignment.MiddleLeft;
        var openBackup = Theme.CreateButton("打开备份目录", Theme.SurfaceAlt, 130, 30);
        openBackup.ForeColor = Theme.TextPrimary;
        openBackup.Click += (_, _) => OpenPath(SafePath(() => new StartupManager().BackupRootDirectory));
        backupRow.Controls.Add(backupPath);
        backupRow.Controls.Add(openBackup);
        layout.Controls.Add(backupRow, 0, 3);

        card.Controls.Add(layout);
        return card;
    }

    private Control BuildSafetyCard()
    {
        var card = Theme.CreateCard();

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Theme.Surface
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28f));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        layout.Controls.Add(Theme.CreateLabel("安全策略", Theme.SectionFont, Theme.TextPrimary), 0, 0);

        var text = Theme.CreateLabel(
            "· 一键加速：先扫描只统计，执行前逐项确认，系统关键进程与受保护目录一律跳过。\r\n" +
            "· 启动项管理：禁用不删除任何数据。注册表项移动到 HKCU\\Software\\MiniStew\\DisabledStartup，启动文件夹项移动到 MiniStew 备份目录，计划任务仅切换为禁用状态，三者均可原样恢复。\r\n" +
            "· 存储分析：删除一律走回收站（SHFileOperation + FOF_ALLOWUNDO），可从回收站还原；系统目录、pagefile.sys 等受保护路径拒绝删除。\r\n" +
            "· 长耗时扫描在后台线程执行，界面不冻结，可随时取消。",
            Theme.BodyFont,
            Theme.TextSecondary,
            autoSize: false);
        text.Dock = DockStyle.Fill;
        text.TextAlign = ContentAlignment.TopLeft;

        layout.Controls.Add(text, 0, 1);
        card.Controls.Add(layout);
        return card;
    }

    private Control BuildAboutCard()
    {
        var card = Theme.CreateCard();

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = Theme.Surface
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28f));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40f));

        layout.Controls.Add(Theme.CreateLabel("关于", Theme.SectionFont, Theme.TextPrimary), 0, 0);

        var info = Theme.CreateLabel(
            "MiniStew — 轻量 PC 管家  ·  版本 " + typeof(SettingsPage).Assembly.GetName().Version + "\r\n" +
            "技术栈：.NET 8 + WinForms，NativeAOT 兼容（无反射），全部 Win32 调用集中在 MiniStew.Core.Interop。\r\n" +
            "组件：MiniStew.Core（采集与服务）/ MiniStew.Service（后台守护与命令行验证）/ MiniStew.UI（界面）",
            Theme.BodyFont,
            Theme.TextSecondary,
            autoSize: false);
        info.Dock = DockStyle.Fill;
        info.TextAlign = ContentAlignment.TopLeft;

        var row = new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.Surface, FlowDirection = FlowDirection.LeftToRight, WrapContents = false };
        var openRecycle = Theme.CreateButton("打开回收站", Theme.SurfaceAlt, 120, 32);
        openRecycle.ForeColor = Theme.TextPrimary;
        openRecycle.Click += (_, _) => OpenPath("shell:RecycleBinFolder");
        var openData = Theme.CreateButton("打开 MiniStew 数据目录", Theme.SurfaceAlt, 170, 32);
        openData.ForeColor = Theme.TextPrimary;
        openData.Click += (_, _) => OpenPath(SafePath(() => AppDataPaths.Root));
        row.Controls.Add(openRecycle);
        row.Controls.Add(openData);

        layout.Controls.Add(info, 0, 1);
        layout.Controls.Add(row, 0, 2);

        card.Controls.Add(layout);
        return card;
    }

    private static string SafePath(Func<string> factory)
    {
        try
        {
            var path = factory();
            return string.IsNullOrWhiteSpace(path) ? "（未初始化）" : path;
        }
        catch (Exception ex)
        {
            return "（读取失败：" + ex.Message + "）";
        }
    }

    private void OpenPath(string path)
    {
        try
        {
            var target = path;
            if (Directory.Exists(target) || File.Exists(target) || target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
            {
                Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
                return;
            }

            var parent = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
            {
                Process.Start(new ProcessStartInfo(parent) { UseShellExecute = true });
                return;
            }

            MessageBox.Show(FindForm(), "路径暂不存在：" + target, "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(FindForm(), "打开失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
