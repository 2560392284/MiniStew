namespace MiniStew.UI;

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

/// <summary>
/// 通用二次确认对话框：醒目展示将要执行的操作与受影响的完整项目清单。
/// 所有禁用 / 删除 / 覆盖类操作必须经过本对话框确认。
/// </summary>
public class ConfirmListDialog : Form
{
    private readonly ListBox _list = new();

    public ConfirmListDialog(string title, string message, IReadOnlyList<string> items, string confirmText = "确认执行")
    {
        Text = title;
        Size = new Size(720, 480);
        MinimumSize = new Size(520, 360);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Background;
        ForeColor = Theme.TextPrimary;
        Font = Theme.BodyFont;
        ShowInTaskbar = false;
        MinimizeBox = false;
        MaximizeBox = false;

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(16),
            BackColor = Theme.Background
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 64f));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52f));

        var header = Theme.CreateLabel(message, Theme.BodyFont, Theme.TextPrimary, autoSize: false);
        header.Dock = DockStyle.Fill;
        header.TextAlign = ContentAlignment.MiddleLeft;
        root.Controls.Add(header, 0, 0);

        _list.Dock = DockStyle.Fill;
        _list.BackColor = Theme.GridBackground;
        _list.ForeColor = Theme.TextPrimary;
        _list.Font = Theme.SmallFont;
        _list.BorderStyle = BorderStyle.FixedSingle;
        _list.HorizontalScrollbar = true;
        foreach (var item in items) _list.Items.Add(item);
        _list.IntegralHeight = false;
        root.Controls.Add(_list, 0, 1);

        var footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            BackColor = Theme.Background,
            Padding = new Padding(0, 8, 0, 0)
        };

        var cancel = Theme.CreateButton("取消", Theme.SurfaceAlt, 100, 34);
        cancel.ForeColor = Theme.TextPrimary;
        cancel.DialogResult = DialogResult.Cancel;

        var confirm = Theme.CreateButton(confirmText, Theme.Accent, 130, 34);
        confirm.DialogResult = DialogResult.OK;

        footer.Controls.Add(cancel);
        footer.Controls.Add(confirm);
        root.Controls.Add(footer, 0, 2);

        Controls.Add(root);
        AcceptButton = confirm;
        CancelButton = cancel;
    }

    /// <summary>展示对话框，仅在用户确认时返回 true</summary>
    public static bool Confirm(IWin32Window? owner, string title, string message, IReadOnlyList<string> items, string confirmText = "确认执行")
    {
        using var dialog = new ConfirmListDialog(title, message, items, confirmText);
        return dialog.ShowDialog(owner) == DialogResult.OK;
    }
}
