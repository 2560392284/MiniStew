namespace MiniStew.UI;

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using MiniStew.Core.Models;

/// <summary>
/// 一键加速 —— 扫描结果预览与选择确认对话框。
/// 默认勾选低风险清理项；回收站等高影响项默认不勾选，需用户主动选择。
/// 点击「开始加速」时再做一次二次确认，并列出将要操作的具体对象。
/// </summary>
public sealed class AccelerateDialog : Form
{
    private const string ColumnCheck = "colCheck";
    private const string ColumnName = "colName";
    private const string ColumnRisk = "colRisk";
    private const string ColumnSize = "colSize";
    private const string ColumnFiles = "colFiles";
    private const string ColumnNote = "colNote";
    private const string ColumnId = "colId";

    private readonly AcceleratePlan _plan;
    private readonly DataGridView _gridCleanup;
    private readonly CheckedListBox _listProcesses;
    private readonly Button _buttonStart;
    private readonly Button _buttonCancel;
    private readonly Label _labelSummary;

    public AccelerateDialog(AcceleratePlan plan)
    {
        _plan = plan ?? throw new ArgumentNullException(nameof(plan));

        Text = "一键加速 - 扫描结果";
        Width = 900;
        Height = 660;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = Color.FromArgb(32, 34, 37);
        ForeColor = Color.Gainsboro;
        Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular, GraphicsUnit.Point);

        _labelSummary = new Label
        {
            Dock = DockStyle.Top,
            Height = 42,
            Padding = new Padding(14, 12, 14, 0),
            ForeColor = Color.FromArgb(190, 195, 200),
            Text = $"扫描完成：发现 {_plan.CleanupItems.Count} 个清理项，可释放约 {FormatBytes(SumReleasable())}；" +
                   $"高内存占用候选进程 {_plan.CandidateProcesses.Count} 个（已隐藏系统关键进程）。"
        };

        _gridCleanup = new DataGridView
        {
            Dock = DockStyle.Fill,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            BackgroundColor = Color.FromArgb(26, 28, 31),
            BorderStyle = BorderStyle.None,
            GridColor = Color.FromArgb(60, 63, 67),
            RowHeadersVisible = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            EnableHeadersVisualStyles = false,
            ReadOnly = false
        };

        _gridCleanup.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(45, 48, 52);
        _gridCleanup.ColumnHeadersDefaultCellStyle.ForeColor = Color.Gainsboro;
        _gridCleanup.DefaultCellStyle.BackColor = Color.FromArgb(32, 34, 37);
        _gridCleanup.DefaultCellStyle.ForeColor = Color.Gainsboro;
        _gridCleanup.DefaultCellStyle.SelectionBackColor = Color.FromArgb(56, 90, 140);
        _gridCleanup.DefaultCellStyle.SelectionForeColor = Color.WhiteSmoke;
        _gridCleanup.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(38, 40, 44);

        _gridCleanup.Columns.Add(new DataGridViewCheckBoxColumn
        {
            Name = ColumnCheck,
            HeaderText = "清理",
            FillWeight = 12,
            ReadOnly = false
        });
        _gridCleanup.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = ColumnName,
            HeaderText = "清理项",
            FillWeight = 30,
            ReadOnly = true
        });
        _gridCleanup.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = ColumnRisk,
            HeaderText = "风险",
            FillWeight = 12,
            ReadOnly = true
        });
        _gridCleanup.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = ColumnSize,
            HeaderText = "可释放",
            FillWeight = 18,
            ReadOnly = true
        });
        _gridCleanup.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = ColumnFiles,
            HeaderText = "文件数",
            FillWeight = 12,
            ReadOnly = true
        });
        _gridCleanup.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = ColumnNote,
            HeaderText = "说明",
            FillWeight = 32,
            ReadOnly = true
        });
        _gridCleanup.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = ColumnId,
            Visible = false
        });

        foreach (var item in _plan.CleanupItems)
        {
            var index = _gridCleanup.Rows.Add(
                item.CanClean && item.Risk == CleanupRiskLevel.Low,
                item.DisplayName,
                RiskText(item.Risk),
                FormatBytes(item.ReleasableBytes),
                item.FileCount,
                item.CanClean ? (string.IsNullOrWhiteSpace(item.Path) ? "-" : item.Path) : (item.SkipReason ?? "不可清理"),
                item.Id);

            var row = _gridCleanup.Rows[index];
            if (!item.CanClean)
            {
                row.DefaultCellStyle.ForeColor = Color.FromArgb(130, 134, 138);
                row.Cells[ColumnCheck].ReadOnly = true;
            }
            else if (item.Risk == CleanupRiskLevel.High)
            {
                row.Cells[ColumnNote].Style.ForeColor = Color.FromArgb(255, 120, 120);
            }
        }

        _gridCleanup.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_gridCleanup.IsCurrentCellDirty && _gridCleanup.CurrentCell is DataGridViewCheckBoxCell)
            {
                _gridCleanup.CommitEdit(DataGridViewDataErrorContexts.Commit);
            }
        };
        _gridCleanup.CellValueChanged += (_, args) =>
        {
            if (args.RowIndex >= 0 && _gridCleanup.Columns[args.ColumnIndex].Name == ColumnCheck)
            {
                UpdateStartButtonState();
            }
        };

        _listProcesses = new CheckedListBox
        {
            Dock = DockStyle.Fill,
            CheckOnClick = true,
            BackColor = Color.FromArgb(26, 28, 31),
            ForeColor = Color.Gainsboro,
            BorderStyle = BorderStyle.FixedSingle
        };

        foreach (var process in _plan.CandidateProcesses)
        {
            _listProcesses.Items.Add(new ProcessChoice(process));
        }

        _listProcesses.ItemCheck += (_, _) => BeginInvoke(new Action(UpdateStartButtonState));

        var panelProcesses = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 170,
            Padding = new Padding(14, 8, 14, 8)
        };
        var labelProcesses = new Label
        {
            Dock = DockStyle.Top,
            Height = 26,
            ForeColor = Color.FromArgb(190, 195, 200),
            Text = "高内存占用进程（勾选将结束该进程，系统关键进程已排除）"
        };
        panelProcesses.Controls.Add(_listProcesses);
        panelProcesses.Controls.Add(labelProcesses);

        var panelButtons = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 56,
            Padding = new Padding(14, 10, 14, 10)
        };

        _buttonStart = new Button
        {
            Text = "开始加速",
            Width = 130,
            Dock = DockStyle.Right,
            BackColor = Color.FromArgb(0, 120, 212),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat
        };
        _buttonStart.Click += OnStartClicked;

        _buttonCancel = new Button
        {
            Text = "取消",
            Width = 100,
            Dock = DockStyle.Right,
            BackColor = Color.FromArgb(55, 58, 62),
            ForeColor = Color.Gainsboro,
            FlatStyle = FlatStyle.Flat,
            DialogResult = DialogResult.Cancel
        };

        panelButtons.Controls.Add(_buttonStart);
        panelButtons.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 10 });
        panelButtons.Controls.Add(_buttonCancel);

        Controls.Add(_gridCleanup);
        Controls.Add(panelProcesses);
        Controls.Add(_labelSummary);
        Controls.Add(panelButtons);

        CancelButton = _buttonCancel;
        UpdateStartButtonState();
    }

    /// <summary>用户勾选的清理项 Id 集合</summary>
    public IReadOnlyList<string> SelectedCleanupIds { get; private set; } = Array.Empty<string>();

    /// <summary>用户勾选要结束的进程 PID 集合</summary>
    public IReadOnlyList<int> SelectedProcessIds { get; private set; } = Array.Empty<int>();

    private long SumReleasable()
    {
        long total = 0;
        foreach (var item in _plan.CleanupItems)
        {
            if (item.CanClean) total += item.ReleasableBytes;
        }
        return total;
    }

    private List<string> CollectCleanupIds()
    {
        var ids = new List<string>();
        foreach (DataGridViewRow row in _gridCleanup.Rows)
        {
            var isChecked = row.Cells[ColumnCheck].Value is bool flag && flag;
            if (!isChecked) continue;

            var id = row.Cells[ColumnId].Value?.ToString();
            if (!string.IsNullOrWhiteSpace(id)) ids.Add(id!);
        }
        return ids;
    }

    private List<int> CollectProcessIds()
    {
        var ids = new List<int>();
        foreach (var raw in _listProcesses.CheckedItems)
        {
            if (raw is ProcessChoice choice) ids.Add(choice.ProcessId);
        }
        return ids;
    }

    private void UpdateStartButtonState()
    {
        var hasWork = CollectCleanupIds().Count > 0 || CollectProcessIds().Count > 0;
        _buttonStart.Enabled = hasWork;
    }

    private void OnStartClicked(object? sender, EventArgs e)
    {
        var cleanupIds = CollectCleanupIds();
        var processIds = CollectProcessIds();

        if (cleanupIds.Count == 0 && processIds.Count == 0)
        {
            MessageBox.Show(this, "请至少勾选一个要清理的项目或要结束的进程。", "提示",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var lines = new List<string>();
        if (cleanupIds.Count > 0)
        {
            lines.Add("【将清理以下项目】");
            var shown = 0;
            foreach (DataGridViewRow row in _gridCleanup.Rows)
            {
                var isChecked = row.Cells[ColumnCheck].Value is bool flag && flag;
                if (!isChecked) continue;
                if (shown >= 8)
                {
                    lines.Add($"  … 共 {cleanupIds.Count} 项");
                    break;
                }
                lines.Add($"  · {row.Cells[ColumnName].Value}（{row.Cells[ColumnSize].Value}，风险 {row.Cells[ColumnRisk].Value}）");
                shown++;
            }
        }

        if (processIds.Count > 0)
        {
            lines.Add(string.Empty);
            lines.Add("【将结束以下进程】");
            var shown = 0;
            foreach (var raw in _listProcesses.CheckedItems)
            {
                if (raw is not ProcessChoice choice) continue;
                if (shown >= 10)
                {
                    lines.Add($"  … 共 {processIds.Count} 个");
                    break;
                }
                lines.Add($"  · {choice.DisplayText}");
                shown++;
            }
        }

        lines.Add(string.Empty);
        lines.Add("删除的文件进入回收站（非永久删除），被结束的进程可能丢失未保存内容。是否继续？");

        var answer = MessageBox.Show(this, string.Join(Environment.NewLine, lines), "确认执行一键加速",
            MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);

        if (answer != DialogResult.Yes) return;

        SelectedCleanupIds = cleanupIds;
        SelectedProcessIds = processIds;
        DialogResult = DialogResult.OK;
        Close();
    }

    private static string RiskText(CleanupRiskLevel risk) => risk switch
    {
        CleanupRiskLevel.Low => "低",
        CleanupRiskLevel.Medium => "中",
        CleanupRiskLevel.High => "高",
        _ => "未知"
    };

    private static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "0 B";
        if (bytes < 1024L * 1024L) return $"{bytes / 1024d:F1} KB";
        if (bytes < 1024L * 1024L * 1024L) return $"{bytes / 1024d / 1024d:F1} MB";
        return $"{bytes / 1024d / 1024d / 1024d:F2} GB";
    }

    /// <summary>进程选择项包装（CheckedListBox 不直接显示对象）</summary>
    private sealed class ProcessChoice
    {
        public ProcessChoice(ProcessMemoryInfo process)
        {
            ProcessId = process.Id;
            DisplayText = $"{process.Name}({process.Id}) — 内存 {process.WorkingSetBytes / 1024d / 1024d:F0} MB";
        }

        public int ProcessId { get; }

        public string DisplayText { get; }

        public override string ToString() => DisplayText;
    }
}
