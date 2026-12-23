namespace MiniStew.UI;

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MiniStew.Core.Logging;
using MiniStew.Core.Models;
using MiniStew.Core.Tools;

/// <summary>
/// 工具箱页 —— 卡片式布局，四个工具入口：截图、文件粉碎、剪贴板历史、录屏（规划中）。
/// <para>所有异常均在页面内部隔离，任何工具失败都只体现为界面提示，不会影响主程序。</para>
/// </summary>
public class ToolsPage : UserControl
{
    /// <summary>剪贴板变化消息（AddClipboardFormatListener 投递）</summary>
    private const int WmClipboardUpdate = 0x031D;

    private readonly ScreenshotTool _screenshotTool = new();
    private readonly FileShredder _shredder = new();
    private readonly ClipboardHistoryTool _clipboardTool = new();

    private readonly ComboBox _cmbCaptureMode = new();
    private readonly Label _lblShotStatus = new();

    private readonly ListBox _lstShredFiles = new();
    private readonly ComboBox _cmbPasses = new();
    private readonly Label _lblShredStatus = new();
    private readonly Button _btnShred = new();
    private readonly List<string> _shredPaths = new();

    private readonly CheckBox _chkClipboardMonitor = new();
    private readonly ListBox _lstClipboard = new();
    private readonly Label _lblClipboardStatus = new();

    private bool _busy;

    public ToolsPage()
    {
        Dock = DockStyle.Fill;
        BackColor = Theme.Background;
        ForeColor = Theme.TextPrimary;
        Font = Theme.BodyFont;

        BuildLayout();
        RefreshShredList();
        RefreshClipboardList();
    }

    #region 布局

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Theme.Background,
            Padding = new Padding(20, 14, 20, 14)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52f));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        var header = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background };

        var title = Theme.CreateLabel("工具箱", Theme.TitleFont, Theme.TextPrimary, autoSize: false);
        title.Dock = DockStyle.Top;
        title.Height = 30;
        title.TextAlign = ContentAlignment.MiddleLeft;

        var subtitle = Theme.CreateLabel(
            "截图、文件粉碎、剪贴板历史与录屏，一个页面搞定日常小工具。",
            Theme.SmallFont,
            Theme.TextSecondary,
            autoSize: false);
        subtitle.Dock = DockStyle.Top;
        subtitle.Height = 20;
        subtitle.TextAlign = ContentAlignment.MiddleLeft;

        header.Controls.Add(subtitle);
        header.Controls.Add(title);
        root.Controls.Add(header, 0, 0);

        var cards = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            BackColor = Theme.Background
        };
        cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        cards.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
        cards.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));

        cards.Controls.Add(BuildScreenshotCard(), 0, 0);
        cards.Controls.Add(BuildShredderCard(), 1, 0);
        cards.Controls.Add(BuildClipboardCard(), 0, 1);
        cards.Controls.Add(BuildRecorderCard(), 1, 1);

        root.Controls.Add(cards, 0, 1);
        Controls.Add(root);
    }

    /// <summary>创建卡片外壳（标题 + 说明 + 内容区）</summary>
    private static TableLayoutPanel CreateCardShell(string title, string description, out Panel body)
    {
        var card = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = Theme.Surface,
            Padding = new Padding(16, 14, 16, 14),
            Margin = new Padding(0, 0, 12, 12)
        };
        card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        card.RowStyles.Add(new RowStyle(SizeType.Absolute, 26f));
        card.RowStyles.Add(new RowStyle(SizeType.Absolute, 34f));
        card.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        Theme.ApplyCardBorder(card);

        var titleLabel = Theme.CreateLabel(title, Theme.SectionFont, Theme.TextPrimary, autoSize: false);
        titleLabel.Dock = DockStyle.Fill;
        titleLabel.TextAlign = ContentAlignment.MiddleLeft;

        var descLabel = Theme.CreateLabel(description, Theme.SmallFont, Theme.TextSecondary, autoSize: false);
        descLabel.Dock = DockStyle.Fill;
        descLabel.TextAlign = ContentAlignment.TopLeft;

        body = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface };

        card.Controls.Add(titleLabel, 0, 0);
        card.Controls.Add(descLabel, 0, 1);
        card.Controls.Add(body, 0, 2);
        return card;
    }

    private Control BuildScreenshotCard()
    {
        var card = CreateCardShell("截图", "全屏 / 区域 / 窗口三种模式，保存为 PNG 或直接复制到剪贴板。", out var body);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            BackColor = Theme.Surface
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40f));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        var modeRow = new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.Surface, WrapContents = false };
        modeRow.Controls.Add(Theme.CreateLabel("截图模式：", Theme.SmallFont, Theme.TextSecondary));
        _cmbCaptureMode.DropDownStyle = ComboBoxStyle.DropDownList;
        _cmbCaptureMode.Width = 120;
        Theme.StyleComboBox(_cmbCaptureMode);
        _cmbCaptureMode.Items.AddRange(new object[] { "全屏", "区域", "窗口" });
        _cmbCaptureMode.SelectedIndex = 0;
        _cmbCaptureMode.Margin = new Padding(0, 2, 0, 0);
        modeRow.Controls.Add(_cmbCaptureMode);
        layout.Controls.Add(modeRow, 0, 0);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.Surface, WrapContents = false };
        var btnSaveShot = Theme.CreateButton("截图并保存 PNG", Theme.Accent, 138, 32);
        btnSaveShot.Click += async (_, _) => await RunUiTaskAsync("截图", () => DoCapture(saveToFile: true));
        var btnCopyShot = Theme.CreateButton("复制到剪贴板", Theme.SurfaceAlt, 124, 32);
        btnCopyShot.ForeColor = Theme.TextPrimary;
        btnCopyShot.Click += async (_, _) => await RunUiTaskAsync("截图", () => DoCapture(saveToFile: false));
        buttons.Controls.Add(btnSaveShot);
        buttons.Controls.Add(btnCopyShot);
        layout.Controls.Add(buttons, 0, 1);

        var hint = Theme.CreateLabel(ScreenshotTool.DefaultSaveDirectory, Theme.SmallFont, Theme.TextSecondary, autoSize: false);
        hint.Dock = DockStyle.Fill;
        hint.TextAlign = ContentAlignment.MiddleLeft;
        layout.Controls.Add(hint, 0, 3);

        _lblShotStatus.Text = "就绪";
        _lblShotStatus.Dock = DockStyle.Fill;
        _lblShotStatus.Font = Theme.SmallFont;
        _lblShotStatus.ForeColor = Theme.TextSecondary;
        _lblShotStatus.AutoSize = false;
        _lblShotStatus.TextAlign = ContentAlignment.MiddleLeft;
        layout.Controls.Add(_lblShotStatus, 0, 2);

        body.Controls.Add(layout);
        return card;
    }

    private Control BuildShredderCard()
    {
        var card = CreateCardShell("文件粉碎", "随机数据覆写后删除，降低被恢复的可能；覆写失败不会删除文件。", out var body);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            BackColor = Theme.Surface
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 22f));

        _lstShredFiles.Dock = DockStyle.Fill;
        _lstShredFiles.BackColor = Theme.GridBackground;
        _lstShredFiles.ForeColor = Theme.TextPrimary;
        _lstShredFiles.BorderStyle = BorderStyle.None;
        _lstShredFiles.Font = Theme.SmallFont;
        _lstShredFiles.IntegralHeight = false;
        layout.Controls.Add(_lstShredFiles, 0, 0);

        var passRow = new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.Surface, WrapContents = false };
        passRow.Controls.Add(Theme.CreateLabel("覆写次数：", Theme.SmallFont, Theme.TextSecondary));
        _cmbPasses.DropDownStyle = ComboBoxStyle.DropDownList;
        _cmbPasses.Width = 72;
        Theme.StyleComboBox(_cmbPasses);
        _cmbPasses.Items.AddRange(new object[] { "1 次", "3 次", "7 次" });
        _cmbPasses.SelectedIndex = 1;   // 默认 3 次
        _cmbPasses.Margin = new Padding(0, 2, 12, 0);
        passRow.Controls.Add(_cmbPasses);
        var btnAdd = Theme.CreateButton("添加文件…", Theme.SurfaceAlt, 104, 28);
        btnAdd.ForeColor = Theme.TextPrimary;
        btnAdd.Click += (_, _) => AddShredFiles();
        var btnClearList = Theme.CreateButton("移除所选", Theme.SurfaceAlt, 104, 28);
        btnClearList.ForeColor = Theme.TextPrimary;
        btnClearList.Click += (_, _) => RemoveSelectedShredFiles();
        passRow.Controls.Add(btnAdd);
        passRow.Controls.Add(btnClearList);
        layout.Controls.Add(passRow, 0, 1);

        var actionRow = new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.Surface, WrapContents = false };
        _btnShred.Text = "粉碎所选文件";
        _btnShred.Width = 138;
        _btnShred.Height = 32;
        _btnShred.Font = Theme.ButtonFont;
        _btnShred.BackColor = Theme.Danger;
        _btnShred.ForeColor = Color.White;
        _btnShred.FlatStyle = FlatStyle.Flat;
        _btnShred.UseVisualStyleBackColor = false;
        _btnShred.Cursor = Cursors.Hand;
        _btnShred.FlatAppearance.BorderSize = 1;
        _btnShred.FlatAppearance.BorderColor = Theme.Danger;
        _btnShred.FlatAppearance.MouseOverBackColor = Theme.DangerHover;
        _btnShred.Click += async (_, _) => await OnShredClickedAsync();
        actionRow.Controls.Add(_btnShred);
        layout.Controls.Add(actionRow, 0, 2);

        _lblShredStatus.Text = "未选择文件";
        _lblShredStatus.Dock = DockStyle.Fill;
        _lblShredStatus.Font = Theme.SmallFont;
        _lblShredStatus.ForeColor = Theme.TextSecondary;
        _lblShredStatus.AutoSize = false;
        _lblShredStatus.TextAlign = ContentAlignment.MiddleLeft;
        layout.Controls.Add(_lblShredStatus, 0, 3);

        var warn = Theme.CreateLabel("高危操作：粉碎后无法通过回收站恢复", Theme.SmallFont, Theme.Danger, autoSize: false);
        warn.Dock = DockStyle.Fill;
        warn.TextAlign = ContentAlignment.MiddleLeft;
        layout.Controls.Add(warn, 0, 4);

        body.Controls.Add(layout);
        return card;
    }

    private Control BuildClipboardCard()
    {
        var card = CreateCardShell("剪贴板历史", "监听剪贴板文本变化，最多保留最近 50 条，仅存于内存。", out var body);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            BackColor = Theme.Surface
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30f));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 22f));

        _chkClipboardMonitor.Text = "开启剪贴板监听（默认关闭）";
        _chkClipboardMonitor.Dock = DockStyle.Fill;
        _chkClipboardMonitor.Font = Theme.SmallFont;
        _chkClipboardMonitor.ForeColor = Theme.TextPrimary;
        _chkClipboardMonitor.BackColor = Theme.Surface;
        _chkClipboardMonitor.Checked = false;
        _chkClipboardMonitor.CheckedChanged += (_, _) => ToggleClipboardMonitor();
        layout.Controls.Add(_chkClipboardMonitor, 0, 0);

        _lstClipboard.Dock = DockStyle.Fill;
        _lstClipboard.BackColor = Theme.GridBackground;
        _lstClipboard.ForeColor = Theme.TextPrimary;
        _lstClipboard.BorderStyle = BorderStyle.None;
        _lstClipboard.Font = Theme.SmallFont;
        _lstClipboard.IntegralHeight = false;
        _lstClipboard.DoubleClick += (_, _) => RestoreSelectedClipboardEntry();
        layout.Controls.Add(_lstClipboard, 0, 1);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.Surface, WrapContents = false };
        var btnRestore = Theme.CreateButton("回填到剪贴板", Theme.Accent, 128, 30);
        btnRestore.Click += (_, _) => RestoreSelectedClipboardEntry();
        var btnClear = Theme.CreateButton("清空历史", Theme.SurfaceAlt, 104, 30);
        btnClear.Click += (_, _) => ClearClipboardHistory();
        var btnGrab = Theme.CreateButton("抓取当前", Theme.SurfaceAlt, 96, 30);
        btnGrab.Click += (_, _) => GrabClipboardNow();
        buttons.Controls.Add(btnRestore);
        buttons.Controls.Add(btnClear);
        buttons.Controls.Add(btnGrab);
        layout.Controls.Add(buttons, 0, 2);

        _lblClipboardStatus.Text = "监听已关闭，历史 0 条";
        _lblClipboardStatus.Dock = DockStyle.Fill;
        _lblClipboardStatus.Font = Theme.SmallFont;
        _lblClipboardStatus.ForeColor = Theme.TextSecondary;
        _lblClipboardStatus.AutoSize = false;
        _lblClipboardStatus.TextAlign = ContentAlignment.MiddleLeft;
        layout.Controls.Add(_lblClipboardStatus, 0, 3);

        body.Controls.Add(layout);
        return card;
    }

    private Control BuildRecorderCard()
    {
        var card = CreateCardShell("录屏", "录制屏幕并导出视频文件。", out var body);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = Theme.Surface
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40f));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        var badge = Theme.CreateLabel("状态：规划中（即将推出）", Theme.SectionFont, Theme.TextSecondary, autoSize: false);
        badge.Dock = DockStyle.Fill;
        badge.TextAlign = ContentAlignment.MiddleLeft;
        layout.Controls.Add(badge, 0, 0);

        var disabled = Theme.CreateButton("开始录屏", Theme.SurfaceAlt, 120, 32);
        Theme.StyleDisabledButton(disabled, Theme.SurfaceAlt);
        disabled.Cursor = Cursors.Default;
        var buttonRow = new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.Surface, WrapContents = false };
        buttonRow.Controls.Add(disabled);
        layout.Controls.Add(buttonRow, 0, 1);

        var note = Theme.CreateLabel("录屏功能尚未实现，本卡片不可点击。", Theme.SmallFont, Theme.TextSecondary, autoSize: false);
        note.Dock = DockStyle.Fill;
        note.TextAlign = ContentAlignment.TopLeft;
        layout.Controls.Add(note, 0, 2);

        body.Controls.Add(layout);
        return card;
    }

    #endregion

    #region 截图

    private async Task RunUiTaskAsync(string actionName, Action action)
    {
        if (_busy) return;

        _busy = true;
        try
        {
            await Task.Yield();
            action();
        }
        catch (Exception ex)
        {
            FileLogger.Warn($"{actionName}执行异常", ex);
            _lblShotStatus.Text = $"{actionName}失败：{ex.Message}";
        }
        finally
        {
            _busy = false;
        }
    }

    private CaptureMode GetCaptureMode()
    {
        return _cmbCaptureMode.SelectedIndex switch
        {
            1 => CaptureMode.Region,
            2 => CaptureMode.Window,
            _ => CaptureMode.FullScreen
        };
    }

    private void DoCapture(bool saveToFile)
    {
        var mode = GetCaptureMode();

        using var bitmap = AcquireBitmap(mode);
        if (bitmap is null)
        {
            return;
        }

        if (saveToFile)
        {
            if (!ScreenshotTool.EnsureSaveDirectory(out var error))
            {
                _lblShotStatus.Text = "创建截图目录失败：" + error;
                return;
            }

            var path = ScreenshotTool.BuildSavePath(DateTime.Now);
            bitmap.Save(path, ImageFormat.Png);
            _lblShotStatus.Text = $"已保存 {bitmap.Width}×{bitmap.Height}：{path}";
            FileLogger.Info($"截图已保存：{path}");
        }
        else
        {
            Clipboard.SetImage(bitmap);
            _lblShotStatus.Text = $"已复制到剪贴板 {bitmap.Width}×{bitmap.Height}";
        }
    }

    private Bitmap? AcquireBitmap(CaptureMode mode)
    {
        ScreenCaptureResult result;

        switch (mode)
        {
            case CaptureMode.Region:
            {
                using var overlay = new RegionOverlayForm();
                if (overlay.ShowDialog(this) != DialogResult.OK)
                {
                    _lblShotStatus.Text = "已取消区域截图";
                    return null;
                }

                var selection = overlay.Selection;
                result = _screenshotTool.CaptureRegion(selection.X, selection.Y, selection.Width, selection.Height);
                break;
            }

            case CaptureMode.Window:
            {
                var windows = _screenshotTool.EnumerateTopLevelWindows();
                if (windows.Count == 0)
                {
                    _lblShotStatus.Text = "没有找到可截图的窗口";
                    return null;
                }

                using var picker = new WindowPickerDialog(windows);
                if (picker.ShowDialog(this) != DialogResult.OK || picker.Selected is null)
                {
                    _lblShotStatus.Text = "已取消窗口截图";
                    return null;
                }

                result = _screenshotTool.CaptureWindow(picker.Selected.Handle);
                break;
            }

            default:
                result = _screenshotTool.CaptureFullScreen();
                break;
        }

        if (!result.Success)
        {
            _lblShotStatus.Text = "截图失败：" + (result.Error ?? "未知错误");
            return null;
        }

        return ToBitmap(result);
    }

    private static Bitmap ToBitmap(ScreenCaptureResult result)
    {
        var bitmap = new Bitmap(result.Width, result.Height, PixelFormat.Format32bppArgb);
        var data = bitmap.LockBits(
            new Rectangle(0, 0, result.Width, result.Height),
            ImageLockMode.WriteOnly,
            PixelFormat.Format32bppArgb);

        try
        {
            var stride = result.Width * 4;
            for (var y = 0; y < result.Height; y++)
            {
                Marshal.Copy(result.Pixels, y * stride, data.Scan0 + (y * data.Stride), stride);
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        return bitmap;
    }

    #endregion

    #region 文件粉碎

    private void AddShredFiles()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "选择要粉碎的文件",
            Multiselect = true,
            CheckFileExists = true,
            Filter = "所有文件 (*.*)|*.*"
        };

        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.FileNames.Length == 0)
        {
            return;
        }

        foreach (var path in dialog.FileNames)
        {
            if (!_shredPaths.Contains(path))
            {
                _shredPaths.Add(path);
            }
        }

        RefreshShredList();
    }

    private void RemoveSelectedShredFiles()
    {
        var selected = new List<string>();

        foreach (var item in _lstShredFiles.SelectedItems)
        {
            if (item is string path)
            {
                selected.Add(path);
            }
        }

        if (selected.Count == 0)
        {
            _lblShredStatus.Text = "请先在列表中选择要移除的文件";
            return;
        }

        foreach (var path in selected)
        {
            _shredPaths.Remove(path);
        }

        RefreshShredList();
    }

    private void RefreshShredList()
    {
        _lstShredFiles.BeginUpdate();
        _lstShredFiles.Items.Clear();

        foreach (var path in _shredPaths)
        {
            _lstShredFiles.Items.Add(path);
        }

        _lstShredFiles.EndUpdate();
        _lblShredStatus.Text = _shredPaths.Count == 0
            ? "未选择文件"
            : $"已选择 {_shredPaths.Count} 个文件";
        SetShredButtonState(_shredPaths.Count > 0);
    }

    private async Task OnShredClickedAsync()
    {
        if (_busy) return;

        if (_shredPaths.Count == 0)
        {
            _lblShredStatus.Text = "请先添加要粉碎的文件";
            return;
        }

        var passes = _cmbPasses.SelectedIndex switch
        {
            0 => 1,
            2 => 7,
            _ => FileShredder.DefaultPasses
        };

        var files = new List<string>(_shredPaths);

        using (var confirm = new ShredConfirmDialog(files, passes))
        {
            if (confirm.ShowDialog(this) != DialogResult.OK || !confirm.Confirmed)
            {
                _lblShredStatus.Text = "已取消粉碎，" + files.Count + " 个文件未被修改";
                return;
            }
        }

        _busy = true;
        SetShredButtonState(false);
        _lblShredStatus.Text = "正在覆写…";

        try
        {
            var progress = new Progress<ShredFileOutcome>(outcome =>
            {
                _lblShredStatus.Text = outcome.Success
                    ? "已完成：" + System.IO.Path.GetFileName(outcome.Path)
                    : "失败（文件已保留）：" + System.IO.Path.GetFileName(outcome.Path) + " — " + outcome.Error;
            });

            var result = await Task.Run(() => _shredder.Shred(files, passes, progress, CancellationToken.None));

            foreach (var outcome in result.Outcomes)
            {
                if (outcome.Success)
                {
                    _shredPaths.Remove(outcome.Path);
                }
            }

            RefreshShredList();

            var summary = $"完成：成功 {result.SuccessCount} / 失败 {result.FailedCount}，{result.Passes} 次覆写，耗时 {result.Duration.TotalSeconds:F1} 秒";
            _lblShredStatus.Text = summary;
            FileLogger.Info("文件粉碎汇总：" + summary);
        }
        catch (Exception ex)
        {
            FileLogger.Warn("文件粉碎流程异常", ex);
            _lblShredStatus.Text = "粉碎失败：" + ex.Message;
        }
        finally
        {
            _busy = false;
            SetShredButtonState(_shredPaths.Count > 0);
        }
    }

    private void SetShredButtonState(bool enabled)
    {
        if (enabled) Theme.StyleEnabledButton(_btnShred, Theme.Danger);
        else Theme.StyleDisabledButton(_btnShred, Theme.Danger);
    }

    #endregion

    #region 剪贴板历史

    protected override void WndProc(ref Message m)
    {
        try
        {
            if (m.Msg == WmClipboardUpdate && _clipboardTool.IsMonitoring)
            {
                if (_clipboardTool.CaptureCurrent() > 0)
                {
                    RefreshClipboardList();
                }
            }
        }
        catch (Exception ex)
        {
            FileLogger.Warn("剪贴板消息处理异常", ex);
        }

        base.WndProc(ref m);
    }

    private void ToggleClipboardMonitor()
    {
        try
        {
            if (_chkClipboardMonitor.Checked)
            {
                // 访问 Handle 会创建窗口句柄，监听消息依赖它
                if (!_clipboardTool.Attach(Handle))
                {
                    _chkClipboardMonitor.Checked = false;
                    _lblClipboardStatus.Text = "开启失败：无法注册剪贴板监听";
                    return;
                }

                _lblClipboardStatus.Text = "监听已开启，历史 " + _clipboardTool.Count + " 条";
            }
            else
            {
                _clipboardTool.Detach();
                _lblClipboardStatus.Text = "监听已关闭，历史 " + _clipboardTool.Count + " 条";
            }
        }
        catch (Exception ex)
        {
            FileLogger.Warn("切换剪贴板监听失败", ex);
            _lblClipboardStatus.Text = "切换监听失败：" + ex.Message;
        }
    }

    private void GrabClipboardNow()
    {
        try
        {
            var added = _clipboardTool.CaptureCurrent();
            RefreshClipboardList();
            _lblClipboardStatus.Text = added > 0
                ? "已抓取当前剪贴板内容"
                : "当前剪贴板没有新的文本内容";
        }
        catch (Exception ex)
        {
            FileLogger.Warn("抓取剪贴板失败", ex);
            _lblClipboardStatus.Text = "抓取失败：" + ex.Message;
        }
    }

    private void RestoreSelectedClipboardEntry()
    {
        if (_lstClipboard.SelectedItem is not ClipboardListItem item)
        {
            _lblClipboardStatus.Text = "请先选择一条历史记录";
            return;
        }

        if (_clipboardTool.CopyToClipboard(item.Entry))
        {
            _lblClipboardStatus.Text = "已回填到剪贴板：" + item.Entry.Preview;
        }
        else
        {
            _lblClipboardStatus.Text = "回填失败：剪贴板被其他程序占用";
        }
    }

    private void ClearClipboardHistory()
    {
        _clipboardTool.Clear();
        RefreshClipboardList();
        _lblClipboardStatus.Text = "历史已清空（监听状态：" + (_clipboardTool.IsMonitoring ? "开启" : "关闭") + "）";
    }

    private void RefreshClipboardList()
    {
        var entries = _clipboardTool.Entries;

        _lstClipboard.BeginUpdate();
        _lstClipboard.Items.Clear();

        foreach (var entry in entries)
        {
            _lstClipboard.Items.Add(new ClipboardListItem(entry));
        }

        _lstClipboard.EndUpdate();

        if (_lblClipboardStatus.Text.Length == 0 || !_lblClipboardStatus.Text.StartsWith("已回填", StringComparison.Ordinal))
        {
            _lblClipboardStatus.Text = (_clipboardTool.IsMonitoring ? "监听中" : "监听已关闭")
                + "，历史 " + entries.Count + " / " + ClipboardHistoryTool.MaxEntries + " 条";
        }
    }

    /// <summary>剪贴板列表项包装，负责展示格式</summary>
    private sealed class ClipboardListItem
    {
        public ClipboardListItem(ClipboardEntry entry) => Entry = entry;

        public ClipboardEntry Entry { get; }

        public override string ToString()
        {
            var stamp = Entry.CapturedAt.ToString("HH:mm:ss");
            return stamp + "  " + Entry.Preview;
        }
    }

    #endregion

    #region 嵌套窗体

    /// <summary>全屏半透明遮罩选区窗体</summary>
    private sealed class RegionOverlayForm : Form
    {
        private Point _startPoint;
        private bool _dragging;
        private Rectangle _selection;

        public RegionOverlayForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = SystemInformation.VirtualScreen;
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = Color.Black;
            Opacity = 0.35;
            Cursor = Cursors.Cross;
            DoubleBuffered = true;
            KeyPreview = true;
        }

        public Rectangle Selection => _selection;

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Activate();
            Focus();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);

            if (e.Button != MouseButtons.Left) return;

            _dragging = true;
            _startPoint = e.Location;
            _selection = Rectangle.Empty;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            if (!_dragging) return;

            _selection = Rectangle.FromLTRB(
                Math.Min(_startPoint.X, e.X),
                Math.Min(_startPoint.Y, e.Y),
                Math.Max(_startPoint.X, e.X),
                Math.Max(_startPoint.Y, e.Y));
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);

            if (!_dragging) return;

            _dragging = false;

            if (_selection.Width < 8 || _selection.Height < 8)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }

            // 选区是窗体内部坐标，加上窗体原点换算成屏幕坐标
            _selection.Offset(Left, Top);
            DialogResult = DialogResult.OK;
            Close();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);

            if (e.KeyCode == Keys.Escape)
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            if (_selection.Width <= 0 || _selection.Height <= 0) return;

            using var pen = new Pen(Theme.Accent, 2f);
            e.Graphics.DrawRectangle(pen, _selection);

            var label = _selection.Width + " × " + _selection.Height;
            using var font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
            var size = e.Graphics.MeasureString(label, font);
            var textX = _selection.X + 6;
            var textY = Math.Max(4, _selection.Y - size.Height - 6);
            using var brush = new SolidBrush(Color.White);
            e.Graphics.DrawString(label, font, brush, textX, textY);
        }
    }

    /// <summary>窗口选择对话框</summary>
    private sealed class WindowPickerDialog : Form
    {
        private readonly ListBox _list = new();
        private readonly IReadOnlyList<WindowDescriptor> _windows;

        public WindowPickerDialog(IReadOnlyList<WindowDescriptor> windows)
        {
            _windows = windows;

            Text = "选择要截图的窗口";
            Size = new Size(600, 460);
            MinimumSize = new Size(480, 360);
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Background;
            ForeColor = Theme.TextPrimary;
            Font = Theme.BodyFont;
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = false;
            MinimizeBox = false;

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                BackColor = Theme.Background,
                Padding = new Padding(14)
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 26f));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 46f));

            var tip = Theme.CreateLabel($"共 {windows.Count} 个可截图窗口，双击或选中后点击“截图此窗口”。", Theme.SmallFont, Theme.TextSecondary, autoSize: false);
            tip.Dock = DockStyle.Fill;
            tip.TextAlign = ContentAlignment.MiddleLeft;
            root.Controls.Add(tip, 0, 0);

            _list.Dock = DockStyle.Fill;
            _list.BackColor = Theme.GridBackground;
            _list.ForeColor = Theme.TextPrimary;
            _list.BorderStyle = BorderStyle.None;
            _list.Font = Theme.BodyFont;
            _list.IntegralHeight = false;
            foreach (var window in windows)
            {
                _list.Items.Add(window.Title + "    [" + window.ProcessName + "]");
            }

            if (_list.Items.Count > 0) _list.SelectedIndex = 0;
            _list.DoubleClick += (_, _) => Accept();
            root.Controls.Add(_list, 0, 1);

            var buttons = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                BackColor = Theme.Background
            };

            var cancel = Theme.CreateButton("取消", Theme.SurfaceAlt, 96, 32);
            cancel.Click += (_, _) =>
            {
                DialogResult = DialogResult.Cancel;
                Close();
            };
            var ok = Theme.CreateButton("截图此窗口", Theme.Accent, 120, 32);
            ok.Click += (_, _) => Accept();

            buttons.Controls.Add(cancel);
            buttons.Controls.Add(ok);
            root.Controls.Add(buttons, 0, 2);

            Controls.Add(root);
            AcceptButton = ok;
            CancelButton = cancel;
        }

        public WindowDescriptor? Selected { get; private set; }

        private void Accept()
        {
            var index = _list.SelectedIndex;

            if (index < 0 || index >= _windows.Count)
            {
                return;
            }

            Selected = _windows[index];
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    /// <summary>文件粉碎红色高危确认对话框：必须手输“粉碎”才能执行</summary>
    private sealed class ShredConfirmDialog : Form
    {
        private const string Keyword = "粉碎";

        private readonly TextBox _input = new();
        private readonly Button _confirm = Theme.CreateButton("确认粉碎", Theme.Danger, 124, 34);

        public ShredConfirmDialog(IReadOnlyList<string> files, int passes)
        {
            Text = "高危操作确认 — 文件粉碎";
            Size = new Size(560, 460);
            MinimumSize = new Size(480, 400);
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Background;
            ForeColor = Theme.TextPrimary;
            Font = Theme.BodyFont;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 6,
                BackColor = Theme.Background,
                Padding = new Padding(16)
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 34f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 40f));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48f));

            var title = Theme.CreateLabel("此操作不可撤销", Theme.SectionFont, Theme.Danger, autoSize: false);
            title.Dock = DockStyle.Fill;
            title.TextAlign = ContentAlignment.MiddleLeft;
            root.Controls.Add(title, 0, 0);

            var summary = Theme.CreateLabel(
                $"将对以下 {files.Count} 个文件执行 {passes} 次随机覆写后永久删除（不进回收站）：",
                Theme.SmallFont,
                Theme.TextPrimary,
                autoSize: false);
            summary.Dock = DockStyle.Fill;
            summary.TextAlign = ContentAlignment.MiddleLeft;
            root.Controls.Add(summary, 0, 1);

            var list = new ListBox
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.GridBackground,
                ForeColor = Theme.TextPrimary,
                BorderStyle = BorderStyle.None,
                Font = Theme.SmallFont,
                IntegralHeight = false,
                SelectionMode = SelectionMode.None
            };
            foreach (var file in files)
            {
                list.Items.Add(file);
            }

            root.Controls.Add(list, 0, 2);

            var hint = Theme.CreateLabel($"请手动输入“{Keyword}”两个字以确认执行：", Theme.SmallFont, Theme.TextSecondary, autoSize: false);
            hint.Dock = DockStyle.Fill;
            hint.TextAlign = ContentAlignment.MiddleLeft;
            root.Controls.Add(hint, 0, 3);

            _input.Dock = DockStyle.Fill;
            _input.BackColor = Theme.SurfaceAlt;
            _input.ForeColor = Theme.TextPrimary;
            _input.BorderStyle = BorderStyle.FixedSingle;
            _input.Font = Theme.BodyFont;
            _input.TextChanged += (_, _) => UpdateConfirmState();
            root.Controls.Add(_input, 0, 4);

            var buttons = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                BackColor = Theme.Background
            };

            var cancel = Theme.CreateButton("取消", Theme.SurfaceAlt, 96, 34);
            cancel.Click += (_, _) =>
            {
                Confirmed = false;
                DialogResult = DialogResult.Cancel;
                Close();
            };

            Theme.StyleDisabledButton(_confirm, Theme.Danger);
            _confirm.Click += (_, _) =>
            {
                if (!string.Equals(_input.Text.Trim(), Keyword, StringComparison.Ordinal))
                {
                    return;
                }

                Confirmed = true;
                DialogResult = DialogResult.OK;
                Close();
            };

            buttons.Controls.Add(cancel);
            buttons.Controls.Add(_confirm);
            root.Controls.Add(buttons, 0, 5);

            Controls.Add(root);
            CancelButton = cancel;
        }

        public bool Confirmed { get; private set; }

        private void UpdateConfirmState()
        {
            var ready = string.Equals(_input.Text.Trim(), Keyword, StringComparison.Ordinal);
            if (ready) Theme.StyleEnabledButton(_confirm, Theme.Danger);
            else Theme.StyleDisabledButton(_confirm, Theme.Danger);
        }
    }

    #endregion

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            try
            {
                _clipboardTool.Dispose();
            }
            catch (Exception ex)
            {
                FileLogger.Warn("释放剪贴板工具失败", ex);
            }
        }

        base.Dispose(disposing);
    }
}
