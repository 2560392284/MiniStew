namespace MiniStew.Service.Logging;

using System;

/// <summary>
/// 轻量文件日志 —— 守护进程专用，输出到 %LOCALAPPDATA%\MiniStew\Logs\MiniStew-YYYYMMDD.log
/// </summary>
public static class Logger
{
    /// <summary>日志目录：%LOCALAPPDATA%\MiniStew\Logs</summary>
    private static string LogDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MiniStew",
        "Logs");

    public static void Info(string message, Exception? ex = null) => Write(LogLevel.Info, message, ex);
    public static void Debug(string message) => Write(LogLevel.Debug, message);
    public static void Warn(string message, Exception? ex = null) => Write(LogLevel.Warn, message, ex);
    public static void Error(string message, Exception? ex = null) => Write(LogLevel.Error, message, ex);

    public enum LogLevel { Info = 0, Debug = 1, Warn = 2, Error = 3 }

    private static readonly object _lock = new();
    private static StreamWriter? _writer;

    internal static void Flush() { lock (_lock) _writer?.Flush(); }

    private static void Write(LogLevel level, string message, Exception? ex = null)
    {
        lock (_lock)
        {
            if (_writer == null) Open();
        }
        var line = $"{DateTime.Now:o} [{level}] [{Environment.ProcessId}] {message}{(ex != null ? Environment.NewLine + ex : "")}";
        try { lock (_lock) _writer?.WriteLine(line); } catch { /* best-effort */ }
    }

    private static void Open()
    {
        if (_writer != null) return;
        Directory.CreateDirectory(LogDir);
        var path = Path.Combine(LogDir, $"MiniStew-{DateTime.Now:yyyyMMdd}.log");
        _writer = new StreamWriter(File.Open(path, FileMode.Append, FileAccess.Write, FileShare.Read))
        { AutoFlush = true };
    }
}
