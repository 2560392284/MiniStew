using System;
using System.Drawing;
using System.Windows.Forms;

namespace MiniStew.UI;

/// <summary>环形仪表盘控件 —— CPU / Memory / Disk 用量可视化</summary>
public class GaugeControl : UserControl
{
    private string _title;
    private string _subText = "% of usage";
    private double _percent;          // [0..1]
    private Color _colorHigh = Color.FromArgb(255, 80, 80);
    private Color _colorMid = Color.FromArgb(255, 180, 50);
    private Color _colorLow = Color.FromArgb(60, 180, 100);

    public GaugeControl(string title)
    {
        _title = title;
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
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var penTrack = new Pen(Color.FromArgb(70, 73, 76), 16);
        using var valueBrush = new SolidBrush(GetCurrentColor());
        using var penFill = new Pen(valueBrush, 16);
        using var fontTitle = new Font("Segoe UI Semibold", 13f, FontStyle.Regular, GraphicsUnit.Point);
        using var fontValue = new Font("Segoe UI Semibold", 26f, FontStyle.Bold, GraphicsUnit.Point);
        using var fontSub = new Font("Segoe UI", 10f, FontStyle.Regular, GraphicsUnit.Point);
        using var centerFormat = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
        };

        var cx = ClientSize.Width / 2;
        var cy = ClientSize.Height / 2 + 10;
        var r = Math.Min(cx, cy) - 30;
        if (r <= 0) return;

        // 轨道弧
        e.Graphics.DrawArc(penTrack, cx - r, cy - r, 2 * r, 2 * r, 135f, 270f);
        // 填充弧
        var sweep = (float)(_percent * 270d);
        e.Graphics.DrawArc(penFill, cx - r, cy - r, 2 * r, 2 * r, 135f, sweep);

        // 文字
        var titleRect = new RectangleF(ClientSize.Width / 2 - 60, 20, 120, 22);
        var valueRect = new RectangleF(ClientSize.Width / 2 - 40, cy + 20, 80, 40);
        var subRect = new RectangleF(ClientSize.Width / 2 - 90, cy + 60, 180, 20);

        e.Graphics.DrawString(_title, fontTitle, Brushes.WhiteSmoke, titleRect, centerFormat);
        e.Graphics.DrawString($"{Math.Round(_percent * 100, 1)}%", fontValue, valueBrush, valueRect, centerFormat);
        e.Graphics.DrawString(_subText, fontSub, Brushes.Gray, subRect, centerFormat);
    }

    /// <summary>按占用率返回当前配色（低/中/高）</summary>
    private Color GetCurrentColor() => _percent >= 0.8 ? _colorHigh : (_percent >= 0.5 ? _colorMid : _colorLow);
}
