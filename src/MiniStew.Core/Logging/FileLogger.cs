namespace MiniStew.Core.Logging;

/// <summary>
/// 轻量文件日志 —— Core / UI 共用。
/// 输出位置：%LOCALAPPDATA%\MiniStew\Logs\MiniStew-yyyyMMdd.log
/// 所有写入均为 best-effort，日志失败绝不影响业务流程。
/// </summary>
public static class FileLogger
{
    private static readonly object Gate = new();
    private static StreamWriter? _writer;
    private static DateTime _openedDate = DateTime.MinValue;

    /// <summary>日志目录</summary>
    public static string LogDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MiniStew",
        "Logs");

    /// <summary>当前日志文件路径</summary>
    public static string CurrentLogFile => Path.Combine(LogDirectory, $"MiniStew-{DateTime.Now:yyyyMMdd}.log");

    public static void Debug(string message) => Write("DEBUG", message, null);

    public static void Info(string message) => Write("INFO", message, null);

    public static void Warn(string message, Exception? exception = null) => Write("WARN", message, exception);

    public static void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    private static void Write(string level, string message, Exception? exception)
    {
        try
        {
            lock (Gate)
            {
                EnsureWriter();

                var builder = new System.Text.StringBuilder(160);
                builder.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"))
                       .Append(" [").Append(level).Append(']')
                       .Append(" [").Append(Environment.ProcessId).Append("] ")
                       .Append(message);
                if (exception is not null)
                {
                    builder.Append(" | ").Append(exception.GetType().Name).Append(": ").Append(exception.Message);
                }

                _writer?.WriteLine(builder.ToString());
            }
        }
        catch
        {
            // 日志失败不影响主流程
        }
    }

    private static void EnsureWriter()
    {
        var today = DateTime.Today;
        if (_writer is not null && _openedDate == today) return;

        try
        {
            _writer?.Dispose();
        }
        catch
        {
            // ignore
        }

        _writer = null;
        try
        {
            Directory.CreateDirectory(LogDirectory);
            var stream = new FileStream(CurrentLogFile, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            _writer = new StreamWriter(stream) { AutoFlush = true };
            _openedDate = today;
        }
        catch
        {
            _openedDate = today;
        }
    }
}
