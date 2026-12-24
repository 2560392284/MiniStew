namespace MiniStew.UI;

using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using MiniStew.Core.Collectors;
using MiniStew.Core.Ipc;
using MiniStew.Core.Logging;
using MiniStew.Core.Models;
using MiniStew.Core.Services;

/// <summary>
/// 首页概览页 —— 真实系统指标仪表盘。刷新由本页自带的 WinForms Timer 驱动，
/// 页面不可见时立即停止，不常驻后台。
/// </summary>
public class HomePage : UserControl
{
    private const int DefaultRefreshIntervalMs = 1500;

    private readonly SystemMetricsCollector _collector = new();
    private readonly System.Windows.Forms.Timer _refreshTimer = new();

    private readonly Label _lblStatus = new();
    private readonly Button _buttonAccelerate = new();
    private readonly GaugeControl _gaugeCpu = new("处理器");
    private readonly GaugeControl _gaugeMemory = new("内存");
    private readonly GaugeControl _gaugeDisk = new("磁盘");

    private bool _isRefreshing;
    private bool _disposed;

    /// <summary>用户点击「一键加速」时触发，由主窗口切换到加速页处理</summary>
    public event EventHandler? AccelerateRequested;

    public HomePage()
    {
        Dock = DockStyle.Fill;
        BackColor = Theme.Background;
        ForeColor = Theme.TextPrimary;
        Font = Theme.BodyFont;

        BuildLayout();

        var interval = AppSettings.Current.HomeRefreshIntervalMs;
        _refreshTimer.Interval = Math.Clamp(interval <= 0 ? DefaultRefreshIntervalMs : interval, 500, 10000);
        _refreshTimer.Tick += OnRefreshTick;
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = Theme.Background,
            Padding = new Padding(20, 16, 20, 16)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58f));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 96f));

        var header = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background };
        var headerTitle = Theme.CreateLabel("系统概览", Theme.TitleFont, Theme.TextPrimary, autoSize: false);
        headerTitle.Dock = DockStyle.Top;
        headerTitle.Height = 34;
        headerTitle.TextAlign = ContentAlignment.MiddleLeft;
        var headerSub = Theme.CreateLabel("实时系统指标与守护进程快照", Theme.SmallFont, Theme.TextSecondary, autoSize: false);
        headerSub.Dock = DockStyle.Top;
        headerSub.Height = 18;
        headerSub.TextAlign = ContentAlignment.MiddleLeft;
        header.Controls.Add(headerSub);
        header.Controls.Add(headerTitle);
        root.Controls.Add(header, 0, 0);

        var gaugeHost = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.Background,
            Padding = new Padding(0, 10, 0, 0)
        };

        foreach (var gauge in new[] { _gaugeCpu, _gaugeMemory, _gaugeDisk })
        {
            gauge.Size = new Size(270, 270);
            gauge.Margin = new Padding(0, 0, 24, 0);
            gaugeHost.Controls.Add(gauge);
        }

        root.Controls.Add(gaugeHost, 0, 1);

        var footer = Theme.CreateCard(padding: 0);
        footer.Dock = DockStyle.Fill;
        footer.Margin = new Padding(0, 8, 0, 0);
        footer.Padding = new Padding(0);

        _buttonAccelerate.Text = "一键加速";
        _buttonAccelerate.Width = 170;
        _buttonAccelerate.Height = 52;
        _buttonAccelerate.Dock = DockStyle.Left;
        _buttonAccelerate.Font = Theme.PrimaryActionFont;
        _buttonAccelerate.BackColor = Theme.Accent;
        _buttonAccelerate.ForeColor = Color.White;
        _buttonAccelerate.FlatStyle = FlatStyle.Flat;
        _buttonAccelerate.Cursor = Cursors.Hand;
        _buttonAccelerate.UseVisualStyleBackColor = false;
        _buttonAccelerate.FlatAppearance.BorderSize = 0;
        _buttonAccelerate.FlatAppearance.MouseOverBackColor = Theme.AccentHover;
        _buttonAccelerate.FlatAppearance.MouseDownBackColor = Theme.AccentPressed;
        _buttonAccelerate.Click += (_, _) => AccelerateRequested?.Invoke(this, EventArgs.Empty);

        _lblStatus.Text = "正在读取系统状态…";
        _lblStatus.AutoSize = false;
        _lblStatus.Dock = DockStyle.Fill;
        _lblStatus.TextAlign = ContentAlignment.MiddleLeft;
        _lblStatus.Padding = new Padding(18, 0, 0, 0);
        _lblStatus.ForeColor = Theme.TextSecondary;
        _lblStatus.Font = Theme.BodyFont;

        footer.Controls.Add(_lblStatus);
        footer.Controls.Add(_buttonAccelerate);
        footer.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Border);
            e.Graphics.DrawLine(pen, _buttonAccelerate.Width, 12, _buttonAccelerate.Width, footer.Height - 12);
        };
        root.Controls.Add(footer, 0, 2);

        Controls.Add(root);
    }

    #region 实时刷新

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);

        if (Visible)
        {
            _refreshTimer.Start();
            _ = RefreshSnapshotAsync();
        }
        else
        {
            _refreshTimer.Stop();
        }
    }

    private async void OnRefreshTick(object? sender, EventArgs e)
    {
        await RefreshSnapshotAsync().ConfigureAwait(true);
    }

    private async Task RefreshSnapshotAsync()
    {
        if (_disposed || _isRefreshing) return;

        _isRefreshing = true;
        try
        {
            // 优先复用守护进程的快照；守护进程未运行时自动回退本地采集
            var snapshot = await SnapshotIpc.TryReadSnapshotAsync().ConfigureAwait(true)
                           ?? await Task.Run(() => _collector.Collect(8)).ConfigureAwait(true);
            if (_disposed || IsDisposed) return;

            ApplySnapshot(snapshot);
        }
        catch (Exception ex)
        {
            FileLogger.Error("刷新系统快照失败", ex);
            _lblStatus.Text = "读取系统状态失败：" + ex.Message;
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    private void ApplySnapshot(SystemSnapshot snapshot)
    {
        // 三个仪表盘批量赋值，整个快照只触发一次重绘
        _gaugeCpu.BeginUpdate();
        _gaugeMemory.BeginUpdate();
        _gaugeDisk.BeginUpdate();

        try
        {
            _gaugeCpu.SetPercent(snapshot.CpuPercent / 100d);
            _gaugeCpu.SetSubText($"{snapshot.CpuPercent:F1}% 已占用");

            var memory = snapshot.Memory;
            _gaugeMemory.SetPercent((double)memory.PercentUsed / 100d);
            _gaugeMemory.SetSubText($"{memory.UsedGB:F1} / {memory.TotalGB:F1} GB");

            if (snapshot.Disks.Count > 0)
            {
                var systemDisk = snapshot.Disks[0];
                foreach (var disk in snapshot.Disks)
                {
                    if (char.ToUpperInvariant(disk.DriveLetter) == 'C')
                    {
                        systemDisk = disk;
                        break;
                    }
                }

                _gaugeDisk.SetTitle($"磁盘 {char.ToUpperInvariant(systemDisk.DriveLetter)}:");
                _gaugeDisk.SetPercent((double)systemDisk.PercentUsed / 100d);
                _gaugeDisk.SetSubText($"{systemDisk.FreeGB:F1} GB 可用");
            }
            else
            {
                _gaugeDisk.SetPercent(0d);
                _gaugeDisk.SetSubText("未检测到本地磁盘");
            }

            _lblStatus.Text = $"状态：{StatusText(snapshot.Status)}    处理器 {snapshot.CpuPercent:F1}%    " +
                              $"内存 {memory.UsedGB:F1}/{memory.TotalGB:F1} GB（{memory.PercentUsed:F1}%）    更新于 {snapshot.Timestamp:HH:mm:ss}";
        }
        finally
        {
            _gaugeCpu.EndUpdate();
            _gaugeMemory.EndUpdate();
            _gaugeDisk.EndUpdate();
        }
    }

    private static string StatusText(HealthStatus status) => status switch
    {
        HealthStatus.Healthy => "良好",
        HealthStatus.Warning => "偏高",
        HealthStatus.Critical => "紧张",
        _ => "未知"
    };

    #endregion

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _disposed = true;
            _refreshTimer.Stop();
            _refreshTimer.Tick -= OnRefreshTick;
            _refreshTimer.Dispose();
            _collector.Dispose();
        }

        base.Dispose(disposing);
    }
}
