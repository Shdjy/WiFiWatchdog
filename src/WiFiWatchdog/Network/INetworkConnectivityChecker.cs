using System.Threading;
using System.Threading.Tasks;
using wifiwatchdog.configuration;

namespace wifiwatchdog.network
{
    /// <summary>
    /// L1-L4 分层网络连通性检测接口。
    /// </summary>
    public interface INetworkConnectivityChecker
    {
        /// <summary>
        /// 基于无线连接快照和配置策略执行分层网络连通性检测。
        /// </summary>
        /// <param name="snapshot">当前无线网卡状态快照。</param>
        /// <param name="config">当前配置对象。</param>
        /// <param name="checkGatewayNow">本次是否执行 L3 网关 Ping 检测。</param>
        /// <param name="checkExternalNow">本次是否执行 L4 外部目标探测。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>包含各层级判定详情的检测结果。</returns>
        Task<ConnectivityCheckResult> CheckAsync(
            WifiSnapshot snapshot,
            WatchdogConfig config,
            bool checkGatewayNow,
            bool checkExternalNow,
            CancellationToken cancellationToken);

        /// <summary>
        /// 尝试对指定无线接口执行 DHCP IP 续租操作（仅在明确授权时调用）。
        /// </summary>
        /// <param name="interfaceName">目标无线网卡接口名称。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>执行是否成功。</returns>
        Task<bool> TryRenewIpAsync(string interfaceName, CancellationToken cancellationToken);
    }
}
