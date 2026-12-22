namespace MiniStew.Core.Interop;

using System;
using System.Runtime.InteropServices;

/// <summary>
/// 工具箱相关的 P/Invoke（NativeMethods 分部）：剪贴板读写内存块 + 窗口前置。
/// AOT 说明：仅静态 DllImport，不涉及反射与 dynamic；调用方负责句柄释放。
/// </summary>
internal static partial class NativeMethods
{
    #region 常量

    /// <summary>剪贴板文本格式（UTF-16）</summary>
    internal const uint CfUnicodeText = 13;

    /// <summary>可移动全局内存块</summary>
    internal const uint GmemMoveable = 0x0002;

    #endregion

    #region user32.dll —— 剪贴板读写

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool OpenClipboard(IntPtr owner);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern IntPtr GetClipboardData(uint format);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern IntPtr SetClipboardData(uint format, IntPtr memory);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetForegroundWindow(IntPtr hwnd);

    #endregion

    #region kernel32.dll —— 全局内存

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern IntPtr GlobalLock(IntPtr memory);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GlobalUnlock(IntPtr memory);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern IntPtr GlobalFree(IntPtr memory);

    #endregion
}
