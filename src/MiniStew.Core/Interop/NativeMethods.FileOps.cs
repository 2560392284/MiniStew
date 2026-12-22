namespace MiniStew.Core.Interop;

using System.Runtime.InteropServices;

/// <summary>
/// Win32 声明第二部分：Shell 文件操作（回收站删除）。
/// 与 NativeMethods.cs 通过 partial 合并为同一个类，继续保持「P/Invoke 唯一集中地」约定。
/// AOT 说明：纯静态 DllImport + 结构体封送，不涉及反射与委托封送，NativeAOT 兼容。
/// </summary>
internal static partial class NativeMethods
{
    // ---- SHFileOperation 操作码 ----
    /// <summary>删除（配合 FOF_ALLOWUNDO 即移入回收站）</summary>
    internal const uint FileOpDelete = 0x0003;

    // ---- SHFileOperation 标志位 ----
    /// <summary>静默执行，不显示进度对话框</summary>
    internal const ushort FofSilent = 0x0004;

    /// <summary>不弹确认框（确认由 MiniStew 自己的对话框完成）</summary>
    internal const ushort FofNoConfirmation = 0x0010;

    /// <summary>关键标志：允许撤销，文件进入回收站而非永久删除</summary>
    internal const ushort FofAllowUndo = 0x0040;

    /// <summary>不因需要创建目录而提示</summary>
    internal const ushort FofNoConfirmationMkdir = 0x0200;

    /// <summary>不显示错误界面，错误码由调用方处理</summary>
    internal const ushort FofNoErrorUi = 0x0400;

    /// <summary>即便设置 FOF_NOCONFIRMATION，也在需要永久删除时给出警告</summary>
    internal const ushort FofWantNukeWarning = 0x4000;

    /// <summary>
    /// 执行 Shell 文件操作。返回 0 表示成功，非 0 为 Win32 错误码（如 0x7C = DE_ACCESSDENIEDSRC）。
    /// </summary>
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    internal static extern int SHFileOperation(ref ShFileOpStruct operation);

    /// <summary>
    /// SHFILEOPSTRUCTW 对应布局。fAnyOperationsAborted 在 Win32 中是 BOOL（4 字节），这里用 int 保证布局一致。
    /// </summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct ShFileOpStruct
    {
        public IntPtr Window;
        public uint Function;
        public IntPtr From;
        public IntPtr To;
        public ushort Flags;
        public int AnyOperationsAborted;
        public IntPtr NameMappings;

        [MarshalAs(UnmanagedType.LPWStr)]
        public string? ProgressTitle;
    }
}
