namespace MiniStew.Service;

using MiniStew.Core.Interfaces;
using MiniStew.Core.Models;
using MiniStew.Service.Logging;

/// <summary>
/// 心跳包装器 —— 记录最近一次心跳时间与健康状态，供进程存活探测使用。
/// </summary>
internal sealed class HeartbeatWrapper : IHealthHeartbeat
{
    private readonly object _sync = new();
    private HeartbeatState _state = new(DateTime.MinValue, HealthStatus.Healthy);

    public HeartbeatState ReadLastHeartbeat()
    {
        lock (_sync)
        {
            return _state;
        }
    }

    public void Ping()
    {
        var now = DateTime.UtcNow;
        lock (_sync)
        {
            _state = new HeartbeatState(now, HealthStatus.Healthy);
        }

        Logger.Debug("Heartbeat OK " + now.ToString("O"));
    }
}
