namespace MiniStew.UI;

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using MiniStew.Core.Services;

/// <summary>
/// 主窗口 —— Codex 风格双栏布局：更暗的侧边栏 + 内容区，细分隔线与克制的选中态。
/// 页面实例按需创建并复用，切换时只做显示切换，不重建控件。
/// </summary>
public class FormMain : Form
{
    private Panel _contentHost = null!;
    private readonly List<Button> _navButtons = new();

    private HomePage? _homePage;
    private AcceleratePage? _acceleratePage;
    private StartupPage? _startupPage;
    private StoragePage? _storagePage;
    private ToolsPage? _toolsPage;
    private SettingsPage? _settingsPage;

    private Control? _currentPage;
    private int _currentPageIndex;

    public FormMain()
    {
        Text = "MiniStew — 轻量 PC 管家";
        Size = new Size(1180, 760);
        MinimumSize = new Size(940, 620);
        StartPosition = FormStartPosition.CenterScreen;

        // 启动时恢复持久化的高对比度设置与自启状态
        Theme.HighContrast = AppSettings.Current.HighContrast;
        BackColor = Theme.Background;
        ForeColor = Theme.TextPrimary;
        Font = Theme.BodyFont;

        BuildLayout();
        ShowPage(0);
    }

    private HomePage EnsureHomePage()
    {
        if (_homePage is null)
        {
            _homePage = new HomePage();
            _homePage.AccelerateRequested += (_, _) => ShowPage(1);
        }

        return _homePage;
    }

    private void BuildLayout()
    {
        _navButtons.Clear();

        var host = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Background,
            Padding = new Padding(0)
        };
        _contentHost = host;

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
        root.Controls.Add(_contentHost, 1, 0);
        Controls.Add(root);
    }

    private Control BuildNavigation()
    {
        var nav = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Sidebar,
            Padding = new Padding(10, 0, 10, 0)
        };

        var brand = new Panel
        {
            Dock = DockStyle.Top,
            Height = 88,
            BackColor = Theme.Sidebar,
            Padding = new Padding(12, 22, 12, 12)
        };

        var brandTitle = Theme.CreateLabel("MiniStew", Theme.SectionFont, Theme.TextPrimary, autoSize: false);
        brandTitle.Dock = DockStyle.Top;
        brandTitle.Height = 26;
        brandTitle.TextAlign = ContentAlignment.MiddleLeft;

        var brandSub = Theme.CreateLabel("轻量 PC 管家", Theme.SmallFont, Theme.TextMuted, autoSize: false);
        brandSub.Dock = DockStyle.Top;
        brandSub.Height = 20;
        brandSub.TextAlign = ContentAlignment.MiddleLeft;

        brand.Controls.Add(brandSub);
        brand.Controls.Add(Theme.CreateDivider());
        brand.Controls.Add(brandTitle);
        var titles = new[] { "首页", "加速", "启动项", "存储", "工具箱", "设置" };

        // Dock=Top 按倒序添加，保证视觉顺序与 titles 一致
        for (var i = titles.Length - 1; i >= 0; i--)
        {
            var index = i;
            var button = new Button
            {
                Text = "  " + titles[i],
                Dock = DockStyle.Top,
                Height = 40,
                FlatStyle = FlatStyle.Flat,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = Theme.NavFont,
                ForeColor = Theme.TextSecondary,
                BackColor = Theme.Sidebar,
                Cursor = Cursors.Hand,
                TabStop = false
            };
            button.Margin = new Padding(0, 0, 0, 2);
            Theme.StyleNavButton(button, false);
            button.Click += (_, _) => ShowPage(index);

            nav.Controls.Add(button);
            _navButtons.Insert(0, button);
        }

        // Dock=Top 按倒序添加，品牌区位于最上方
        nav.Controls.Add(brand);

        var footer = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 40,
            Text = "  v" + (typeof(FormMain).Assembly.GetName().Version?.ToString() ?? "1.0.0") + "  ·  Codex 风格",
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Theme.TextMuted,
            Font = Theme.SmallFont
        };
        nav.Controls.Add(footer);
        nav.Controls.Add(Theme.CreateDivider());

        return nav;
    }

    /// <summary>按导航序号切换页面（0=首页 1=加速 2=启动项 3=存储 4=工具箱 5=设置）</summary>
    private void ShowPage(int index)
    {
        _currentPageIndex = index;
        var page = index switch
        {
            0 => (Control)EnsureHomePage(),
            1 => _acceleratePage ??= new AcceleratePage(),
            2 => EnsureStartupPage(),
            3 => _storagePage ??= new StoragePage(),
            4 => _toolsPage ??= new ToolsPage(),
            5 => EnsureSettingsPage(),
            _ => (Control)EnsureHomePage()
        };

        for (var i = 0; i < _navButtons.Count; i++)
        {
            var selected = i == index;
            Theme.StyleNavButton(_navButtons[i], selected);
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

    private SettingsPage EnsureSettingsPage()
    {
        if (_settingsPage is null)
        {
            _settingsPage = new SettingsPage();
            _settingsPage.ThemeChangeRequested += (_, _) => ApplyThemeChange();
        }

        return _settingsPage;
    }

    /// <summary>
    /// 高对比度主题切换后重建整个界面：色板是静态属性，重新构造控件使所有配色按新主题生效。
    /// </summary>
    private void ApplyThemeChange()
    {
        SuspendLayout();
        try
        {
            BackColor = Theme.Background;
            ForeColor = Theme.TextPrimary;

            _homePage?.Dispose();
            _acceleratePage?.Dispose();
            _startupPage?.Dispose();
            _storagePage?.Dispose();
            _toolsPage?.Dispose();
            _settingsPage?.Dispose();

            _homePage = null;
            _acceleratePage = null;
            _startupPage = null;
            _storagePage = null;
            _toolsPage = null;
            _settingsPage = null;
            _currentPage = null;

            _navButtons.Clear();
            Controls.Clear();
            BuildLayout();
            ShowPage(_currentPageIndex);
        }
        finally
        {
            ResumeLayout(true);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _homePage?.Dispose();
            _acceleratePage?.Dispose();
            _startupPage?.Dispose();
            _storagePage?.Dispose();
            _toolsPage?.Dispose();
            _settingsPage?.Dispose();
        }

        base.Dispose(disposing);
    }
}
