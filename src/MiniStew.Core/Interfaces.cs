using MiniStew.Core.Models;

namespace MiniStew.Core.Interfaces;

/// <summary>
/// 系统数据采集器接口 —— 一次调用返回当前时刻的系统全量快照
/// </summary>
public interface ISystemCollector
{
    /// <param name="topN">每个指标取前 N 个高占用项；默认 8</param>
    /// <param name="cancellationToken">取消令牌</param>
    Task<SystemSnapshot> CollectAsync(int topN = 8, CancellationToken cancellationToken = default);
}

/// <summary>
/// 采集循环控制接口，由守护进程实现后台轮询调度
/// </summary>
public interface ISampleScheduler
{
    /// <summary>开始周期性采样</summary>
    ValueTask StartAsync(int intervalSeconds = 1, CancellationToken cancellationToken = default);
    /// <summary>停止并释放资源</summary>
    ValueTask StopAsync();
}

/// <summary>
/// 健康检查心跳接口 —— 服务层定期调用以判断自身是否存活
/// </summary>
public interface IHealthHeartbeat
{
    /// <returns>上次心跳时间戳及状态</returns>
    HeartbeatState ReadLastHeartbeat();
    /// <summary>记录一次心跳成功</summary>
    void Ping();
}

public sealed record HeartbeatState(DateTime LastPingUtc, HealthStatus Status);
