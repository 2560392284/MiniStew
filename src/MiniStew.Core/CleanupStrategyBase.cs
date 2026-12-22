namespace MiniStew.Core.Policies;

using System.Collections.Generic;

/// <summary>
/// 清理策略抽象基类 —— 所有具体的缓存/临时文件/日志清理逻辑均继承此类实现 ExecuteAsync。
/// </summary>
public abstract class CleanupStrategyBase
{
    /// <summary>策略名称，用于日志与 UI 展示，如 "Chrome 缓存"</summary>
    public abstract string DisplayName { get; }

    /// <summary>是否支持在后台静默执行</summary>
    public virtual bool SupportsSilentMode => true;

    /// <summary>执行一次清理并返回受影响文件数量与预估可回收空间</summary>
    /// <param name="cancellationToken">取消令牌</param>
    public abstract Task<CleanupResult> ExecuteAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// 清理执行结果 DTO
/// </summary>
public record CleanupResult(
    long FilesRemoved,           // 被删除的文件数量
    long SpaceRecoveredBytes     // 预估恢复空间（字节）
);
