namespace MiniStew.UI;

using System;
using System.Drawing;
using System.Windows.Forms;

/// <summary>
/// 统一的深色主题样式，供左侧导航与各功能页复用。
/// </summary>
internal static class Theme
{
    public static readonly Color Background = Color.FromArgb(35, 37, 39);
    public static readonly Color Surface = Color.FromArgb(45, 48, 51);
    public static readonly Color SurfaceAlt = Color.FromArgb(56, 60, 64);
    public static readonly Color Accent = Color.FromArgb(0, 120, 212);
    public static readonly Color AccentHover = Color.FromArgb(28, 145, 235);
    public static readonly Color Danger = Color.FromArgb(198, 62, 62);
    public static readonly Color Success = Color.FromArgb(66, 165, 96);
    public static readonly Color TextPrimary = Color.WhiteSmoke;
    public static readonly Color TextSecondary = Color.FromArgb(168, 174, 180);
    public static readonly Color GridBackground = Color.FromArgb(38, 41, 44);
    public static readonly Color GridHeader = Color.FromArgb(52, 56, 60);
    public static readonly Color GridLine = Color.FromArgb(62, 66, 70);

    public static readonly Font TitleFont = new("Microsoft YaHei UI", 15f, FontStyle.Bold);
    public static readonly Font SectionFont = new("Microsoft YaHei UI", 11f, FontStyle.Bold);
    public static readonly Font BodyFont = new("Microsoft YaHei UI", 9.5f, FontStyle.Regular);
    public static readonly Font SmallFont = new("Microsoft YaHei UI", 8.5f, FontStyle.Regular);
    public static readonly Font ButtonFont = new("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
    public static readonly Font NavFont = new("Microsoft YaHei UI", 10.5f, FontStyle.Regular);
    public static readonly Font NavSelectedFont = new("Microsoft YaHei UI", 10.5f, FontStyle.Bold);
    public static readonly Font PrimaryActionFont = new("Microsoft YaHei UI", 11f, FontStyle.Bold);

    /// <summary>创建统一样式的按钮</summary>
    public static Button CreateButton(string text, Color? backColor = null, int width = 120, int height = 34)
    {
        var button = new Button
        {
            Text = text,
            Width = width,
            Height = height,
            Font = ButtonFont,
            BackColor = backColor ?? Accent,
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            Margin = new Padding(0, 0, 10, 0)
        };

        button.FlatAppearance.BorderSize = 0;
        return button;
    }

    /// <summary>创建统一样式的文本标签</summary>
    public static Label CreateLabel(string text, Font? font = null, Color? color = null, bool autoSize = true)
        => new()
        {
            Text = text,
            Font = font ?? BodyFont,
            ForeColor = color ?? TextPrimary,
            AutoSize = autoSize,
            BackColor = Color.Transparent
        };

    /// <summary>统一表格外观</summary>
    public static void StyleGrid(DataGridView grid)
    {
        grid.BackgroundColor = GridBackground;
        grid.BorderStyle = BorderStyle.None;
        grid.GridColor = GridLine;
        grid.EnableHeadersVisualStyles = false;
        grid.RowHeadersVisible = false;
        grid.AllowUserToAddRows = false;
        grid.AllowUserToDeleteRows = false;
        grid.AllowUserToResizeRows = false;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.MultiSelect = true;
        grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grid.ColumnHeadersHeight = 32;
        grid.ColumnHeadersDefaultCellStyle.BackColor = GridHeader;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = TextPrimary;
        grid.ColumnHeadersDefaultCellStyle.Font = SmallFont;
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = GridHeader;
        grid.DefaultCellStyle.BackColor = GridBackground;
        grid.DefaultCellStyle.ForeColor = TextPrimary;
        grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(0, 90, 158);
        grid.DefaultCellStyle.SelectionForeColor = Color.White;
        grid.DefaultCellStyle.Font = BodyFont;
        grid.RowTemplate.Height = 26;
    }

    /// <summary>创建统一样式的分组面板</summary>
    public static Panel CreateCard()
        => new()
        {
            BackColor = Surface,
            Padding = new Padding(14),
            Dock = DockStyle.Fill
        };
}
