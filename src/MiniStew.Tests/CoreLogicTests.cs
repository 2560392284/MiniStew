namespace MiniStew.Tests;

using System;
using System.IO;
using MiniStew.Core.Models;
using MiniStew.Core.Services;
using Xunit;

/// <summary>核心纯逻辑单元测试 —— 不触碰系统资源，无副作用</summary>
public sealed class CoreLogicTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("explorer", true)]
    [InlineData("EXPLORER.EXE", true)]
    [InlineData("lsass.exe", true)]
    [InlineData("ministew.service", true)]
    [InlineData("notepad.exe", false)]
    [InlineData("myexplorer.exe", false)]
    public void ProtectedProcessNames_AreMatchedIgnoringCaseAndExtension(string? name, bool expected)
    {
        Assert.Equal(expected, ProcessManager.IsProtectedProcessName(name));
    }

    [Theory]
    [InlineData(0L, "0 B")]
    [InlineData(1024L, "1.00 KB")]
    [InlineData(1024L * 1024, "1.00 MB")]
    [InlineData(1536L * 1024 * 1024, "1.50 GB")]
    public void FormatSize_FormatsHumanReadableUnits(long bytes, string expected)
    {
        Assert.Equal(expected, StorageAnalyzer.FormatSize(bytes));
    }

    [Fact]
    public void CleanupScanResult_TotalReleasableBytes_OnlyCountsCleanableItems()
    {
        var items = new[]
        {
            new CleanupItemInfo("a", "A", "C:\\a", CleanupCategory.UserTemp, 100, 1, true, null, CleanupRiskLevel.Low),
            new CleanupItemInfo("b", "B", "C:\\b", CleanupCategory.SystemTemp, 200, 2, false, "权限不足", CleanupRiskLevel.Low),
            new CleanupItemInfo("c", "C", "C:\\c", CleanupCategory.BrowserCache, 50, 1, true, null, CleanupRiskLevel.Medium)
        };
        var result = new CleanupScanResult(items, DateTime.UtcNow, TimeSpan.FromMilliseconds(1));

        Assert.Equal(150, result.TotalReleasableBytes);
    }

    [Fact]
    public void AccelerateReport_ReleasedTotalBytes_SumsDiskAndMemory()
    {
        var report = new AccelerateReport(
            Success: true,
            ReleasedDiskBytes: 300,
            ReleasedMemoryBytes: 70,
            CleanedItemCount: 1,
            FilesDeleted: 3,
            TerminatedProcesses: [],
            Failures: [],
            Duration: TimeSpan.FromSeconds(1));

        Assert.Equal(370, report.ReleasedTotalBytes);
    }

    [Fact]
    public void StorageAnalyzer_Analyze_RejectsMissingDirectoryWithClearMessage()
    {
        var missing = Path.Combine(Path.GetTempPath(), "ministew-missing-" + Guid.NewGuid().ToString("N"));
        Assert.False(Directory.Exists(missing));

        var ex = Assert.Throws<DirectoryNotFoundException>(() => new StorageAnalyzer().Analyze(missing));
        Assert.Contains("目录不存在", ex.Message);
        Assert.Contains(missing, ex.Message);
    }

    [Theory]
    [InlineData("OneDrive", "C:\\Users\\me\\AppData\\Local\\Microsoft\\OneDrive\\OneDrive.exe", "Microsoft Corporation", "延迟")]
    [InlineData("Steam", "\"C:\\Program Files (x86)\\Steam\\steam.exe\" -silent", "Valve Corporation", "延迟")]
    [InlineData("SecurityHealth", "C:\\Windows\\system32\\SecurityHealthSystray.exe", "Microsoft Corporation", "保持立即启动")]
    public void StartupDelayAdvisor_Suggest_GivesActionableAdvice(string name, string command, string publisher, string expectedKeyword)
    {
        var item = new StartupItem(
            "HKCU_Run|" + name,
            name,
            StartupSourceKind.RegistryRun,
            @"HKCU\Software\Microsoft\Windows\CurrentVersion\Run",
            command,
            publisher,
            IsEnabled: true,
            CanToggle: true,
            BlockReason: null,
            BackupLocation: null);

        var suggestion = StartupDelayAdvisor.Suggest(item);
        Assert.Contains(expectedKeyword, suggestion);
    }

    [Fact]
    public void StartupDelayAdvisor_CountDelayed_SkipsDisabledAndScheduledTasks()
    {
        var items = new[]
        {
            new StartupItem("a", "Steam", StartupSourceKind.RegistryRun, "Run", "steam.exe", "Valve", true, true, null, null),
            new StartupItem("b", "OneDrive", StartupSourceKind.RegistryRun, "Run", "OneDrive.exe", "Microsoft Corporation", true, true, null, null),
            new StartupItem("c", "OldApp", StartupSourceKind.RegistryRun, "Run", "old.exe", null, false, true, null, @"HKCU\Backup"),
            new StartupItem("d", "Task", StartupSourceKind.ScheduledTask, "计划任务", "task.exe", null, true, true, null, null),
            new StartupItem("e", "Defender", StartupSourceKind.RegistryRun, "Run", "security.exe", "安全", true, true, null, null)
        };

        Assert.Equal(2, StartupDelayAdvisor.CountDelayed(items));
    }

    [Fact]
    public void AppSettings_Defaults_AreSensible()
    {
        var settings = new AppSettings();
        Assert.False(settings.HighContrast);
        Assert.False(settings.AutoStartService);
        Assert.Equal(1500, settings.HomeRefreshIntervalMs);
    }
}
