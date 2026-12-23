namespace MiniStew.UI;

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

/// <summary>
/// 主窗口 —— 经典管家式布局：左侧导航（首页 / 加速 / 启动项 / 存储 / 工具箱 / 设置）+ 右侧内容面板。
/// 页面实例按需创建并复用，切换时只做显示切换，不重建控件。
/// </summary>
public class FormMain : Form
{
    private readonly Panel _contentHost = new();
    private readonly List<Button> _navButtons = new();

    private readonly HomePage _homePage = new();
    private AcceleratePage? _acceleratePage;
    private StartupPage? _startupPage;
    private StoragePage? _storagePage;
    private ToolsPage? _toolsPage;
    private SettingsPage? _settingsPage;

    private Control? _currentPage;

    public FormMain()
    {
        Text = "MiniStew — 轻量 PC 管家";
        Size = new Size(1120, 720);
        MinimumSize = new Size(900, 600);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Background;
        ForeColor = Theme.TextPrimary;
        Font = Theme.BodyFont;

        BuildLayout();

        _homePage.AccelerateRequested += (_, _) => ShowPage(1);

        ShowPage(0);
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Theme.Background
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200f));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        root.Controls.Add(BuildNavigation(), 0, 0);

        _contentHost.Dock = DockStyle.Fill;
        _contentHost.BackColor = Theme.Background;
        _contentHost.Padding = new Padding(0);
        root.Controls.Add(_contentHost, 1, 0);

        Controls.Add(root);
    }

    private Control BuildNavigation()
    {
        var nav = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Surface
        };

        var brand = new Panel
        {
            Dock = DockStyle.Top,
            Height = 76,
            BackColor = Theme.Surface,
            Padding = new Padding(18, 16, 18, 10)
        };

        var brandTitle = Theme.CreateLabel("MiniStew", Theme.TitleFont, Theme.TextPrimary, autoSize: false);
        brandTitle.Dock = DockStyle.Top;
        brandTitle.Height = 30;
        brandTitle.TextAlign = ContentAlignment.MiddleLeft;

        var brandSub = Theme.CreateLabel("轻量 PC 管家", Theme.SmallFont, Theme.TextSecondary, autoSize: false);
        brandSub.Dock = DockStyle.Top;
        brandSub.Height = 22;
        brandSub.TextAlign = ContentAlignment.MiddleLeft;

        brand.Controls.Add(brandSub);
        brand.Controls.Add(brandTitle);
        nav.Controls.Add(brand);

        var titles = new[] { "首页", "加速", "启动项", "存储", "工具箱", "设置" };

        // Dock=Top 按倒序添加，保证视觉顺序与 titles 一致
        for (var i = titles.Length - 1; i >= 0; i--)
        {
            var index = i;
            var button = new Button
            {
                Text = "    " + titles[i],
                Dock = DockStyle.Top,
                Height = 46,
                FlatStyle = FlatStyle.Flat,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = Theme.NavFont,
                ForeColor = Theme.TextPrimary,
                BackColor = Theme.Surface,
                Cursor = Cursors.Hand,
                TabStop = false
            };
            button.FlatAppearance.BorderSize = 0;
            button.FlatAppearance.MouseOverBackColor = Theme.SurfaceAlt;
            button.Click += (_, _) => ShowPage(index);

            nav.Controls.Add(button);
            _navButtons.Insert(0, button);
        }

        var footer = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 34,
            Text = "  v" + (typeof(FormMain).Assembly.GetName().Version?.ToString() ?? "1.0.0"),
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Theme.TextSecondary,
            Font = Theme.SmallFont
        };
        nav.Controls.Add(footer);

        return nav;
    }

    /// <summary>按导航序号切换页面（0=首页 1=加速 2=启动项 3=存储 4=工具箱 5=设置）</summary>
    private void ShowPage(int index)
    {
        var page = index switch
        {
            0 => (Control)_homePage,
            1 => _acceleratePage ??= new AcceleratePage(),
            2 => EnsureStartupPage(),
            3 => _storagePage ??= new StoragePage(),
            4 => _toolsPage ??= new ToolsPage(),
            5 => _settingsPage ??= new SettingsPage(),
            _ => _homePage
        };

        for (var i = 0; i < _navButtons.Count; i++)
        {
            var selected = i == index;
            _navButtons[i].BackColor = selected ? Color.FromArgb(0, 90, 158) : Theme.Surface;
            _navButtons[i].ForeColor = selected ? Color.White : Theme.TextPrimary;
            _navButtons[i].Font = selected ? Theme.NavSelectedFont : Theme.NavFont;
        }

        if (ReferenceEquals(_currentPage, page)) return;

        _contentHost.SuspendLayout();
        _contentHost.Controls.Clear();
        _currentPage = page;
        page.Dock = DockStyle.Fill;
        _contentHost.Controls.Add(page);
        _contentHost.ResumeLayout(true);
        page.Visible = true;
    }

    private StartupPage EnsureStartupPage()
    {
        if (_startupPage is null)
        {
            _startupPage = new StartupPage();
            _startupPage.RequestInitialLoad();
        }

        return _startupPage;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _homePage.Dispose();
            _acceleratePage?.Dispose();
            _startupPage?.Dispose();
            _storagePage?.Dispose();
            _toolsPage?.Dispose();
            _settingsPage?.Dispose();
        }

        base.Dispose(disposing);
    }
}
