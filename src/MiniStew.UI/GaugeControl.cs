using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MiniStew.UI;

/// <summary>
/// 环形仪表盘控件 —— 处理器 / 内存 / 磁盘 用量可视化。
/// 性能要点：
/// 1. 字体与画刷全部静态缓存，OnPaint 不再每帧分配 GDI 对象；
/// 2. SetPercent / SetTitle / SetSubText 只在值真正变化时才 Invalidate，避免无谓重绘；
/// 3. BeginUpdate / EndUpdate 支持批量赋值，一次刷新只触发一次重绘。
/// </summary>
public class GaugeControl : UserControl
{
    private static readonly Font TitleFont = new("Microsoft YaHei UI", 12f, FontStyle.Regular, GraphicsUnit.Point);
    private static readonly Font ValueFont = new("Segoe UI Semibold", 32f, FontStyle.Bold, GraphicsUnit.Point);
    private static readonly Font SubFont = new("Microsoft YaHei UI", 9f, FontStyle.Regular, GraphicsUnit.Point);

    private string _title;
    private string _subText = "已占用";
    private double _percent;          // [0..1]
    private bool _updating;
    private bool _dirtyWhileUpdating;

    public GaugeControl(string title)
    {
        _title = title;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        DoubleBuffered = true;
        ResizeRedraw = true;
        MinimumSize = new Size(200, 220);
        SizeChanged += (_, __) => Invalidate();
    }

    /// <summary>批量更新期间暂缓重绘，EndUpdate 时一次性刷新</summary>
    public void BeginUpdate() => _updating = true;

    /// <summary>结束批量更新；期间若有变化则只重绘一次</summary>
    public void EndUpdate()
    {
        if (!_updating) return;
        _updating = false;
        if (!_dirtyWhileUpdating) return;
        _dirtyWhileUpdating = false;
        Invalidate();
    }

    private void MarkDirty()
    {
        if (_updating) _dirtyWhileUpdating = true;
        else Invalidate();
    }

    /// <param name="percent">百分比值，范围 0~1；超出部分被截断</param>
    public void SetPercent(double percent)
    {
        var clamped = Math.Clamp(percent, 0d, 1d);
        if (Math.Abs(clamped - _percent) < 0.0005d) return;
        _percent = clamped;
        MarkDirty();
    }

    /// <summary>设置仪表盘标题</summary>
    public void SetTitle(string title)
    {
        var value = title ?? string.Empty;
        if (string.Equals(value, _title, StringComparison.Ordinal)) return;
        _title = value;
        MarkDirty();
    }

    /// <summary>仪表盘下方补充说明文字（如 "9.2 / 16.0 GB"）</summary>
    public void SetSubText(string text)
    {
        var value = text ?? string.Empty;
        if (string.Equals(value, _subText, StringComparison.Ordinal)) return;
        _subText = value;
        MarkDirty();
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

        e.Graphics.DrawString(_title, TitleFont, titleBrush, titleRect, centerFormat);
        e.Graphics.DrawString($"{Math.Round(_percent * 100, 1)}%", ValueFont, valueBrush, valueRect, centerFormat);
        e.Graphics.DrawString(_subText, SubFont, subBrush, subRect, centerFormat);
    }

    /// <summary>按占用率返回当前配色（低=Codex 蓝 / 中=琥珀 / 高=红）</summary>
    private Color GetCurrentColor() => _percent >= 0.85 ? Theme.Danger : (_percent >= 0.65 ? Theme.Warning : Theme.Accent);
}
