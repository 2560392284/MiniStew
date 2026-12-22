namespace MiniStew.Core.Tools;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using MiniStew.Core.Logging;
using MiniStew.Core.Models;

/// <summary>
/// 文件粉碎机 —— 随机数据多次覆写后再删除，降低被恢复的可能。
/// <para>
/// 安全约定：<b>只有全部覆写轮次成功完成，才会调用 File.Delete</b>；
/// 中途任何异常（占用、权限、磁盘错误）都保留原文件并返回失败原因。
/// 文件夹、符号链接、不存在的路径一律拒绝处理。
/// </para>
/// </summary>
public sealed class FileShredder
{
    /// <summary>单次写入块的字节数</summary>
    private const int ChunkSize = 64 * 1024;

    /// <summary>允许的覆写轮次</summary>
    public static IReadOnlyList<int> SupportedPasses { get; } = new[] { 1, 3, 7 };

    /// <summary>默认覆写轮次</summary>
    public const int DefaultPasses = 3;

    /// <summary>判断覆写轮次是否受支持（1 / 3 / 7）</summary>
    public static bool IsSupportedPassCount(int passes) => passes is 1 or 3 or 7;

    /// <summary>
    /// 粉碎单个文件
    /// </summary>
    public ShredFileOutcome ShredFile(string path, int passes, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return new ShredFileOutcome(path ?? string.Empty, 0, false, "路径为空");
        }

        if (!IsSupportedPassCount(passes))
        {
            return new ShredFileOutcome(path, 0, false, "覆写次数必须是 1 / 3 / 7");
        }

        long size = 0;

        try
        {
            if (Directory.Exists(path))
            {
                return new ShredFileOutcome(path, 0, false, "不支持粉碎文件夹");
            }

            var info = new FileInfo(path);
            if (!info.Exists)
            {
                return new ShredFileOutcome(path, 0, false, "文件不存在");
            }

            if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                return new ShredFileOutcome(path, info.Length, false, "符号链接 / 重解析点已跳过，避免误伤目标文件");
            }

            size = info.Length;

            // 只读文件先去掉只读属性，否则无法覆写
            if ((info.Attributes & FileAttributes.ReadOnly) != 0)
            {
                info.Attributes &= ~FileAttributes.ReadOnly;
            }

            if (size > 0)
            {
                Overwrite(path, size, passes, cancellationToken);
            }

            // 关键红线：覆写全部完成后才删除
            File.Delete(path);

            FileLogger.Info($"文件已粉碎：{path}（{size} 字节，{passes} 次覆写）");
            return new ShredFileOutcome(path, size, true, null);
        }
        catch (OperationCanceledException)
        {
            FileLogger.Warn($"文件粉碎被取消，文件已保留：{path}");
            return new ShredFileOutcome(path, size, false, "操作已取消，文件未被删除");
        }
        catch (Exception ex)
        {
            FileLogger.Warn($"文件粉碎失败，文件已保留：{path}", ex);
            return new ShredFileOutcome(path, size, false, ex.Message);
        }
    }

    /// <summary>
    /// 批量粉碎
    /// </summary>
    /// <param name="paths">待粉碎文件路径</param>
    /// <param name="passes">覆写轮次（1 / 3 / 7）</param>
    /// <param name="progress">每完成一个文件回调一次</param>
    /// <param name="cancellationToken">取消令牌</param>
    public ShredResult Shred(
        IReadOnlyList<string> paths,
        int passes,
        IProgress<ShredFileOutcome>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var outcomes = new List<ShredFileOutcome>();
        var stopwatch = Stopwatch.StartNew();

        if (paths is null || paths.Count == 0)
        {
            return new ShredResult(outcomes, passes, stopwatch.Elapsed);
        }

        if (!IsSupportedPassCount(passes))
        {
            foreach (var path in paths)
            {
                outcomes.Add(new ShredFileOutcome(path ?? string.Empty, 0, false, "覆写次数必须是 1 / 3 / 7"));
            }

            return new ShredResult(outcomes, passes, stopwatch.Elapsed);
        }

        foreach (var path in paths)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                outcomes.Add(new ShredFileOutcome(path ?? string.Empty, 0, false, "操作已取消，文件未被删除"));
                continue;
            }

            var outcome = ShredFile(path, passes, cancellationToken);
            outcomes.Add(outcome);

            try
            {
                progress?.Report(outcome);
            }
            catch (Exception ex)
            {
                FileLogger.Warn("文件粉碎进度回调异常", ex);
            }
        }

        stopwatch.Stop();
        FileLogger.Info($"文件粉碎完成：成功 {outcomes.Count - CountFailed(outcomes)} / 失败 {CountFailed(outcomes)}，{passes} 次覆写，耗时 {stopwatch.Elapsed.TotalSeconds:F1}s");
        return new ShredResult(outcomes, passes, stopwatch.Elapsed);
    }

    private static int CountFailed(List<ShredFileOutcome> outcomes)
    {
        var count = 0;
        foreach (var outcome in outcomes)
        {
            if (!outcome.Success) count++;
        }

        return count;
    }

    /// <summary>
    /// 随机数据覆写整个文件体，逐轮 flush 到磁盘
    /// </summary>
    private static void Overwrite(string path, long size, int passes, CancellationToken cancellationToken)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None, ChunkSize, FileOptions.WriteThrough);
        var buffer = new byte[ChunkSize];

        for (var pass = 0; pass < passes; pass++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            stream.Position = 0;
            var remaining = size;

            while (remaining > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var chunk = (int)Math.Min(buffer.Length, remaining);
                RandomNumberGenerator.Fill(buffer.AsSpan(0, chunk));
                stream.Write(buffer, 0, chunk);
                remaining -= chunk;
            }

            stream.Flush(true);
        }

        // 保持文件长度与原文件一致，避免覆写过程被外部工具识别为异动
        stream.SetLength(size);
    }
}
