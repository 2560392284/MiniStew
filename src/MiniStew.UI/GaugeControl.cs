using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MiniStew.UI;

/// <summary>环形仪表盘控件 —— CPU / Memory / Disk 用量可视化</summary>
public class GaugeControl : UserControl
{
    private string _title;
    private string _subText = "% of usage";
    private double _percent;          // [0..1]

    public GaugeControl(string title)
    {
        _title = title;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        DoubleBuffered = true;
        ResizeRedraw = true;
        MinimumSize = new Size(200, 220);
        SizeChanged += (_, __) => Invalidate();
    }

    /// <param name="percent">百分比值，范围 0~1；超出部分被截断</param>
    public void SetPercent(double percent)
    {
        _percent = Math.Clamp(percent, 0d, 1d);
        Invalidate();
    }

    /// <summary>设置仪表盘标题</summary>
    public void SetTitle(string title)
    {
        _title = title ?? string.Empty;
        Invalidate();
    }

    /// <summary>仪表盘下方补充说明文字（如 "9.2 / 16.0 GB"）</summary>
    public void SetSubText(string text)
    {
        _subText = text ?? string.Empty;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        var cardRect = new Rectangle(1, 1, Width - 2, Height - 2);
        using (var path = Theme.RoundedRect(cardRect, Theme.CardRadius))
        using (var cardBrush = new SolidBrush(Theme.Surface))
        using (var cardPen = new Pen(Theme.Border))
        {
            e.Graphics.FillPath(cardBrush, path);
            e.Graphics.DrawPath(cardPen, path);
        }

        using var valueBrush = new SolidBrush(GetCurrentColor());
        using var penTrack = new Pen(Theme.SurfaceAlt, 12);
        using var penFill = new Pen(valueBrush, 12) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var fontTitle = new Font("Microsoft YaHei UI", 12f, FontStyle.Regular, GraphicsUnit.Point);
        using var fontValue = new Font("Segoe UI Semibold", 32f, FontStyle.Bold, GraphicsUnit.Point);
        using var fontSub = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
        using var titleBrush = new SolidBrush(Theme.TextSecondary);
        using var subBrush = new SolidBrush(Theme.TextMuted);
        using var centerFormat = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
        };

        var cx = ClientSize.Width / 2;
        var cy = ClientSize.Height / 2 + 8;
        var r = Math.Min(cx, cy) - 44;
        if (r <= 0) return;

        // 轨道弧
        e.Graphics.DrawArc(penTrack, cx - r, cy - r, 2 * r, 2 * r, 135f, 270f);
        // 填充弧
        var sweep = (float)(_percent * 270d);
        if (sweep > 0.1f) e.Graphics.DrawArc(penFill, cx - r, cy - r, 2 * r, 2 * r, 135f, sweep);

        // 文字
        var titleRect = new RectangleF(0, 14, ClientSize.Width, 22);
        var valueRect = new RectangleF(0, cy - 24, ClientSize.Width, 48);
        var subRect = new RectangleF(0, cy + 48, ClientSize.Width, 22);

        e.Graphics.DrawString(_title, fontTitle, titleBrush, titleRect, centerFormat);
        e.Graphics.DrawString($"{Math.Round(_percent * 100, 1)}%", fontValue, valueBrush, valueRect, centerFormat);
        e.Graphics.DrawString(_subText, fontSub, subBrush, subRect, centerFormat);
    }

    /// <summary>按占用率返回当前配色（低=Codex 蓝 / 中=琥珀 / 高=红）</summary>
    private Color GetCurrentColor() => _percent >= 0.85 ? Theme.Danger : (_percent >= 0.65 ? Theme.Warning : Theme.Accent);
}
