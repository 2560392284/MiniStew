namespace MiniStew.Core.Ipc;

using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using MiniStew.Core.Logging;
using MiniStew.Core.Models;

/// <summary>
/// 守护进程与 UI 之间的只读快照 IPC。
/// 服务端（Service）把每秒采集的最新快照写入命名管道，客户端（UI）优先读取；
/// 服务未运行或不可达时，UI 自动退回本地采集，保证功能不降级。
/// </summary>
public static class SnapshotIpc
{
    /// <summary>命名管道名称（带版本后缀，便于未来协议升级）</summary>
    public const string PipeName = "ministew-snapshot-v1";

    /// <summary>UI 连接等待上限，避免服务离线时阻塞界面</summary>
    public const int ConnectTimeoutMilliseconds = 250;

    /// <summary>创建服务端管道实例；授予已认证用户读写权限，使 SYSTEM 服务与交互式 UI 可跨权限通信</summary>
    public static NamedPipeServerStream CreateServerPipe()
    {
        // 使用标准 SDDL：SYSTEM 完全控制，所有用户可连接读取快照；
        // 显式传入 additionalAccessRights=0，避免 ACL 包默认请求 WRITE_DAC 导致权限不足
        var security = new PipeSecurity();
        security.SetSecurityDescriptorSddlForm("D:P(A;;GA;;;SY)(A;;GRGW;;;WD)");
        return NamedPipeServerStreamAcl.Create(
            PipeName,
            PipeDirection.Out,
            maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            inBufferSize: 0,
            outBufferSize: 0,
            pipeSecurity: security,
            inheritability: System.IO.HandleInheritability.None,
            additionalAccessRights: 0);
    }

    /// <summary>尝试从守护进程读取最新快照；服务不可用时返回 null</summary>
    public static SystemSnapshot? TryReadSnapshot(int timeoutMilliseconds = ConnectTimeoutMilliseconds)
    {
        try
        {
            using var client = new NamedPipeClientStream(
                ".",
                PipeName,
                PipeDirection.In,
                PipeOptions.None);
            client.Connect(timeoutMilliseconds);
            return JsonSerializer.Deserialize(client, MiniStewJsonContext.Default.SystemSnapshot);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            // 服务未启动、正在重启或无权限：由调用方回退到本地采集
            FileLogger.Debug("读取守护进程快照失败，回退本地采集：" + ex.GetType().Name + ": " + ex.Message);
            return null;
        }
    }

    /// <summary>异步读取最新快照，不阻塞 UI 线程</summary>
    public static async Task<SystemSnapshot?> TryReadSnapshotAsync(int timeoutMilliseconds = ConnectTimeoutMilliseconds)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.In, PipeOptions.None);
            return await Task.Run(() =>
            {
                client.Connect(timeoutMilliseconds);
                return JsonSerializer.Deserialize(client, MiniStewJsonContext.Default.SystemSnapshot);
            }).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException or IOException or UnauthorizedAccessException or ArgumentException or System.Text.Json.JsonException)
        {
            FileLogger.Debug("读取守护进程快照失败，回退本地采集：" + ex.GetType().Name + ": " + ex.Message);
            return null;
        }
    }

    /// <summary>
    /// 后台循环：接受客户端连接并把 <paramref name="provider"/> 提供的最新快照写出。
    /// 每次调用结束后销毁管道实例，避免并发客户端共享状态。
    /// </summary>
    public static async Task ServeAsync(Func<SystemSnapshot> provider, CancellationToken cancellationToken = default)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = CreateServerPipe();
                await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);

                var snapshot = provider();
                await JsonSerializer.SerializeAsync(
                    server,
                    snapshot,
                    MiniStewJsonContext.Default.SystemSnapshot,
                    cancellationToken).ConfigureAwait(false);
                await server.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
            {
                // 客户端断开或权限协商失败属于常态，降级为 Debug，避免刷屏
                FileLogger.Debug("快照 IPC 连接处理结束：" + ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                server?.Dispose();
            }
        }
    }
}
