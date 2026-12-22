namespace MiniStew.Core.Interop;

using System;
using System.Runtime.InteropServices;
using System.Text;

/// <summary>
/// 控制台字符编码相关的 P/Invoke。
/// schtasks 等系统命令在输出被重定向时使用系统 ANSI 代码页（ACP）而非 UTF-8，
/// 因此必须按 ACP 解码，否则中文字符会变成非法 UTF-8 序列导致 XML 解析失败。
/// 说明：.NET 8 默认不加载 GBK 等代码页，这里直接走 MultiByteToWideChar，保持 NativeAOT 兼容且无额外依赖。
/// </summary>
internal static partial class NativeMethods
{
    private const uint CodePageAnsi = 0;          // CP_ACP

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int MultiByteToWideChar(
        uint codePage,
        uint flags,
        [In] byte[] multiByteStr,
        int multiByteCount,
        [Out] char[]? wideCharStr,
        int wideCharCount);

    /// <summary>
    /// 智能解码外部命令输出：优先按 UTF-8（严格校验）解码，失败后回退到系统 ANSI 代码页。
    /// </summary>
    internal static string DecodeExternalOutput(byte[] bytes)
    {
        if (bytes.Length == 0) return string.Empty;

        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        }

        // schtasks 等系统命令重定向输出时往往是"无 BOM 的 UTF-16LE"，
        // 此时高位字节大量为 0，必须先识别，否则 0x00 会让 XML 解析直接失败。
        var sample = Math.Min(bytes.Length, 8192);
        if (sample >= 8)
        {
            var oddZeros = 0;
            var evenZeros = 0;
            for (var i = 0; i < sample; i++)
            {
                if (bytes[i] != 0) continue;
                if ((i & 1) == 1) oddZeros++;
                else evenZeros++;
            }

            if (oddZeros > sample / 4)
            {
                return Encoding.Unicode.GetString(bytes);
            }

            if (evenZeros > sample / 4)
            {
                return Encoding.BigEndianUnicode.GetString(bytes);
            }
        }

        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            // 非 UTF-8，回退 ACP
        }

        var decoded = DecodeWithAnsiCodePage(bytes);
        return decoded ?? Encoding.Latin1.GetString(bytes);
    }

    /// <summary>按系统 ANSI 代码页解码（ACP），失败返回 null 由调用方兜底</summary>
    private static string? DecodeWithAnsiCodePage(byte[] bytes)
    {
        try
        {
            var length = MultiByteToWideChar(CodePageAnsi, 0, bytes, bytes.Length, null, 0);
            if (length <= 0) return null;

            var buffer = new char[length];
            var written = MultiByteToWideChar(CodePageAnsi, 0, bytes, bytes.Length, buffer, buffer.Length);
            if (written <= 0) return null;

            return new string(buffer, 0, written);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
