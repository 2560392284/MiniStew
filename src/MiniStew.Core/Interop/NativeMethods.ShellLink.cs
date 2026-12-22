namespace MiniStew.Core.Interop;

using System;
using System.Runtime.InteropServices;
using System.Text;

/// <summary>
/// 快捷方式（.lnk）读写所需的 COM 互操作。
/// 使用 IShellLinkW + IPersistFile，避免依赖任何脚本宿主或反射。
/// </summary>
internal static partial class NativeMethods
{
    internal const uint ClsctxInprocServer = 0x0001;

    /// <summary>ShellLink 组件 CLSID {00021401-0000-0000-C000-000000000046}</summary>
    internal static readonly Guid ClsidShellLink = new("00021401-0000-0000-C000-000000000046");

    /// <summary>IShellLinkW IID {000214F9-0000-0000-C000-000000000046}</summary>
    internal static readonly Guid IidShellLinkW = new("000214F9-0000-0000-C000-000000000046");

    /// <summary>IPersistFile IID {0000010B-0000-0000-C000-000000000046}</summary>
    internal static readonly Guid IidPersistFile = new("0000010B-0000-0000-C000-000000000046");

    internal const int SlgpRawPath = 0x00000004;
    internal const int SlgpUncPriority = 0x00000008;

    [DllImport("ole32.dll")]
    internal static extern int CoCreateInstance(
        ref Guid clsid,
        IntPtr outerUnknown,
        uint classContext,
        ref Guid interfaceId,
        [MarshalAs(UnmanagedType.Interface)] out IShellLinkW instance);

    [DllImport("ole32.dll")]
    internal static extern int CoInitializeEx(IntPtr reserved, uint coInit);

    [DllImport("ole32.dll")]
    internal static extern void CoUninitialize();

    /// <summary>IShellLinkW —— 仅声明本工程用到的能力，方法顺序必须与原生 vtable 保持一致</summary>
    [ComImport]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IShellLinkW
    {
        [PreserveSig]
        int GetPath([MarshalAs(UnmanagedType.LPWStr)] StringBuilder filePath, int maxCount, IntPtr win32FindData, uint flags);

        [PreserveSig]
        int GetIDList(out IntPtr itemIdList);

        [PreserveSig]
        int SetIDList(IntPtr itemIdList);

        [PreserveSig]
        int GetDescription([MarshalAs(UnmanagedType.LPWStr)] StringBuilder description, int maxCount);

        [PreserveSig]
        int SetDescription([MarshalAs(UnmanagedType.LPWStr)] string description);

        [PreserveSig]
        int GetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] StringBuilder directory, int maxCount);

        [PreserveSig]
        int SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string directory);

        [PreserveSig]
        int GetArguments([MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments, int maxCount);

        [PreserveSig]
        int SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);

        [PreserveSig]
        int GetHotkey(out ushort hotkey);

        [PreserveSig]
        int SetHotkey(ushort hotkey);

        [PreserveSig]
        int GetShowCmd(out int showCommand);

        [PreserveSig]
        int SetShowCmd(int showCommand);

        [PreserveSig]
        int GetIconLocation([MarshalAs(UnmanagedType.LPWStr)] StringBuilder iconPath, int maxCount, out int iconIndex);

        [PreserveSig]
        int SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string iconPath, int iconIndex);

        [PreserveSig]
        int SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);

        [PreserveSig]
        int Resolve(IntPtr windowHandle, uint flags);

        [PreserveSig]
        int SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
    }

    /// <summary>IPersistFile —— 用于加载与保存 .lnk 文件</summary>
    [ComImport]
    [Guid("0000010B-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPersistFile
    {
        [PreserveSig]
        int GetClassID(out Guid classId);

        [PreserveSig]
        int IsDirty();

        [PreserveSig]
        int Load([MarshalAs(UnmanagedType.LPWStr)] string fileName, uint mode);

        [PreserveSig]
        int Save([MarshalAs(UnmanagedType.LPWStr)] string? fileName, [MarshalAs(UnmanagedType.Bool)] bool remember);

        [PreserveSig]
        int SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string fileName);

        [PreserveSig]
        int GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string fileName);
    }
}
