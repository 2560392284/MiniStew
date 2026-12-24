namespace MiniStew.UI;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MiniStew.Core.Logging;
using MiniStew.Core.Models;
using MiniStew.Core.Services;

/// <summary>
/// 存储分析页 —— 目录大小聚合、大文件 Top 100、重复文件检测与回收站清理。
/// 扫描在后台线程执行并可随时取消；所有删除一律走回收站，且必须二次确认。
/// </summary>
public class StoragePage : UserControl
{
    private readonly StorageAnalyzer _analyzer = new();

    private readonly ComboBox _cmbDrive = new();
    private readonly Button _btnPickFolder = new();
    private readonly Button _btnAnalyze = new();
    private readonly Button _btnCancel = new();
    private readonly Theme.DarkProgressBar _progress = new();
    private readonly Label _lblProgress = new();
    private readonly Theme.DarkTabView _tabs = new();
    private readonly DataGridView _gridDirs = new();
    private readonly DataGridView _gridLarge = new();
    private readonly DataGridView _gridDup = new();
    private readonly Label _lblSelection = new();
    private readonly Button _btnDelete = new();
    private readonly Label _lblSummary = new();
    private readonly Label _lblSortHint = new();

    private CancellationTokenSource? _cts;
    private StorageAnalysisResult? _result;
    private string? _selectedPath;
    private bool _busy;
    private int _sortColumnIndex = -1;
    private bool _sortAscending;

    public StoragePage()
    {
        Dock = DockStyle.Fill;
        BackColor = Theme.Background;
        ForeColor = Theme.TextPrimary;
        Font = Theme.BodyFont;

        BuildLayout();
        LoadDrives();
    }

    #region 布局

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 6,
            BackColor = Theme.Background,
            Padding = new Padding(20, 16, 20, 16)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58f));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54f));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 34f));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 26f));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48f));

        var header = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background };
        var headerTitle = Theme.CreateLabel("存储分析", Theme.TitleFont, Theme.TextPrimary, autoSize: false);
        headerTitle.Dock = DockStyle.Top;
        headerTitle.Height = 34;
        headerTitle.TextAlign = ContentAlignment.MiddleLeft;
        var headerSub = Theme.CreateLabel("目录占用、大文件与重复文件检查（删除一律走回收站）", Theme.SmallFont, Theme.TextSecondary, autoSize: false);
        headerSub.Dock = DockStyle.Top;
        headerSub.Height = 18;
        headerSub.TextAlign = ContentAlignment.MiddleLeft;
        header.Controls.Add(headerSub);
        header.Controls.Add(headerTitle);
        root.Controls.Add(header, 0, 0);

        // 目录选择行
        var pickerCard = Theme.CreateCard(padding: 4);
        pickerCard.Margin = new Padding(0, 2, 0, 2);
        var pickerRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.Surface
        };

        var lblDrive = Theme.CreateLabel("盘符：", Theme.BodyFont, Theme.TextSecondary);
        lblDrive.Margin = new Padding(0, 10, 4, 0);

        _cmbDrive.Width = 150;
        _cmbDrive.Height = 28;
        _cmbDrive.DropDownStyle = ComboBoxStyle.DropDownList;
        Theme.StyleComboBox(_cmbDrive);
        _cmbDrive.Margin = new Padding(0, 5, 10, 0);
        _cmbDrive.SelectedIndexChanged += (_, _) => _selectedPath = SelectedDriveRoot();

        _btnPickFolder.Text = "选择文件夹…";
        _btnPickFolder.Width = 120;
        _btnPickFolder.Height = 30;
        _btnPickFolder.Font = Theme.ButtonFont;
        _btnPickFolder.BackColor = Theme.SurfaceAlt;
        _btnPickFolder.ForeColor = Theme.TextPrimary;
        _btnPickFolder.FlatStyle = FlatStyle.Flat;
        _btnPickFolder.UseVisualStyleBackColor = false;
        _btnPickFolder.FlatAppearance.BorderSize = 1;
        _btnPickFolder.FlatAppearance.BorderColor = Theme.Border;
        _btnPickFolder.FlatAppearance.MouseOverBackColor = Theme.Hover;
        _btnPickFolder.Cursor = Cursors.Hand;
        _btnPickFolder.Margin = new Padding(0, 4, 10, 0);
        _btnPickFolder.Click += OnPickFolderClicked;

        _btnAnalyze.Text = "开始分析";
        _btnAnalyze.Width = 110;
        _btnAnalyze.Height = 30;
        _btnAnalyze.Font = Theme.ButtonFont;
        _btnAnalyze.BackColor = Theme.Accent;
        _btnAnalyze.ForeColor = Color.White;
        _btnAnalyze.FlatStyle = FlatStyle.Flat;
        _btnAnalyze.UseVisualStyleBackColor = false;
        _btnAnalyze.FlatAppearance.BorderSize = 1;
        _btnAnalyze.FlatAppearance.BorderColor = Theme.Accent;
        _btnAnalyze.FlatAppearance.MouseOverBackColor = Theme.AccentHover;
        _btnAnalyze.FlatAppearance.MouseDownBackColor = Theme.AccentPressed;
        _btnAnalyze.Cursor = Cursors.Hand;
        _btnAnalyze.Margin = new Padding(0, 4, 10, 0);
        _btnAnalyze.Click += async (_, _) => await AnalyzeAsync().ConfigureAwait(true);

        _btnCancel.Text = "取消";
        _btnCancel.Width = 80;
        _btnCancel.Height = 30;
        _btnCancel.Font = Theme.ButtonFont;
        _btnCancel.BackColor = Theme.Danger;
        _btnCancel.ForeColor = Color.White;
        _btnCancel.FlatStyle = FlatStyle.Flat;
        _btnCancel.UseVisualStyleBackColor = false;
        _btnCancel.FlatAppearance.BorderSize = 1;
        _btnCancel.FlatAppearance.BorderColor = Theme.Danger;
        _btnCancel.FlatAppearance.MouseOverBackColor = Theme.DangerHover;
        _btnCancel.Cursor = Cursors.Hand;
        StyleButton(_btnCancel, false, Theme.Danger);
        _btnCancel.Margin = new Padding(0, 4, 10, 0);
        _btnCancel.Click += (_, _) => CancelScan();

        pickerRow.Controls.Add(lblDrive);
        pickerRow.Controls.Add(_cmbDrive);
        pickerRow.Controls.Add(_btnPickFolder);
        pickerRow.Controls.Add(_btnAnalyze);
        pickerRow.Controls.Add(_btnCancel);
        pickerCard.Controls.Add(pickerRow);
        root.Controls.Add(pickerCard, 0, 1);

        var progressCard = Theme.CreateCard(padding: 6);
        progressCard.Margin = new Padding(0, 4, 0, 4);
        _progress.Dock = DockStyle.Fill;
        _progress.Maximum = 100;
        Theme.StyleProgressBar(_progress);
        progressCard.Controls.Add(_progress);
        root.Controls.Add(progressCard, 0, 2);

        _lblProgress.Text = "请选择盘符或文件夹后点击「开始分析」。";
        _lblProgress.Dock = DockStyle.Fill;
        _lblProgress.TextAlign = ContentAlignment.MiddleLeft;
        _lblProgress.ForeColor = Theme.TextSecondary;
        _lblProgress.Font = Theme.SmallFont;
        root.Controls.Add(_lblProgress, 0, 3);

        var tabsCard = Theme.CreateCard(padding: 8);
        tabsCard.Margin = new Padding(0, 4, 0, 4);
        tabsCard.Controls.Add(_tabs);

        var tabDirs = new Panel { BackColor = Theme.Surface, ForeColor = Theme.TextPrimary };
        var tabLarge = new Panel { BackColor = Theme.Surface, ForeColor = Theme.TextPrimary };
        var tabDup = new Panel { BackColor = Theme.Surface, ForeColor = Theme.TextPrimary };

        StyleGrid(_gridDirs);
        _gridDirs.Columns.Add(TextColumn("目录名称", 160, true));
        _gridDirs.Columns.Add(TextColumn("完整路径", 300, true));
        _gridDirs.Columns.Add(TextColumn("大小", 100, true));
        _gridDirs.Columns.Add(TextColumn("占比", 260, true));
        tabDirs.Controls.Add(_gridDirs);

        StyleGrid(_gridLarge);
        _gridLarge.ReadOnly = false;
        _gridLarge.Columns.Add(CheckColumn("选择", 50));
        _gridLarge.Columns.Add(TextColumn("文件名", 200, true));
        _gridLarge.Columns.Add(TextColumn("完整路径", 320, true));
        _gridLarge.Columns.Add(SortableTextColumn("大小", 90, 3));
        _gridLarge.Columns.Add(SortableTextColumn("修改时间", 130, 4));
        _gridLarge.CellDoubleClick += OnLargeCellDoubleClick;

        _lblSortHint.Text = "提示：点击「大小」或「修改时间」表头可排序；双击任意行在资源管理器中定位该文件。";
        _lblSortHint.Dock = DockStyle.Bottom;
        _lblSortHint.Height = 24;
        _lblSortHint.TextAlign = ContentAlignment.MiddleLeft;
        _lblSortHint.ForeColor = Theme.TextSecondary;
        _lblSortHint.Font = Theme.SmallFont;

        tabLarge.Controls.Add(_gridLarge);
        tabLarge.Controls.Add(_lblSortHint);

        StyleGrid(_gridDup);
        _gridDup.ReadOnly = false;
        _gridDup.Columns.Add(CheckColumn("选择", 50));
        _gridDup.Columns.Add(TextColumn("组", 50, true));
        _gridDup.Columns.Add(TextColumn("大小", 80, true));
        _gridDup.Columns.Add(TextColumn("文件路径", 420, true));
        tabDup.Controls.Add(_gridDup);

        var dupHint = Theme.CreateLabel("提示：每组默认只勾选「多余副本」，保留第一份；不勾选则不会删除。", Theme.SmallFont, Theme.TextSecondary, autoSize: false);
        dupHint.Dock = DockStyle.Bottom;
        dupHint.Height = 24;
        dupHint.TextAlign = ContentAlignment.MiddleLeft;
        tabDup.Controls.Add(dupHint);

        foreach (var grid in new[] { _gridLarge, _gridDup })
        {
            grid.CurrentCellDirtyStateChanged += (s, _) =>
            {
                if (s is DataGridView g && g.IsCurrentCellDirty) g.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            grid.CellValueChanged += (_, e) =>
            {
                if (e.RowIndex >= 0 && e.ColumnIndex == 0) UpdateSelectionSummary();
            };
        }

        _gridLarge.ColumnHeaderMouseClick += OnLargeColumnHeaderClick;

        _tabs.AddPage("目录大小占比", tabDirs);
        _tabs.AddPage("大文件 Top 100", tabLarge);
        _tabs.AddPage("重复文件", tabDup);
        root.Controls.Add(tabsCard, 0, 4);

        // 底部操作区
        var footer = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background };

        _btnDelete.Text = "移入回收站";
        _btnDelete.Width = 130;
        _btnDelete.Height = 34;
        _btnDelete.Dock = DockStyle.Right;
        _btnDelete.Font = Theme.ButtonFont;
        _btnDelete.BackColor = Theme.Danger;
        _btnDelete.ForeColor = Color.White;
        _btnDelete.FlatStyle = FlatStyle.Flat;
        _btnDelete.UseVisualStyleBackColor = false;
        _btnDelete.FlatAppearance.BorderSize = 1;
        _btnDelete.FlatAppearance.BorderColor = Theme.Danger;
        _btnDelete.FlatAppearance.MouseOverBackColor = Theme.DangerHover;
        _btnDelete.Cursor = Cursors.Hand;
        StyleButton(_btnDelete, false, Theme.Danger);
        _btnDelete.Click += async (_, _) => await DeleteSelectedAsync().ConfigureAwait(true);

        _lblSelection.Text = "已勾选 0 个文件，可释放 0 B";
        _lblSelection.Dock = DockStyle.Fill;
        _lblSelection.TextAlign = ContentAlignment.MiddleLeft;
        _lblSelection.ForeColor = Theme.TextSecondary;
        _lblSelection.Padding = new Padding(0, 0, 10, 0);

        _lblSummary.Text = string.Empty;
        _lblSummary.AutoSize = false;
        _lblSummary.Width = 420;
        _lblSummary.Dock = DockStyle.Right;
        _lblSummary.TextAlign = ContentAlignment.MiddleRight;
        _lblSummary.ForeColor = Theme.TextSecondary;
        _lblSummary.Font = Theme.SmallFont;
        _lblSummary.Padding = new Padding(0, 0, 12, 0);

        footer.Controls.Add(_lblSelection);
        footer.Controls.Add(_lblSummary);
        footer.Controls.Add(_btnDelete);
        root.Controls.Add(footer, 0, 5);

        Controls.Add(root);
    }

    private static void StyleGrid(DataGridView grid)
    {
        Theme.StyleGrid(grid);
        grid.Dock = DockStyle.Fill;
        grid.ReadOnly = true;
    }

    private static DataGridViewTextBoxColumn TextColumn(string header, int width, bool readOnly)
        => new()
        {
            HeaderText = header,
            Width = width,
            FillWeight = width,
            ReadOnly = readOnly,
            SortMode = DataGridViewColumnSortMode.NotSortable,
            AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
            DefaultCellStyle = new DataGridViewCellStyle
            {
                WrapMode = DataGridViewTriState.False,
                NullValue = string.Empty,
                Alignment = DataGridViewContentAlignment.MiddleLeft
            }
        };

    /// <summary>可排序文本列：按单元格 Tag 中存储的原始值比较，避免格式化字符串导致排序错乱</summary>
    private static DataGridViewTextBoxColumn SortableTextColumn(string header, int width, int valueColumnIndex)
    {
        var column = TextColumn(header, width, readOnly: true);
        column.SortMode = DataGridViewColumnSortMode.Programmatic;
        column.Tag = valueColumnIndex;
        return column;
    }

    private static DataGridViewCheckBoxColumn CheckColumn(string header, int width)
        => new()
        {
            HeaderText = header,
            Width = width,
            FillWeight = 20,
            ReadOnly = false,
            AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
            FalseValue = false,
            TrueValue = true
        };

    #endregion

    #region 盘符与目录选择

    private void LoadDrives()
    {
        _cmbDrive.Items.Clear();

        foreach (var drive in StorageAnalyzer.GetReadyDrives())
        {
            var label = $"{drive.Name.TrimEnd('\\')}  ({StorageAnalyzer.FormatSize(drive.TotalSize)})";
            _cmbDrive.Items.Add(new DriveOption(drive.Name, label));
        }

        if (_cmbDrive.Items.Count > 0)
        {
            _cmbDrive.SelectedIndex = 0;
            _selectedPath = SelectedDriveRoot();
        }
        else
        {
            _lblProgress.Text = "未检测到可用磁盘。";
        }
    }

    private string? SelectedDriveRoot()
    {
        if (_cmbDrive.SelectedItem is not DriveOption option) return null;
        return option.Root;
    }

    private sealed class DriveOption
    {
        public DriveOption(string root, string label)
        {
            Root = root;
            Label = label;
        }

        public string Root { get; }

        private string Label { get; }

        public override string ToString() => Label;
    }

    private void OnPickFolderClicked(object? sender, EventArgs e)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "选择要分析大小的文件夹",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false
        };

        if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
        if (string.IsNullOrWhiteSpace(dialog.SelectedPath)) return;

        _selectedPath = dialog.SelectedPath;
        var index = _cmbDrive.Items.Add(new DriveOption(dialog.SelectedPath, dialog.SelectedPath));
        _cmbDrive.SelectedIndex = index;
        _cmbDrive.Enabled = true;
    }

    #endregion

    #region 分析

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible && _cmbDrive.Items.Count == 0) LoadDrives();
    }

    private async Task AnalyzeAsync()
    {
        if (_busy) return;

        var root = _selectedPath;
        if (string.IsNullOrWhiteSpace(root))
        {
            MessageBox.Show(FindForm(), "请先选择盘符或文件夹。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (!Directory.Exists(root))
        {
            MessageBox.Show(FindForm(), "目录不存在或不可访问：" + root, "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _busy = true;
        SetBusy(true);
        _cts = new CancellationTokenSource();
        _progress.Value = 0;

        var progress = new Progress<StorageScanProgress>(OnProgress);

        try
        {
            var result = await _analyzer
                .AnalyzeAsync(root, progress, StorageAnalyzer.DefaultLargeFileCount, _cts.Token)
                .ConfigureAwait(true);

            if (IsDisposed) return;

            _result = result;
            Populate(result);
            _progress.Value = 100;
            _lblProgress.Text = $"分析完成：共 {result.FileCount} 个文件，{StorageAnalyzer.FormatSize(result.TotalBytes)}，" +
                                $"跳过无权限目录 {result.SkippedDirectoryCount} 个，耗时 {result.Duration.TotalSeconds:F1} 秒。";
        }
        catch (OperationCanceledException)
        {
            _progress.Value = 0;
            _lblProgress.Text = "已取消本次分析，列表未更新。";
        }
        catch (Exception ex)
        {
            FileLogger.Error("存储分析失败", ex);
            _progress.Value = 0;
            _lblProgress.Text = "分析失败：" + ex.Message;
            MessageBox.Show(FindForm(), "分析失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            _busy = false;
            SetBusy(false);
        }
    }

    private void CancelScan()
    {
        if (_cts is { IsCancellationRequested: false })
        {
            _cts.Cancel();
            _lblProgress.Text = "正在取消…";
        StyleButton(_btnCancel, false, Theme.Danger);
        }
    }

    private void OnProgress(StorageScanProgress progress)
    {
        if (IsDisposed) return;

        _lblProgress.Text = $"{progress.Phase}：{progress.CurrentPath}    " +
                            $"已扫描 {progress.ScannedFiles} 个文件 / {StorageAnalyzer.FormatSize(progress.ScannedBytes)}";
    }

    private void Populate(StorageAnalysisResult result)
    {
        _gridDirs.Rows.Clear();
        _gridLarge.Rows.Clear();
        _gridDup.Rows.Clear();

        var total = result.TotalBytes > 0 ? result.TotalBytes : 1;

        foreach (var entry in result.Directories)
        {
            var percent = entry.TotalBytes * 100d / total;
            var bar = BuildBar(percent);
            _gridDirs.Rows.Add(entry.Name, entry.FullPath, StorageAnalyzer.FormatSize(entry.TotalBytes), $"{bar} {percent:F1}%");
        }

        foreach (var file in result.LargeFiles)
        {
            var index = _gridLarge.Rows.Add(false, Path.GetFileName(file.FullPath), file.FullPath,
                StorageAnalyzer.FormatSize(file.SizeBytes), file.LastWriteUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
            _gridLarge.Rows[index].Tag = new FileRow(file.FullPath, file.SizeBytes);
            _gridLarge.Rows[index].Cells[3].Tag = file.SizeBytes;
            _gridLarge.Rows[index].Cells[4].Tag = file.LastWriteUtc;
        }

        var groupIndex = 1;
        foreach (var group in result.DuplicateGroups)
        {
            for (var i = 0; i < group.FilePaths.Count; i++)
            {
                var path = group.FilePaths[i];
                var index = _gridDup.Rows.Add(i > 0, groupIndex, StorageAnalyzer.FormatSize(group.FileSizeBytes), path);
                _gridDup.Rows[index].Tag = new FileRow(path, group.FileSizeBytes);
            }

            groupIndex++;
        }

        _lblSummary.Text = $"目录 {result.Directories.Count} 个 · 重复组 {result.DuplicateGroups.Count} 个 · " +
                           $"重复可释放 {StorageAnalyzer.FormatSize(result.DuplicateReclaimableBytes)}";

        // 重新分析后沿用用户上次的排序方式
        if (_sortColumnIndex is 3 or 4)
        {
            SortLargeGrid(_sortColumnIndex, _sortAscending);
            return;
        }

        UpdateSelectionSummary();
    }

    private static string BuildBar(double percent)
    {
        var filled = (int)Math.Round(Math.Clamp(percent, 0d, 100d) / 4d);
        if (filled <= 0) filled = percent > 0d ? 1 : 0;
        return new string('█', filled);
    }

    #endregion

    #region 大文件排序与定位

    private void OnLargeColumnHeaderClick(object? sender, DataGridViewCellMouseEventArgs e)
    {
        if (e.ColumnIndex != 3 && e.ColumnIndex != 4) return;
        if (_gridLarge.Rows.Count == 0) return;

        var ascending = _sortColumnIndex != e.ColumnIndex || !_sortAscending;
        SortLargeGrid(e.ColumnIndex, ascending);
    }

    /// <summary>
    /// 按「大小」或「修改时间」重排大文件列表。
    /// 行与单元格的 Tag 一并迁移，勾选状态保持不变。
    /// </summary>
    private void SortLargeGrid(int columnIndex, bool ascending)
    {
        var entries = new List<LargeRowEntry>(_gridLarge.Rows.Count);
        foreach (DataGridViewRow row in _gridLarge.Rows)
        {
            if (row.Tag is not FileRow file) continue;
            entries.Add(new LargeRowEntry(
                row.Cells[0].Value is bool value && value,
                Convert.ToString(row.Cells[1].Value) ?? string.Empty,
                Convert.ToString(row.Cells[2].Value) ?? string.Empty,
                Convert.ToString(row.Cells[3].Value) ?? string.Empty,
                Convert.ToString(row.Cells[4].Value) ?? string.Empty,
                row.Cells[3].Tag is long size ? size : 0L,
                row.Cells[4].Tag is DateTime modified ? modified : DateTime.MinValue,
                file));
        }

        entries.Sort((left, right) =>
        {
            var result = columnIndex == 3
                ? left.SizeBytes.CompareTo(right.SizeBytes)
                : left.LastWriteUtc.CompareTo(right.LastWriteUtc);
            return ascending ? result : -result;
        });

        _gridLarge.Rows.Clear();
        foreach (var entry in entries)
        {
            var index = _gridLarge.Rows.Add(
                entry.Checked, entry.Name, entry.FullPath, entry.SizeText, entry.TimeText);
            _gridLarge.Rows[index].Tag = entry.File;
            _gridLarge.Rows[index].Cells[3].Tag = entry.SizeBytes;
            _gridLarge.Rows[index].Cells[4].Tag = entry.LastWriteUtc;
        }

        _sortColumnIndex = columnIndex;
        _sortAscending = ascending;

        for (var i = 0; i < _gridLarge.Columns.Count; i++)
        {
            _gridLarge.Columns[i].HeaderCell.SortGlyphDirection = i == columnIndex
                ? (ascending ? SortOrder.Ascending : SortOrder.Descending)
                : SortOrder.None;
        }

        UpdateSelectionSummary();
    }

    private void OnLargeCellDoubleClick(object? sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex < 0) return;
        if (_gridLarge.Rows[e.RowIndex].Tag is not FileRow file) return;
        RevealInExplorer(file.Path);
    }

    /// <summary>在资源管理器中选中并定位指定文件</summary>
    private void RevealInExplorer(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                _lblProgress.Text = "文件已不存在：" + path;
                return;
            }

            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            FileLogger.Error("在资源管理器中定位文件失败", ex);
            _lblProgress.Text = "定位失败：" + ex.Message;
        }
    }

    private sealed record LargeRowEntry(
        bool Checked,
        string Name,
        string FullPath,
        string SizeText,
        string TimeText,
        long SizeBytes,
        DateTime LastWriteUtc,
        FileRow File);

    #endregion

    #region 回收站删除

    private void UpdateSelectionSummary()
    {
        var files = CollectCheckedFiles();
        long bytes = 0;
        foreach (var file in files) bytes += file.Size;

        _lblSelection.Text = $"已勾选 {files.Count} 个文件，可释放 {StorageAnalyzer.FormatSize(bytes)}";
        StyleButton(_btnDelete, !_busy && files.Count > 0, Theme.Danger);
    }

    private List<FileRow> CollectCheckedFiles()
    {
        var files = new List<FileRow>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var grid in new[] { _gridLarge, _gridDup })
        {
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (row.Tag is not FileRow file) continue;
                if (row.Cells[0].Value is not bool checkedValue || !checkedValue) continue;
                if (seen.Add(file.Path)) files.Add(file);
            }
        }

        return files;
    }

    private async Task DeleteSelectedAsync()
    {
        if (_busy) return;

        var files = CollectCheckedFiles();
        if (files.Count == 0)
        {
            MessageBox.Show(FindForm(), "请先勾选要清理的文件。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var paths = new List<string>();
        var descriptions = new List<string>();
        long totalBytes = 0;

        foreach (var file in files)
        {
            paths.Add(file.Path);
            totalBytes += file.Size;
            descriptions.Add($"{StorageAnalyzer.FormatSize(file.Size)}    {file.Path}");
        }

        var message = $"即将把以下 {files.Count} 个文件移入回收站，合计 {StorageAnalyzer.FormatSize(totalBytes)}。\r\n" +
                      "文件不会被永久删除，可从回收站还原。";

        if (!ConfirmListDialog.Confirm(FindForm(), "移入回收站确认", message, descriptions, "确认移入回收站"))
        {
            _lblProgress.Text = "已取消删除，未做任何更改。";
            return;
        }

        _busy = true;
        SetBusy(true);
        try
        {
            var result = await _analyzer.DeleteToRecycleBinAsync(paths).ConfigureAwait(true);
            if (IsDisposed) return;

            RemoveDeletedRows(result);

            var lines = new List<string>
            {
                $"移入回收站完成：成功 {result.SuccessCount} 个，失败 {result.FailedCount} 个，合计 {StorageAnalyzer.FormatSize(result.AttemptedBytes)}。"
            };

            foreach (var outcome in result.Outcomes)
            {
                if (outcome.Success) continue;
                lines.Add($"失败：{outcome.Path} —— {outcome.Error}");
            }

            var text = string.Join(Environment.NewLine, lines);
            _lblProgress.Text = lines[0];
            MessageBox.Show(FindForm(), text, result.FailedCount > 0 ? "部分文件未清理" : "清理完成",
                MessageBoxButtons.OK, result.FailedCount > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            FileLogger.Error("移入回收站失败", ex);
            MessageBox.Show(FindForm(), "移入回收站失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _busy = false;
            SetBusy(false);
            UpdateSelectionSummary();
        }
    }

    private void RemoveDeletedRows(RecycleDeleteResult result)
    {
        var deleted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var outcome in result.Outcomes)
        {
            if (outcome.Success) deleted.Add(outcome.Path);
        }

        foreach (var grid in new[] { _gridLarge, _gridDup })
        {
            for (var i = grid.Rows.Count - 1; i >= 0; i--)
            {
                if (grid.Rows[i].Tag is FileRow file && deleted.Contains(file.Path))
                {
                    grid.Rows.RemoveAt(i);
                }
            }
        }
    }

    private sealed record FileRow(string Path, long Size);

    #endregion

    private void SetBusy(bool busy)
    {
        StyleButton(_btnAnalyze, !busy, Theme.Accent);
        StyleButton(_btnPickFolder, !busy, Theme.SurfaceAlt);
        _cmbDrive.Enabled = !busy;
        StyleButton(_btnCancel, busy, Theme.Danger);
        StyleButton(_btnDelete, !busy && CollectCheckedFiles().Count > 0, Theme.Danger);

        _progress.Invalidate();
    }

    private static void StyleButton(Button button, bool enabled, Color normal)
    {
        if (enabled) Theme.StyleEnabledButton(button, normal);
        else Theme.StyleDisabledButton(button, normal);
    }
}
