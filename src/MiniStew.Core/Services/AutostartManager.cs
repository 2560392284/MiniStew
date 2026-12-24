namespace MiniStew.Core.Services;

using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using MiniStew.Core.Logging;

/// <summary>
/// MiniStew 自身开机自启动管理。
/// 通过 HKCU\Software\Microsoft\Windows\CurrentVersion\Run 写入 / 移除当前用户自启动项，
/// 与启动项管理页的系统项隔离，互不影响。
/// </summary>
public static class AutostartManager
{
    private const string RunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "MiniStew";

    /// <summary>当前是否已注册开机自启动</summary>
    public static bool IsEnabled()
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(RunSubKey, writable: false);
            return key?.GetValue(ValueName) is not null;
        }
        catch (Exception ex)
        {
            FileLogger.Warn("读取自启动状态失败：" + ex.Message);
            return false;
        }
    }

    /// <summary>开启或关闭开机自启动；返回是否修改成功</summary>
    public static bool SetEnabled(bool enable, out string? error)
    {
        error = null;
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(RunSubKey, writable: true)
                            ?? baseKey.CreateSubKey(RunSubKey, writable: true);
            if (key is null)
            {
                error = "无法打开注册表 Run 键";
                return false;
            }

            if (enable)
            {
                var path = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                {
                    error = "无法确定当前可执行文件路径";
                    return false;
                }

                key.SetValue(ValueName, $"\"{path}\" --background", RegistryValueKind.String);
                FileLogger.Info("已开启 MiniStew 开机自启动");
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
                FileLogger.Info("已关闭 MiniStew 开机自启动");
            }

            return true;
        }
        catch (Exception ex)
        {
            FileLogger.Error("修改自启动状态失败", ex);
            error = ex.Message;
            return false;
        }
    }
}
