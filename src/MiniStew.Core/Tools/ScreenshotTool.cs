namespace MiniStew.Core.Tools;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using MiniStew.Core.Interop;
using MiniStew.Core.Logging;
using MiniStew.Core.Models;

/// <summary>
/// 截图工具 —— 支持全屏（含多显示器）、区域、指定窗口三种模式。
/// <para>
/// Core 层只负责抓取像素（BGRA 32 位缓冲），不做 PNG 编码、不依赖 GDI+；
/// PNG 落盘 / 剪贴板写入由 UI 层完成，保证 Core 可在无 UI 场景下复用且保持 AOT 兼容。
/// </para>
/// <para>所有异常均在内部隔离并转换为失败结果，绝不向调用方抛出。</para>
/// </summary>
public sealed class ScreenshotTool
{
    /// <summary>默认截图保存目录：图片\MiniStew截图</summary>
    public static string DefaultSaveDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        "MiniStew截图");

    /// <summary>默认文件名前缀</summary>
    public const string FileNamePrefix = "MiniStew_";

    /// <summary>
    /// 拍摄全屏（虚拟屏幕，覆盖所有显示器）
    /// </summary>
    public ScreenCaptureResult CaptureFullScreen()
    {
        try
        {
            var left = NativeMethods.GetSystemMetrics(NativeMethods.SmXVirtualScreen);
            var top = NativeMethods.GetSystemMetrics(NativeMethods.SmYVirtualScreen);
            var width = NativeMethods.GetSystemMetrics(NativeMethods.SmCxVirtualScreen);
            var height = NativeMethods.GetSystemMetrics(NativeMethods.SmCyVirtualScreen);

            if (width <= 0 || height <= 0)
            {
                return Fail("无法获取虚拟屏幕尺寸");
            }

            return Capture(left, top, width, height, CaptureMode.FullScreen, "全屏");
        }
        catch (Exception ex)
        {
            return Fail("全屏截图失败：" + ex.Message);
        }
    }

    /// <summary>
    /// 拍摄指定矩形区域（坐标为屏幕绝对坐标，支持跨显示器与负坐标）
    /// </summary>
    public ScreenCaptureResult CaptureRegion(int x, int y, int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            return Fail("选区尺寸无效");
        }

        try
        {
            return Capture(x, y, width, height, CaptureMode.Region, $"区域 {width}×{height}");
        }
        catch (Exception ex)
        {
            return Fail("区域截图失败：" + ex.Message);
        }
    }

    /// <summary>
    /// 拍摄指定窗口的可见区域（先把窗口置前，再按窗口矩形从屏幕取像）
    /// </summary>
    public ScreenCaptureResult CaptureWindow(IntPtr windowHandle)
    {
        if (windowHandle == IntPtr.Zero)
        {
            return Fail("窗口句柄无效");
        }

        try
        {
            NativeMethods.SetForegroundWindow(windowHandle);

            // 等待窗口完成置前重绘，避免截到上层残留内容
            Thread.Sleep(180);

            if (!NativeMethods.GetWindowRect(windowHandle, out var rect))
            {
                return Fail("无法读取窗口位置");
            }

            if (rect.Width <= 0 || rect.Height <= 0)
            {
                return Fail("窗口已最小化或尺寸为 0");
            }

            var title = ReadWindowTitle(windowHandle);
            var description = string.IsNullOrEmpty(title) ? $"窗口 {rect.Width}×{rect.Height}" : title;
            return Capture(rect.Left, rect.Top, rect.Width, rect.Height, CaptureMode.Window, description);
        }
        catch (Exception ex)
        {
            return Fail("窗口截图失败：" + ex.Message);
        }
    }

    /// <summary>
    /// 枚举当前可截图的顶层窗口（有标题、可见、非工具窗口、尺寸合理）
    /// </summary>
    public IReadOnlyList<WindowDescriptor> EnumerateTopLevelWindows()
    {
        var result = new List<WindowDescriptor>();

        try
        {
            NativeMethods.EnumWindows((hwnd, _) =>
            {
                try
                {
                    if (!NativeMethods.IsWindowVisible(hwnd)) return true;

                    var title = ReadWindowTitle(hwnd);
                    if (title.Length == 0) return true;

                    var exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GwlExStyle).ToInt64();
                    if ((exStyle & NativeMethods.WsExToolWindow) != 0) return true;

                    if (!NativeMethods.GetWindowRect(hwnd, out var rect)) return true;
                    if (rect.Width < 80 || rect.Height < 60) return true;

                    NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
                    result.Add(new WindowDescriptor(hwnd, title, ResolveProcessName((int)pid)));
                    return true;
                }
                catch
                {
                    // 单个窗口异常不影响整体枚举
                    return true;
                }
            }, IntPtr.Zero);
        }
        catch (Exception ex)
        {
            FileLogger.Warn("枚举顶层窗口失败", ex);
        }

        return result;
    }

    /// <summary>确保默认截图目录存在</summary>
    public static bool EnsureSaveDirectory(out string? error)
    {
        error = null;

        try
        {
            Directory.CreateDirectory(DefaultSaveDirectory);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            FileLogger.Warn("创建截图目录失败", ex);
            return false;
        }
    }

    /// <summary>按时间戳生成保存路径：图片\MiniStew截图\MiniStew_yyyyMMdd_HHmmss.png（同秒重名自动追加序号）</summary>
    public static string BuildSavePath(DateTime timestamp)
    {
        var baseName = FileNamePrefix + timestamp.ToString("yyyyMMdd_HHmmss");
        var path = Path.Combine(DefaultSaveDirectory, baseName + ".png");

        var index = 2;
        while (File.Exists(path))
        {
            path = Path.Combine(DefaultSaveDirectory, $"{baseName}_{index}.png");
            index++;
        }

        return path;
    }

    #region 内部实现

    private static ScreenCaptureResult Capture(int x, int y, int width, int height, CaptureMode mode, string description)
    {
        var screenDc = IntPtr.Zero;
        var memoryDc = IntPtr.Zero;
        var bitmap = IntPtr.Zero;
        var previous = IntPtr.Zero;

        try
        {
            screenDc = NativeMethods.GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero)
            {
                return Fail("获取屏幕 DC 失败");
            }

            memoryDc = NativeMethods.CreateCompatibleDC(screenDc);
            if (memoryDc == IntPtr.Zero)
            {
                return Fail("创建内存 DC 失败");
            }

            bitmap = NativeMethods.CreateCompatibleBitmap(screenDc, width, height);
            if (bitmap == IntPtr.Zero)
            {
                return Fail("创建位图失败");
            }

            previous = NativeMethods.SelectObject(memoryDc, bitmap);

            if (!NativeMethods.BitBlt(memoryDc, 0, 0, width, height, screenDc, x, y, NativeMethods.Srccopy | NativeMethods.Captureblt))
            {
                return Fail("位图拷贝失败");
            }

            var info = new NativeMethods.BitmapInfo
            {
                Header = new NativeMethods.BitmapInfoHeader
                {
                    Size = (uint)Marshal.SizeOf<NativeMethods.BitmapInfoHeader>(),
                    Width = width,
                    Height = -height,   // 负高度 = 自上而下，避免图像上下翻转
                    Planes = 1,
                    BitCount = 32,
                    Compression = 0     // BI_RGB
                },
                Colors = 0
            };

            var pixels = new byte[width * height * 4];
            var scanned = NativeMethods.GetDIBits(memoryDc, bitmap, 0, (uint)height, pixels, ref info, 0);
            if (scanned == 0)
            {
                return Fail("读取位图数据失败");
            }

            FileLogger.Debug($"截图完成：{mode} {width}×{height} @ ({x},{y})");
            return new ScreenCaptureResult(true, width, height, pixels, description, null);
        }
        finally
        {
            if (memoryDc != IntPtr.Zero && previous != IntPtr.Zero)
            {
                NativeMethods.SelectObject(memoryDc, previous);
            }

            if (bitmap != IntPtr.Zero)
            {
                NativeMethods.DeleteObject(bitmap);
            }

            if (memoryDc != IntPtr.Zero)
            {
                NativeMethods.DeleteDC(memoryDc);
            }

            if (screenDc != IntPtr.Zero)
            {
                NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
            }
        }
    }

    private static string ReadWindowTitle(IntPtr hwnd)
    {
        var buffer = new StringBuilder(512);
        var length = NativeMethods.GetWindowText(hwnd, buffer, buffer.Capacity);
        return length <= 0 ? string.Empty : buffer.ToString().Trim();
    }

    private static string ResolveProcessName(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.ProcessName;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static ScreenCaptureResult Fail(string error)
    {
        FileLogger.Warn("截图失败：" + error);
        return new ScreenCaptureResult(false, 0, 0, Array.Empty<byte>(), string.Empty, error);
    }

    #endregion
}
