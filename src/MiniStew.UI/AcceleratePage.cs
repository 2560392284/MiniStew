namespace MiniStew.UI;

using System;
using System.Drawing;
using System.Windows.Forms;
using MiniStew.Core.Logging;
using MiniStew.Core.Models;
using MiniStew.Core.Services;

/// <summary>
/// 加速页 —— 一键加速完整闭环：扫描预览 → 勾选 → 二次确认 → 执行 → 结果反馈。
/// 扫描与执行均通过 Async 方法在后台线程完成，UI 不冻结。
/// </summary>
public class AcceleratePage : UserControl
{
    private readonly AccelerationService _accelerationService = new();
    private readonly Button _buttonScan = new();
    private readonly Label _lblStatus = new();
    private readonly Label _lblResult = new();
    private bool _busy;

    public AcceleratePage()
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
            ColumnCount = 1,
            RowCount = 4,
            BackColor = Theme.Background,
            Padding = new Padding(20, 16, 20, 16)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58f));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 92f));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52f));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        var header = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background };
        var headerTitle = Theme.CreateLabel("一键加速", Theme.TitleFont, Theme.TextPrimary, autoSize: false);
        headerTitle.Dock = DockStyle.Top;
        headerTitle.Height = 34;
        headerTitle.TextAlign = ContentAlignment.MiddleLeft;
        var headerSub = Theme.CreateLabel("扫描、预览、确认后清理临时文件与缓存", Theme.SmallFont, Theme.TextSecondary, autoSize: false);
        headerSub.Dock = DockStyle.Top;
        headerSub.Height = 18;
        headerSub.TextAlign = ContentAlignment.MiddleLeft;
        header.Controls.Add(headerSub);
        header.Controls.Add(headerTitle);
        root.Controls.Add(header, 0, 0);

        var description = Theme.CreateCard(padding: 16);
        description.Margin = new Padding(0, 6, 0, 6);
        var descriptionText = Theme.CreateLabel(
            "扫描内容：系统与用户临时文件、回收站、浏览器缓存等可安全清理项，以及 CPU / 内存占用偏高的非关键进程。\r\n" +
            "安全策略：先扫描只统计、不删除；执行前在本页弹窗逐项确认；系统关键进程与受保护目录一律跳过。",
            Theme.BodyFont,
            Theme.TextSecondary,
            autoSize: false);
        descriptionText.Dock = DockStyle.Fill;
        descriptionText.TextAlign = ContentAlignment.MiddleLeft;
        description.Controls.Add(descriptionText);
        root.Controls.Add(description, 0, 1);

        var actionPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.Background
        };

        _buttonScan.Text = "开始扫描并加速";
        _buttonScan.Width = 170;
        _buttonScan.Height = 44;
        _buttonScan.Font = Theme.PrimaryActionFont;
        _buttonScan.BackColor = Theme.Accent;
        _buttonScan.ForeColor = Color.White;
        _buttonScan.FlatStyle = FlatStyle.Flat;
        _buttonScan.Cursor = Cursors.Hand;
        _buttonScan.UseVisualStyleBackColor = false;
        _buttonScan.FlatAppearance.BorderSize = 1;
        _buttonScan.FlatAppearance.BorderColor = Theme.Accent;
        _buttonScan.FlatAppearance.MouseOverBackColor = Theme.AccentHover;
        _buttonScan.FlatAppearance.MouseDownBackColor = Theme.AccentPressed;
        _buttonScan.Click += OnAccelerateClicked;

        _lblStatus.Text = "尚未执行加速。";
        _lblStatus.AutoSize = false;
        _lblStatus.Width = 520;
        _lblStatus.Height = 44;
        _lblStatus.TextAlign = ContentAlignment.MiddleLeft;
        _lblStatus.ForeColor = Theme.TextSecondary;

        actionPanel.Controls.Add(_buttonScan);
        actionPanel.Controls.Add(_lblStatus);
        root.Controls.Add(actionPanel, 0, 2);

        var resultCard = Theme.CreateCard(padding: 0);
        resultCard.Margin = new Padding(0, 8, 0, 0);
        _lblResult.Text = "上次执行结果会显示在这里。";
        _lblResult.Dock = DockStyle.Fill;
        _lblResult.BackColor = Theme.Surface;
        _lblResult.ForeColor = Theme.TextSecondary;
        _lblResult.Padding = new Padding(16);
        _lblResult.TextAlign = ContentAlignment.TopLeft;
        _lblResult.Font = Theme.BodyFont;
        resultCard.Controls.Add(_lblResult);
        root.Controls.Add(resultCard, 0, 3);

        Controls.Add(root);
    }

    private async void OnAccelerateClicked(object? sender, EventArgs e)
    {
        if (_busy) return;
        _busy = true;
        Theme.StyleDisabledButton(_buttonScan, Theme.Accent);
        var owner = FindForm();

        try
        {
            _lblStatus.Text = "正在扫描临时文件与高占用进程…";
            var plan = await _accelerationService.ScanAsync(8).ConfigureAwait(true);
            if (IsDisposed) return;

            using var dialog = new AccelerateDialog(plan);
            if (dialog.ShowDialog(owner) != DialogResult.OK)
            {
                _lblStatus.Text = "已取消本次加速，未做任何更改。";
                return;
            }

            var request = new AccelerateRequest(
                dialog.SelectedCleanupIds,
                dialog.SelectedProcessIds,
                TrimWorkingSets: true);

            _lblStatus.Text = "正在执行加速，请稍候…";
            _buttonScan.Text = "执行中…";

            var report = await _accelerationService.ExecuteAsync(plan, request).ConfigureAwait(true);
            if (IsDisposed) return;

            using (var resultDialog = new AccelerateResultDialog(report))
            {
                resultDialog.ShowDialog(owner);
            }

            _lblStatus.Text =
                $"加速完成：释放 {BytesToMegabytes(report.ReleasedTotalBytes)}（磁盘 {BytesToMegabytes(report.ReleasedDiskBytes)} + " +
                $"内存 {BytesToMegabytes(report.ReleasedMemoryBytes)}）。";

            _lblResult.Text =
                $"执行时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss}\r\n" +
                $"磁盘释放：{BytesToMegabytes(report.ReleasedDiskBytes)}\r\n" +
                $"内存释放：{BytesToMegabytes(report.ReleasedMemoryBytes)}\r\n" +
                $"清理项目：{report.CleanedItemCount} 项\r\n" +
                $"结束进程：{report.TerminatedProcesses.Count} 个\r\n" +
                $"失败 / 跳过：{report.Failures.Count} 项（受保护或权限不足）";
        }
        catch (Exception ex)
        {
            FileLogger.Error("一键加速流程失败", ex);
            _lblStatus.Text = "加速失败：" + ex.Message;
            MessageBox.Show(owner, "一键加速过程中发生错误：" + ex.Message, "错误",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _buttonScan.Text = "开始扫描并加速";
            Theme.StyleEnabledButton(_buttonScan, Theme.Accent);
            _busy = false;
        }
    }

    internal static string BytesToMegabytes(long bytes) => $"{bytes / 1024d / 1024d:F1} MB";
}
