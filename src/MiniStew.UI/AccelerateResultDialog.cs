namespace MiniStew.UI;

using System;
using System.Drawing;
using System.Windows.Forms;
using MiniStew.Core.Models;

/// <summary>
/// 一键加速 —— 执行结果面板：展示释放空间、清理项数、结束的进程与失败项。
/// </summary>
public sealed class AccelerateResultDialog : Form
{
    public AccelerateResultDialog(AccelerateReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        Text = report.Success ? "一键加速完成" : "一键加速完成（部分项目失败）";
        Width = 720;
        Height = 520;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = Theme.Background;
        ForeColor = Theme.TextPrimary;
        Font = Theme.BodyFont;

        var summary = new Label
        {
            Dock = DockStyle.Top,
            Height = 96,
            Padding = new Padding(18, 14, 18, 0),
            Font = Theme.SectionFont,
            ForeColor = report.Success ? Theme.Success : Theme.Warning,
            Text = $"共释放 {FormatBytes(report.ReleasedTotalBytes)}" + Environment.NewLine +
                   $"磁盘清理：{FormatBytes(report.ReleasedDiskBytes)}（{report.CleanedItemCount} 项，{report.FilesDeleted} 个文件）" + Environment.NewLine +
                   $"内存优化：{FormatBytes(report.ReleasedMemoryBytes)}    结束进程：{report.TerminatedProcesses.Count} 个    耗时：{report.Duration.TotalSeconds:F1} 秒"
        };

        var details = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = Theme.GridBackground,
            ForeColor = Theme.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle,
            Font = Theme.MonoFont,
            Text = BuildDetails(report)
        };

        var button = new Button
        {
            Text = "关闭",
            Dock = DockStyle.Right,
            Width = 110,
            BackColor = Theme.Accent,
            ForeColor = Theme.TextOnAccent,
            Font = Theme.ButtonFont,
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand,
            DialogResult = DialogResult.OK
        };
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.BorderColor = Theme.Accent;
        button.FlatAppearance.MouseOverBackColor = Theme.AccentHover;

        var buttonPanel = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 54,
            Padding = new Padding(16, 10, 16, 12)
        };
        buttonPanel.Controls.Add(button);

        Controls.Add(details);
        Controls.Add(summary);
        Controls.Add(buttonPanel);

        AcceptButton = button;
        CancelButton = button;
    }

    private static string BuildDetails(AccelerateReport report)
    {
        var builder = new System.Text.StringBuilder();
        builder.AppendLine("== 已结束的进程 ==");
        if (report.TerminatedProcesses.Count == 0)
        {
            builder.AppendLine("（无）");
        }
        else
        {
            foreach (var process in report.TerminatedProcesses)
            {
                builder.AppendLine(process);
            }
        }

        builder.AppendLine();
        builder.AppendLine("== 未完成 / 失败项 ==");
        if (report.Failures.Count == 0)
        {
            builder.AppendLine("（无）");
        }
        else
        {
            foreach (var failure in report.Failures)
            {
                builder.AppendLine(failure);
            }
        }

        return builder.ToString();
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "0 MB";
        var megabytes = bytes / 1024d / 1024d;
        if (megabytes < 1024d) return $"{megabytes:F1} MB";
        return $"{megabytes / 1024d:F2} GB（{megabytes:F0} MB）";
    }
}
