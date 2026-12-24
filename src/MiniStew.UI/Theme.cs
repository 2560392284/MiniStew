namespace MiniStew.UI;

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

/// <summary>
/// 统一视觉主题 —— 参照 OpenAI Codex 桌面应用的明暗层级与中性色阶：
/// 侧边栏比内容区更暗（#0f0f0f vs #111111），卡片在内容区之上柔和抬升（#181818），
/// 强调色克制地用于主操作与选中态（#339cff），文本与边框以中性灰为主。
/// </summary>
internal static class Theme
{
    /// <summary>高对比度主题开关（由设置页切换，影响文本与边框亮度）</summary>
    public static bool HighContrast { get; set; }

    #region Codex 语义色板

    /// <summary>侧边栏底色（实测 #0f0f0f，低于内容区一个层级）</summary>
    public static Color Sidebar => HighContrast ? Color.FromArgb(10, 10, 10) : Color.FromArgb(15, 15, 15);
    /// <summary>侧边栏选中行（实测 #1f1f1f）</summary>
    public static Color SidebarSelected => HighContrast ? Color.FromArgb(46, 46, 46) : Color.FromArgb(31, 31, 31);
    /// <summary>侧边栏悬停行（实测 #171717）</summary>
    public static Color SidebarHover => HighContrast ? Color.FromArgb(32, 32, 32) : Color.FromArgb(23, 23, 23);
    /// <summary>内容区底色（实测 #111111）</summary>
    public static Color Background => HighContrast ? Color.FromArgb(8, 8, 8) : Color.FromArgb(17, 17, 17);
    /// <summary>卡片 / 浮层表面（实测 #181818）</summary>
    public static Color Surface => HighContrast ? Color.FromArgb(18, 18, 18) : Color.FromArgb(24, 24, 24);
    /// <summary>控件次级表面（实测 #212121）</summary>
    public static Color SurfaceAlt => HighContrast ? Color.FromArgb(28, 28, 28) : Color.FromArgb(33, 33, 33);
    /// <summary>悬停 / 按下态表面（实测 #282828）</summary>
    public static Color Hover => HighContrast ? Color.FromArgb(42, 42, 42) : Color.FromArgb(40, 40, 40);
    /// <summary>细分隔线（实测 #303030）</summary>
    public static Color Border => HighContrast ? Color.FromArgb(68, 68, 68) : Color.FromArgb(48, 48, 48);
    /// <summary>更轻的边框（实测 #232323）</summary>
    public static Color BorderSubtle => HighContrast ? Color.FromArgb(48, 48, 48) : Color.FromArgb(35, 35, 35);

    /// <summary>Codex 强调蓝（实测 #339cff）</summary>
    public static Color Accent => HighContrast ? Color.FromArgb(102, 190, 255) : Color.FromArgb(51, 156, 255);
    public static Color AccentHover => HighContrast ? Color.FromArgb(140, 210, 255) : Color.FromArgb(88, 175, 255);
    public static Color AccentPressed => HighContrast ? Color.FromArgb(70, 160, 230) : Color.FromArgb(37, 128, 214);
    /// <summary>选中态的柔和底色（强调蓝 16% 混入内容底色）</summary>
    public static Color AccentTint => HighContrast ? Color.FromArgb(18, 38, 56) : Color.FromArgb(26, 40, 54);

    public static Color Danger => HighContrast ? Color.FromArgb(255, 110, 110) : Color.FromArgb(224, 96, 96);
    public static Color DangerHover => HighContrast ? Color.FromArgb(255, 140, 140) : Color.FromArgb(238, 118, 118);
    public static Color Success => HighContrast ? Color.FromArgb(110, 210, 140) : Color.FromArgb(92, 184, 122);
    public static Color SuccessHover => HighContrast ? Color.FromArgb(130, 230, 160) : Color.FromArgb(112, 200, 140);
    public static Color Warning => HighContrast ? Color.FromArgb(255, 200, 110) : Color.FromArgb(226, 172, 92);

    public static Color TextPrimary => HighContrast ? Color.White : Color.FromArgb(236, 236, 236);
    public static Color TextSecondary => HighContrast ? Color.FromArgb(200, 200, 200) : Color.FromArgb(163, 163, 163);
    public static Color TextMuted => HighContrast ? Color.FromArgb(160, 160, 160) : Color.FromArgb(120, 120, 120);
    public static Color TextOnAccent => HighContrast ? Color.Black : Color.White;

    public static Color GridBackground => HighContrast ? Color.FromArgb(10, 10, 10) : Color.FromArgb(20, 20, 20);
    public static Color GridHeader => HighContrast ? Color.FromArgb(22, 22, 22) : Color.FromArgb(30, 30, 30);
    public static Color GridLine => HighContrast ? Color.FromArgb(56, 56, 56) : Color.FromArgb(42, 42, 42);
    public static Color GridSelection => HighContrast ? Color.FromArgb(40, 80, 120) : Color.FromArgb(31, 58, 82);

    /// <summary>卡片圆角半径（Codex 卡片为 12px）</summary>
    public const int CardRadius = 12;
    /// <summary>控件圆角半径（Codex 按钮/输入框为 8px）</summary>
    public const int ControlRadius = 8;

    #endregion

    #region 字体

    public static readonly Font TitleFont = new("Microsoft YaHei UI", 16f, FontStyle.Bold);
    public static readonly Font SectionFont = new("Microsoft YaHei UI", 11.5f, FontStyle.Bold);
    public static readonly Font BodyFont = new("Microsoft YaHei UI", 9.5f, FontStyle.Regular);
    public static readonly Font SmallFont = new("Microsoft YaHei UI", 8.5f, FontStyle.Regular);
    public static readonly Font ButtonFont = new("Microsoft YaHei UI", 9.5f, FontStyle.Regular);
    public static readonly Font NavFont = new("Microsoft YaHei UI", 10.5f, FontStyle.Regular);
    public static readonly Font NavSelectedFont = new("Microsoft YaHei UI", 10.5f, FontStyle.Bold);
    public static readonly Font PrimaryActionFont = new("Microsoft YaHei UI", 11f, FontStyle.Bold);
    public static readonly Font MonoFont = new("Cascadia Mono", 9f, FontStyle.Regular);

    #endregion

    #region 按钮

    /// <summary>创建统一风格的次要按钮（Codex 的克制填充 + 悬停反馈）</summary>
    public static Button CreateButton(string text, Color? backColor = null, int width = 120, int height = 34)
    {
        var normal = backColor ?? SurfaceAlt;
        var button = new Button
        {
            Text = text,
            Width = width,
            Height = height,
            Font = ButtonFont,
            BackColor = normal,
            ForeColor = TextPrimary,
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            Margin = new Padding(0, 0, 10, 0),
            Padding = new Padding(4, 0, 4, 0)
        };

        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.BorderColor = normal == SurfaceAlt ? Border : normal;
        button.FlatAppearance.MouseOverBackColor = HoverColor(normal, true);
        button.FlatAppearance.MouseDownBackColor = PressedColor(normal, true);
        return button;
    }

    /// <summary>主操作按钮（强调蓝）</summary>
    public static Button CreatePrimaryButton(string text, int width = 140, int height = 36)
    {
        var button = CreateButton(text, Accent, width, height);
        button.Font = ButtonFont;
        button.ForeColor = TextOnAccent;
        return button;
    }

    /// <summary>统一外观开关按钮（次要表面 + 悬停反馈）</summary>
    public static void StyleToggleButton(Button button, string text)
    {
        button.Text = text;
        button.Width = 170;
        button.Height = 32;
        button.Font = ButtonFont;
        button.BackColor = SurfaceAlt;
        button.ForeColor = TextPrimary;
        button.FlatStyle = FlatStyle.Flat;
        button.UseVisualStyleBackColor = false;
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.BorderColor = Border;
        button.FlatAppearance.MouseOverBackColor = Hover;
        button.FlatAppearance.MouseDownBackColor = SurfaceAlt;
        button.Cursor = Cursors.Hand;
        button.TextAlign = ContentAlignment.MiddleCenter;
    }

    /// <summary>危险操作按钮（低饱和红）</summary>
    public static Button CreateDangerButton(string text, int width = 130, int height = 34)
        => CreateButton(text, Danger, width, height);

    private static Color HoverColor(Color normal, bool enabled)
    {
        if (!enabled) return normal;
        if (normal == Accent) return AccentHover;
        if (normal == Danger) return DangerHover;
        if (normal == Success) return SuccessHover;
        return Hover;
    }

    private static Color PressedColor(Color normal, bool enabled)
    {
        if (!enabled) return normal;
        if (normal == Accent) return AccentPressed;
        if (normal == Danger) return Color.FromArgb(192, 76, 76);
        if (normal == Success) return Color.FromArgb(72, 152, 100);
        return SurfaceAlt;
    }

    /// <summary>统一禁用态按钮配色（Codex 的低对比度灰阶，不依赖系统默认灰）</summary>
    public static void StyleDisabledButton(Button button, Color normal)
    {
        var disabledBack = HighContrast ? Color.FromArgb(24, 24, 24) : Color.FromArgb(32, 32, 32);
        button.Enabled = false;
        button.BackColor = disabledBack;
        button.ForeColor = TextMuted;
        button.FlatAppearance.BorderColor = BorderSubtle;
        button.FlatAppearance.MouseOverBackColor = disabledBack;
        button.FlatAppearance.MouseDownBackColor = disabledBack;
    }

    /// <summary>恢复统一启用态按钮配色</summary>
    public static void StyleEnabledButton(Button button, Color normal)
    {
        button.Enabled = true;
        button.BackColor = normal;
        button.ForeColor = normal == Accent ? TextOnAccent : TextPrimary;
        button.FlatAppearance.BorderColor = normal == SurfaceAlt ? Border : normal;
        button.FlatAppearance.MouseOverBackColor = HoverColor(normal, true);
        button.FlatAppearance.MouseDownBackColor = PressedColor(normal, true);
    }

    /// <summary>应用侧边栏导航项的选中 / 未选中状态</summary>
    public static void StyleNavButton(Button button, bool selected)
    {
        button.BackColor = selected ? SidebarSelected : Sidebar;
        button.ForeColor = selected ? TextPrimary : TextSecondary;
        button.Font = selected ? NavSelectedFont : NavFont;
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = selected ? SidebarSelected : SidebarHover;
        button.FlatAppearance.MouseDownBackColor = SidebarSelected;
    }

    #endregion

    #region 控件与容器

    /// <summary>创建带 1px 描边与柔和圆角的 Codex 卡片</summary>
    public static Panel CreateCard(DockStyle dock = DockStyle.Fill, int padding = 16)
    {
        var card = new Panel
        {
            BackColor = Surface,
            Dock = dock,
            Padding = new Padding(padding)
        };
        ApplyCardBorder(card);
        return card;
    }

    /// <summary>为已有面板应用 Codex 卡片边框（圆角 + 细描边）</summary>
    public static void ApplyCardBorder(Panel panel, int radius = CardRadius)
    {
        panel.Paint += (_, e) =>
        {
            var rect = new Rectangle(0, 0, panel.Width - 1, panel.Height - 1);
            if (rect.Width <= 0 || rect.Height <= 0) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = RoundedRect(rect, radius);
            using var pen = new Pen(Border);
            e.Graphics.DrawPath(pen, path);
        };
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

    /// <summary>创建分隔线（Codex 的 hairline 风格）</summary>
    public static Panel CreateDivider(bool horizontal = true)
        => new()
        {
            Dock = horizontal ? DockStyle.Top : DockStyle.Left,
            Height = horizontal ? 1 : 0,
            Width = horizontal ? 0 : 1,
            BackColor = BorderSubtle
        };

    /// <summary>统一下拉框外观</summary>
    public static void StyleComboBox(ComboBox combo)
    {
        combo.FlatStyle = FlatStyle.Flat;
        combo.BackColor = SurfaceAlt;
        combo.ForeColor = TextPrimary;
        combo.Font = BodyFont;
    }

    /// <summary>统一 TabControl 外观</summary>
    public static void StyleTabs(TabControl tabs)
    {
        tabs.Font = SmallFont;
        tabs.Padding = new Point(12, 6);
        tabs.BackColor = Background;
        tabs.Appearance = TabAppearance.FlatButtons;
    }

    /// <summary>Codex 风格的细条形进度条（自绘，完全绕开系统亮色进度条）</summary>
    public static void StyleProgressBar(DarkProgressBar bar)
    {
        bar.Style = ProgressBarStyle.Continuous;
        bar.BackColor = SurfaceAlt;
        bar.ForeColor = Accent;
    }

    /// <summary>自绘进度条：WinForms 原生 ProgressBar 在深色模式下会强制绘制浅灰背景。</summary>
    internal sealed class DarkProgressBar : ProgressBar
    {
        public DarkProgressBar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0014) // WM_ERASEBKGND：避免系统擦除成亮白色
            {
                using var g = Graphics.FromHdc(m.WParam);
                using var brush = new SolidBrush(SurfaceAlt);
                g.FillRectangle(brush, ClientRectangle);
                return;
            }

            base.WndProc(ref m);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var rect = ClientRectangle;
            using (var bg = new SolidBrush(SurfaceAlt))
                e.Graphics.FillRectangle(bg, rect);
            var width = Maximum > Minimum
                ? (int)Math.Round((double)(Value - Minimum) / (Maximum - Minimum) * rect.Width)
                : 0;
            if (width > 0)
            {
                using var fill = new SolidBrush(Accent);
                e.Graphics.FillRectangle(fill, rect.X, rect.Y, width, rect.Height);
            }
            using var border = new Pen(Border);
            e.Graphics.DrawRectangle(border, rect.X, rect.Y, rect.Width - 1, rect.Height - 1);
        }
    }

    /// <summary>
    /// 自绘深色标签视图：完全绕开 WinForms 原生 TabControl 的系统亮色标签行与边框，
    /// 由自绘标签行 + 内容面板切换实现。
    /// </summary>
    internal sealed class DarkTabView : Panel
    {
        private readonly TabStrip _strip;
        private readonly List<Control> _pages = new();
        private int _selected = -1;

            public DarkTabView()
            {
                Dock = DockStyle.Fill;
                BackColor = Surface;
                _strip = new TabStrip(this);
                Controls.Add(_strip);
                _strip.BringToFront();
            }

        public int SelectedIndex
        {
            get => _selected;
            set
            {
                if (value < 0 || value >= _pages.Count || value == _selected) return;
                _selected = value;
                for (var i = 0; i < _pages.Count; i++)
                    _pages[i].Visible = i == value;
                _strip.Invalidate();
            }
        }

            public void AddPage(string title, Control content)
            {
                var page = new Panel
                {
                    BackColor = Surface,
                    Padding = new Padding(0, 6, 0, 0),
                    Visible = _pages.Count == 0
                };
                content.Dock = DockStyle.Fill;
                page.Controls.Add(content);
                _pages.Add(page);
                Controls.Add(page);
                page.BringToFront();
                _strip.BringToFront();
                _strip.AddTitle(title);
                if (_selected < 0) _selected = 0;
                _strip.Invalidate();
            }

            protected override void OnLayout(LayoutEventArgs e)
            {
                base.OnLayout(e);
                var top = _strip.Height;
                foreach (var page in _pages)
                    page.SetBounds(0, top, ClientSize.Width, Math.Max(0, ClientSize.Height - top));
            }

        private sealed class TabStrip : Panel
        {
            private readonly DarkTabView _owner;
            private readonly List<string> _titles = new();

            public TabStrip(DarkTabView owner)
            {
                _owner = owner;
                Dock = DockStyle.Top;
                Height = 34;
                BackColor = Surface;
                Cursor = Cursors.Hand;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            }

            public void AddTitle(string title) => _titles.Add(title);

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                var x = 8;
                for (var i = 0; i < _titles.Count; i++)
                {
                    var width = (int)Math.Ceiling(e.Graphics.MeasureString(_titles[i], BodyFont).Width) + 28;
                    var selected = i == _owner.SelectedIndex;
                    var rect = new Rectangle(x, 4, width, Height - 10);
                    using (var brush = new SolidBrush(selected ? AccentTint : Surface))
                    using (var path = RoundedRect(rect, ControlRadius))
                        e.Graphics.FillPath(brush, path);
                    if (selected)
                    {
                        using var pen = new Pen(Accent, 1.5f);
                        using var path = RoundedRect(rect, ControlRadius);
                        e.Graphics.DrawPath(pen, path);
                    }
                    using var textBrush = new SolidBrush(selected ? Accent : TextSecondary);
                    using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    e.Graphics.DrawString(_titles[i], BodyFont, textBrush, rect, format);
                    x += width + 6;
                }
            }

            protected override void OnMouseClick(MouseEventArgs e)
            {
                base.OnMouseClick(e);
                var x = 8;
                for (var i = 0; i < _titles.Count; i++)
                {
                    var width = (int)Math.Ceiling(CreateGraphics().MeasureString(_titles[i], BodyFont).Width) + 28;
                    if (e.X >= x && e.X <= x + width)
                    {
                        _owner.SelectedIndex = i;
                        return;
                    }
                    x += width + 6;
                }
            }
        }
    }

    /// <summary>统一表格外观</summary>
    public static void StyleGrid(DataGridView grid)
    {
        grid.BackgroundColor = GridBackground;
        grid.BorderStyle = BorderStyle.None;
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.AdvancedCellBorderStyle.All = DataGridViewAdvancedCellBorderStyle.None;
        grid.GridColor = GridLine;
        grid.EnableHeadersVisualStyles = false;
        grid.RowHeadersVisible = false;
        grid.AllowUserToAddRows = false;
        grid.AllowUserToDeleteRows = false;
        grid.AllowUserToResizeRows = false;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.MultiSelect = true;
        grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grid.ColumnHeadersHeight = 34;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
        grid.ColumnHeadersDefaultCellStyle.BackColor = GridHeader;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = TextSecondary;
        grid.ColumnHeadersDefaultCellStyle.Font = SmallFont;
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = GridHeader;
        grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = TextSecondary;
        grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(6, 0, 6, 0);
        grid.DefaultCellStyle.BackColor = GridBackground;
        grid.DefaultCellStyle.ForeColor = TextPrimary;
        grid.DefaultCellStyle.SelectionBackColor = GridSelection;
        grid.DefaultCellStyle.SelectionForeColor = TextPrimary;
        grid.DefaultCellStyle.Font = BodyFont;
        grid.DefaultCellStyle.Padding = new Padding(6, 0, 6, 0);
        grid.RowTemplate.Height = 28;
    }

    internal static GraphicsPath RoundedRect(Rectangle rect, int radius)
    {
        var r = Math.Min(radius, Math.Min(rect.Width, rect.Height) / 2);
        var path = new GraphicsPath();
        if (r <= 0)
        {
            path.AddRectangle(rect);
            return path;
        }

        var d = r * 2;
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    #endregion
}
