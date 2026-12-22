namespace MiniStew.Service.Logging;

using System;
using MiniStew.Core.Logging;

/// <summary>
/// 守护进程日志门面 —— 统一转发到 Core 的 FileLogger，避免两个进程/组件争抢同一文件句柄。
/// </summary>
public static class Logger
{
    public static void Info(string message, Exception? ex = null) => FileLogger.Info(ex is null ? message : message + " | " + ex.Message);
    public static void Debug(string message) => FileLogger.Debug(message);
    public static void Warn(string message, Exception? ex = null) => FileLogger.Warn(message, ex);
    public static void Error(string message, Exception? ex = null) => FileLogger.Error(message, ex);

    public enum LogLevel { Info = 0, Debug = 1, Warn = 2, Error = 3 }

    internal static void Flush() { }
}
