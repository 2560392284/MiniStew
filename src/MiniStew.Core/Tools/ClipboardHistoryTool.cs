namespace MiniStew.Core.Tools;

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using MiniStew.Core.Interop;
using MiniStew.Core.Logging;
using MiniStew.Core.Models;

/// <summary>
/// 剪贴板历史工具 —— 通过 AddClipboardFormatListener 监听剪贴板变化（仅在用户显式开启后工作）。
/// <para>
/// 只记录文本内容，最多保留最近 50 条，内存驻留、不落盘；支持回填到剪贴板与清空。
/// 监听需要宿主窗口句柄：UI 层把 Handle 传给 <see cref="Attach"/>，并在收到
/// WM_CLIPBOARDUPDATE 消息时调用 <see cref="CaptureCurrent"/>。
/// </para>
/// </summary>
public sealed class ClipboardHistoryTool : IDisposable
{
    /// <summary>历史条目上限</summary>
    public const int MaxEntries = 50;

    /// <summary>单条文本最大保留长度，超出部分截断，防止超大文本拖垮内存</summary>
    private const int MaxTextLength = 20000;

    /// <summary>预览最大长度</summary>
    private const int PreviewLength = 80;

    private readonly List<ClipboardEntry> _entries = new();
    private readonly object _gate = new();

    private IntPtr _windowHandle = IntPtr.Zero;
    private string? _lastText;
    private int _sequence;
    private bool _disposed;

    /// <summary>监听是否已开启</summary>
    public bool IsMonitoring => _windowHandle != IntPtr.Zero;

    /// <summary>新增一条记录时触发（在监听线程上同步触发，回调异常已隔离）</summary>
    public event EventHandler<ClipboardEntry>? EntryCaptured;

    /// <summary>当前历史条目快照（索引 0 为最新一条）</summary>
    public IReadOnlyList<ClipboardEntry> Entries
    {
        get
        {
            lock (_gate)
            {
                return _entries.ToArray();
            }
        }
    }

    /// <summary>当前条目数量</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>
    /// 开始监听剪贴板（默认关闭，必须由用户显式开启）
    /// </summary>
    /// <param name="windowHandle">接收 WM_CLIPBOARDUPDATE 的窗口句柄</param>
    public bool Attach(IntPtr windowHandle)
    {
        if (_disposed || windowHandle == IntPtr.Zero)
        {
            return false;
        }

        if (_windowHandle == windowHandle)
        {
            return true;
        }

        Detach();

        try
        {
            if (!NativeMethods.AddClipboardFormatListener(windowHandle))
            {
                FileLogger.Warn($"剪贴板监听注册失败，Win32 错误码 {Marshal.GetLastWin32Error()}");
                return false;
            }

            _windowHandle = windowHandle;
            FileLogger.Info("剪贴板监听已开启");
            return true;
        }
        catch (Exception ex)
        {
            FileLogger.Warn("剪贴板监听开启异常", ex);
            return false;
        }
    }

    /// <summary>停止监听（已记录的历史条目保留）</summary>
    public void Detach()
    {
        if (_windowHandle == IntPtr.Zero)
        {
            return;
        }

        try
        {
            NativeMethods.RemoveClipboardFormatListener(_windowHandle);
            FileLogger.Info("剪贴板监听已关闭");
        }
        catch (Exception ex)
        {
            FileLogger.Warn("剪贴板监听关闭异常", ex);
        }
        finally
        {
            _windowHandle = IntPtr.Zero;
        }
    }

    /// <summary>
    /// 读取当前剪贴板文本并记录一条历史（宿主收到 WM_CLIPBOARDUPDATE 时调用）
    /// </summary>
    /// <returns>新增条数：0 表示无文本或内容与上一条重复</returns>
    public int CaptureCurrent()
    {
        if (_disposed)
        {
            return 0;
        }

        var text = TryReadText();
        if (string.IsNullOrEmpty(text) || text.Trim().Length == 0)
        {
            return 0;
        }

        lock (_gate)
        {
            // 连续复制同一内容不重复入栈
            if (string.Equals(_lastText, text, StringComparison.Ordinal))
            {
                return 0;
            }

            _lastText = text;

            var stored = text.Length > MaxTextLength ? text.Substring(0, MaxTextLength) : text;
            _sequence++;
            var entry = new ClipboardEntry(_sequence, DateTime.Now, BuildPreview(stored), stored);

            _entries.Insert(0, entry);
            while (_entries.Count > MaxEntries)
            {
                _entries.RemoveAt(_entries.Count - 1);
            }

            try
            {
                EntryCaptured?.Invoke(this, entry);
            }
            catch (Exception ex)
            {
                FileLogger.Warn("剪贴板历史回调异常", ex);
            }

            return 1;
        }
    }

    /// <summary>
    /// 把指定历史条目回填到剪贴板
    /// </summary>
    public bool CopyToClipboard(ClipboardEntry entry)
    {
        if (entry is null || string.IsNullOrEmpty(entry.Text))
        {
            return false;
        }

        return WriteText(entry.Text);
    }

    /// <summary>清空内存中的历史条目</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
            _lastText = null;
        }

        FileLogger.Info("剪贴板历史已清空");
    }

    /// <summary>读取剪贴板中的文本（无文本返回 null）</summary>
    public static string? TryReadText()
    {
        const int maxAttempts = 5;

        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            IntPtr handle = IntPtr.Zero;

            try
            {
                if (!NativeMethods.OpenClipboard(IntPtr.Zero))
                {
                    Thread.Sleep(20);
                    continue;
                }

                try
                {
                    if (!NativeMethods.IsClipboardFormatAvailable(NativeMethods.CfUnicodeText))
                    {
                        return null;
                    }

                    handle = NativeMethods.GetClipboardData(NativeMethods.CfUnicodeText);
                    if (handle == IntPtr.Zero)
                    {
                        return null;
                    }

                    var pointer = NativeMethods.GlobalLock(handle);
                    if (pointer == IntPtr.Zero)
                    {
                        return null;
                    }

                    try
                    {
                        return Marshal.PtrToStringUni(pointer);
                    }
                    finally
                    {
                        NativeMethods.GlobalUnlock(handle);
                    }
                }
                finally
                {
                    NativeMethods.CloseClipboard();
                }
            }
            catch (Exception ex)
            {
                FileLogger.Warn("读取剪贴板失败", ex);
                return null;
            }
        }

        FileLogger.Warn("读取剪贴板失败：剪贴板被其他程序长期占用");
        return null;
    }

    /// <summary>把文本写入剪贴板</summary>
    public static bool WriteText(string text)
    {
        if (text is null)
        {
            return false;
        }

        IntPtr memory = IntPtr.Zero;

        try
        {
            if (!NativeMethods.OpenClipboard(IntPtr.Zero))
            {
                FileLogger.Warn($"写入剪贴板失败：无法打开剪贴板，错误码 {Marshal.GetLastWin32Error()}");
                return false;
            }

            try
            {
                if (!NativeMethods.EmptyClipboard())
                {
                    return false;
                }

                var bytes = (text.Length + 1) * sizeof(char);
                memory = NativeMethods.GlobalAlloc(NativeMethods.GmemMoveable, (UIntPtr)(uint)bytes);
                if (memory == IntPtr.Zero)
                {
                    return false;
                }

                var pointer = NativeMethods.GlobalLock(memory);
                if (pointer == IntPtr.Zero)
                {
                    return false;
                }

                try
                {
                    Marshal.Copy(text.ToCharArray(), 0, pointer, text.Length);
                    Marshal.WriteInt16(pointer, text.Length * sizeof(char), 0);   // 结束符
                }
                finally
                {
                    NativeMethods.GlobalUnlock(memory);
                }

                if (NativeMethods.SetClipboardData(NativeMethods.CfUnicodeText, memory) == IntPtr.Zero)
                {
                    return false;
                }

                // 所有权已转移给系统，不再由本进程释放
                memory = IntPtr.Zero;
                return true;
            }
            finally
            {
                NativeMethods.CloseClipboard();
            }
        }
        catch (Exception ex)
        {
            FileLogger.Warn("写入剪贴板失败", ex);
            return false;
        }
        finally
        {
            if (memory != IntPtr.Zero)
            {
                NativeMethods.GlobalFree(memory);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Detach();
        Clear();
    }

    private static string BuildPreview(string text)
    {
        var singleLine = text.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ").Trim();
        while (singleLine.Contains("  ", StringComparison.Ordinal))
        {
            singleLine = singleLine.Replace("  ", " ", StringComparison.Ordinal);
        }

        return singleLine.Length <= PreviewLength ? singleLine : singleLine.Substring(0, PreviewLength) + "…";
    }
}
