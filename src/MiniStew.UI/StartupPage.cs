namespace MiniStew.UI;

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using MiniStew.Core.Logging;
using MiniStew.Core.Models;
using MiniStew.Core.Services;

/// <summary>
/// 启动项管理页 —— 表格展示注册表 Run/RunOnce、启动文件夹、计划任务四类启动项。
/// 禁用采用「移动到 MiniStew 备份位置」，完全可逆；所有操作前都有明确的二次确认。
/// </summary>
public class StartupPage : UserControl
{
    private readonly StartupManager _manager = new();
    private readonly DataGridView _grid = new();
    private readonly Label _lblStatus = new();
    private readonly Button _btnRefresh = new();
    private readonly Button _btnDisable = new();
    private readonly Button _btnEnable = new();
    private readonly Button _btnRestoreAll = new();
    private readonly Label _lblDelaySummary = new();

    private StartupEnumerationResult? _result;
    private bool _busy;
    private bool _initialLoadRequested;

    public StartupPage()
    {
        Dock = DockStyle.Fill;
        BackColor = Theme.Background;
        ForeColor = Theme.TextPrimary;
        Font = Theme.BodyFont;

        BuildLayout();
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            BackColor = Theme.Background,
            Padding = new Padding(20, 16, 20, 16)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58f));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 50f));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30f));

        var header = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background };
        var headerTitle = Theme.CreateLabel("启动项管理", Theme.TitleFont, Theme.TextPrimary, autoSize: false);
        headerTitle.Dock = DockStyle.Top;
        headerTitle.Height = 34;
        headerTitle.TextAlign = ContentAlignment.MiddleLeft;
        var headerSub = Theme.CreateLabel("注册表 Run/RunOnce、启动文件夹与计划任务", Theme.SmallFont, Theme.TextSecondary, autoSize: false);
        headerSub.Dock = DockStyle.Top;
        headerSub.Height = 18;
        headerSub.TextAlign = ContentAlignment.MiddleLeft;
        header.Controls.Add(headerSub);
        header.Controls.Add(headerTitle);
        root.Controls.Add(header, 0, 0);

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.Background
        };

        _btnRefresh.Text = "刷新列表";
        _btnRefresh.Width = 110;
        _btnRefresh.Click += async (_, _) => await LoadAsync().ConfigureAwait(true);

        _btnDisable.Text = "禁用选中项";
        _btnDisable.Width = 120;
        _btnDisable.BackColor = Theme.Danger;
        _btnDisable.Click += async (_, _) => await ToggleAsync(disable: true).ConfigureAwait(true);

        _btnEnable.Text = "恢复选中项";
        _btnEnable.Width = 120;
        _btnEnable.BackColor = Theme.Success;
        _btnEnable.Click += async (_, _) => await ToggleAsync(disable: false).ConfigureAwait(true);

        _btnRestoreAll.Text = "恢复全部备份";
        _btnRestoreAll.Width = 130;
        _btnRestoreAll.BackColor = Theme.SurfaceAlt;
        _btnRestoreAll.Click += async (_, _) => await RestoreAllAsync().ConfigureAwait(true);

        _lblDelaySummary.Font = Theme.SmallFont;
        _lblDelaySummary.ForeColor = Theme.TextSecondary;
        _lblDelaySummary.AutoSize = false;
        _lblDelaySummary.Height = 34;
        _lblDelaySummary.Width = 220;
        _lblDelaySummary.TextAlign = ContentAlignment.MiddleLeft;
        _lblDelaySummary.Margin = new Padding(6, 6, 0, 0);

        foreach (var button in new[] { _btnRefresh, _btnDisable, _btnEnable, _btnRestoreAll })
        {
            button.Height = 34;
            button.Font = Theme.ButtonFont;
            button.FlatStyle = FlatStyle.Flat;
            button.UseVisualStyleBackColor = false;
            button.FlatAppearance.BorderSize = 1;
            button.FlatAppearance.BorderColor = button.BackColor == Theme.SurfaceAlt ? Theme.Border : button.BackColor;
            button.FlatAppearance.MouseOverBackColor = button.BackColor == Theme.Danger ? Theme.DangerHover
                : (button.BackColor == Theme.Success ? Theme.SuccessHover : Theme.Hover);
            button.FlatAppearance.MouseDownBackColor = button.BackColor == Theme.SurfaceAlt ? Theme.SurfaceAlt : button.BackColor;
            button.Cursor = Cursors.Hand;
            button.Margin = new Padding(0, 6, 10, 0);
            toolbar.Controls.Add(button);
        }

        toolbar.Controls.Add(_lblDelaySummary);

        root.Controls.Add(toolbar, 0, 1);

        var gridCard = Theme.CreateCard(padding: 0);
        gridCard.Margin = new Padding(0, 4, 0, 4);
        Theme.StyleGrid(_grid);
        _grid.Dock = DockStyle.Fill;
        _grid.ReadOnly = false;
        _grid.Columns.Add(BuildCheckColumn());
        _grid.Columns.Add(BuildTextColumn("名称", 130, readonlyColumn: true));
        _grid.Columns.Add(BuildTextColumn("来源", 210, readonlyColumn: true));
        _grid.Columns.Add(BuildTextColumn("命令行", 300, readonlyColumn: true));
        _grid.Columns.Add(BuildTextColumn("发布者", 110, readonlyColumn: true));
        _grid.Columns.Add(BuildTextColumn("状态", 70, readonlyColumn: true));
        _grid.Columns.Add(BuildTextColumn("备注", 180, readonlyColumn: true));
        _grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_grid.IsCurrentCellDirty) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        gridCard.Controls.Add(_grid);
        root.Controls.Add(gridCard, 0, 2);

        _lblStatus.Text = "正在读取启动项…";
        _lblStatus.Dock = DockStyle.Fill;
        _lblStatus.TextAlign = ContentAlignment.MiddleLeft;
        _lblStatus.ForeColor = Theme.TextSecondary;
        _lblStatus.Font = Theme.SmallFont;
        root.Controls.Add(_lblStatus, 0, 3);

        Controls.Add(root);
    }

    private static DataGridViewCheckBoxColumn BuildCheckColumn()
        => new()
        {
            Name = "colCheck",
            HeaderText = "选择",
            Width = 50,
            FillWeight = 12,
            AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
            ReadOnly = false,
            FalseValue = false,
            TrueValue = true
        };

    private static DataGridViewTextBoxColumn BuildTextColumn(string header, int width, bool readonlyColumn)
        => new()
        {
            HeaderText = header,
            Width = width,
            ReadOnly = readonlyColumn,
            SortMode = DataGridViewColumnSortMode.NotSortable,
            DefaultCellStyle = new DataGridViewCellStyle
            {
                WrapMode = DataGridViewTriState.False,
                NullValue = string.Empty
            }
        };

    #region 采集

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible && !_initialLoadRequested)
        {
            RequestInitialLoad();
        }
    }

    /// <summary>确保页面首次显示时立即加载，不依赖 Visible 变更通知的触发时机</summary>
    public void RequestInitialLoad()
    {
        if (_initialLoadRequested) return;
        _initialLoadRequested = true;
        _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (_busy) return;
        _busy = true;
        SetBusy(true, "正在读取启动项（注册表 / 启动文件夹 / 计划任务）…");

        try
        {
            var result = await _manager.EnumerateAsync().ConfigureAwait(true);
            if (IsDisposed) return;

            _result = result;
            Populate(result);
        }
        catch (Exception ex)
        {
            FileLogger.Error("读取启动项失败", ex);
            _lblStatus.Text = "读取启动项失败：" + ex.Message;
            MessageBox.Show(FindForm(), "读取启动项失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _busy = false;
            SetBusy(false, null);
        }
    }

    private void Populate(StartupEnumerationResult result)
    {
        _grid.Rows.Clear();

        foreach (var item in result.Items)
        {
            var note = item.BlockReason
                       ?? (item.BackupLocation is null ? StartupDelayAdvisor.Suggest(item) : "备份：" + item.BackupLocation);

            var index = _grid.Rows.Add(
                false,
                item.Name,
                item.SourceLabel,
                item.Command,
                item.Publisher ?? "-",
                item.IsEnabled ? "已启用" : "已禁用",
                note);

            var row = _grid.Rows[index];
            row.Tag = item;
            if (!item.IsEnabled)
            {
                row.DefaultCellStyle.ForeColor = Theme.TextSecondary;
            }

            if (!item.CanToggle)
            {
                row.Cells[0].ReadOnly = true;
                row.DefaultCellStyle.ForeColor = Color.FromArgb(140, 120, 120);
            }
        }

        var delayedCount = StartupDelayAdvisor.CountDelayed(result.Items);
        _lblDelaySummary.Text = delayedCount > 0
            ? $"延迟建议：{delayedCount} 项可延后 {StartupDelayAdvisor.RecommendedDelaySeconds} 秒启动"
            : "延迟建议：暂无";

        var warningText = result.Warnings.Count > 0 ? $"    提示：{string.Join("；", result.Warnings)}" : string.Empty;
        _lblStatus.Text = $"共 {result.Items.Count} 项（已启用 {result.EnabledCount} / 已禁用 {result.DisabledCount}），" +
                          $"采集耗时 {result.Duration.TotalMilliseconds:F0} ms{warningText}";

        ApplyButtonState(_btnDisable, result.EnabledCount > 0, Theme.Danger);
        ApplyButtonState(_btnEnable, result.DisabledCount > 0, Theme.Success);
        ApplyButtonState(_btnRestoreAll, result.DisabledCount > 0, Theme.SurfaceAlt);
    }

    #endregion

    #region 禁用 / 恢复

    private async Task ToggleAsync(bool disable)
    {
        if (_busy) return;

        var ids = new List<string>();
        var descriptions = new List<string>();
        var skippedNotToggleable = 0;

        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (row.Tag is not StartupItem item) continue;
            if (!IsChecked(row)) continue;

            if (disable && !item.IsEnabled) continue;
            if (!disable && item.IsEnabled) continue;

            if (!item.CanToggle)
            {
                skippedNotToggleable++;
                continue;
            }

            ids.Add(item.Id);
            descriptions.Add($"{item.Name}    来源：{item.SourceLabel}");
        }

        if (ids.Count == 0)
        {
            var hint = skippedNotToggleable > 0
                ? $"勾选的 {skippedNotToggleable} 项需要管理员权限，无法操作。请以管理员身份重新运行 MiniStew。"
                : "请先勾选要操作的行（禁用只作用于「已启用」项，恢复只作用于「已禁用」项）。";
            MessageBox.Show(FindForm(), hint, "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var title = disable ? "禁用启动项确认" : "恢复启动项确认";
        var message = disable
            ? $"即将禁用以下 {ids.Count} 项启动项。\r\n禁用不会删除任何数据：注册表项将被移动到 HKCU\\Software\\MiniStew\\DisabledStartup，启动文件夹项将被移动到 MiniStew 备份目录，计划任务仅切换为禁用状态。之后可随时恢复。"
            : $"即将恢复以下 {ids.Count} 项启动项，从 MiniStew 备份位置还原到原始位置。";

        if (!ConfirmListDialog.Confirm(FindForm(), title, message, descriptions, disable ? "确认禁用" : "确认恢复"))
        {
            _lblStatus.Text = "已取消，未做任何更改。";
            return;
        }

        _busy = true;
        SetBusy(true, disable ? "正在禁用启动项…" : "正在恢复启动项…");
        try
        {
            var result = await _manager.SetEnabledAsync(ids, enable: !disable).ConfigureAwait(true);
            if (IsDisposed) return;

            ShowToggleSummary(result, disable ? "禁用" : "恢复");
            await LoadAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            FileLogger.Error("启动项切换失败", ex);
            MessageBox.Show(FindForm(), "操作失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _busy = false;
            SetBusy(false, null);
        }
    }

    private async Task RestoreAllAsync()
    {
        if (_busy) return;

        var descriptions = new List<string> { $"注册表备份键：HKEY_CURRENT_USER\\Software\\MiniStew\\DisabledStartup" };
        if (_result is not null)
        {
            foreach (var item in _result.Items)
            {
                if (item.IsEnabled) continue;
                descriptions.Add($"{item.Name}    来源：{item.SourceLabel}");
            }
        }

        if (descriptions.Count == 1)
        {
            MessageBox.Show(FindForm(), "当前没有需要恢复的启动项备份。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        descriptions.Add($"启动文件夹 / 计划任务备份目录：{_manager.BackupRootDirectory}");

        if (!ConfirmListDialog.Confirm(
                FindForm(),
                "恢复全部启动项备份",
                "即将把 MiniStew 备份的全部启动项还原到原始位置，此操作只做还原、不删除任何用户数据。",
                descriptions,
                "确认全部恢复"))
        {
            _lblStatus.Text = "已取消，未做任何更改。";
            return;
        }

        _busy = true;
        SetBusy(true, "正在恢复全部启动项备份…");
        try
        {
            var result = await _manager.RestoreAllAsync().ConfigureAwait(true);
            if (IsDisposed) return;

            ShowToggleSummary(result, "恢复");
            await LoadAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            FileLogger.Error("恢复全部启动项失败", ex);
            MessageBox.Show(FindForm(), "恢复失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _busy = false;
            SetBusy(false, null);
        }
    }

    private void ShowToggleSummary(StartupToggleResult result, string action)
    {
        var lines = new List<string>
        {
            $"{action}完成：成功 {result.SuccessCount} 项，失败 {result.FailedCount} 项。"
        };

        foreach (var outcome in result.Outcomes)
        {
            if (outcome.Success) continue;
            lines.Add($"失败：{outcome.Name} —— {outcome.Error}");
        }

        var text = string.Join(Environment.NewLine, lines);
        _lblStatus.Text = text.Replace(Environment.NewLine, "  ");
        MessageBox.Show(
            FindForm(),
            text,
            result.FailedCount > 0 ? "部分操作未完成" : "操作完成",
            MessageBoxButtons.OK,
            result.FailedCount > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
    }

    private static bool IsChecked(DataGridViewRow row)
        => row.Cells[0].Value is bool value && value;

    private void SetBusy(bool busy, string? status)
    {
        ApplyButtonState(_btnRefresh, !busy, Theme.SurfaceAlt);
        ApplyButtonState(_btnDisable, !busy && (_result?.EnabledCount ?? 0) > 0, Theme.Danger);
        ApplyButtonState(_btnEnable, !busy && (_result?.DisabledCount ?? 0) > 0, Theme.Success);
        ApplyButtonState(_btnRestoreAll, !busy && (_result?.DisabledCount ?? 0) > 0, Theme.SurfaceAlt);
        _grid.Enabled = !busy;

        if (status is not null) _lblStatus.Text = status;
    }

    private static void ApplyButtonState(Button button, bool enabled, Color normal)
    {
        if (enabled) Theme.StyleEnabledButton(button, normal);
        else Theme.StyleDisabledButton(button, normal);
    }

    #endregion
}
