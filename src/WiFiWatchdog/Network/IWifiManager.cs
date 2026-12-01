using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace wifiwatchdog.network
{
    /// <summary>
    /// 无线网卡管理与控制抽象接口，负责底层状态查询、事件订阅、配置文件匹配与连接触发。
    /// </summary>
    public interface IWifiManager
    {
        /// <summary>
        /// 当底层 WLAN 接口或连接状态发生变化时触发。
        /// </summary>
        event System.EventHandler<WifiStateChangedEventArgs> WifiStateChanged;

        /// <summary>
        /// 获取当前系统中所有可用的无线网卡接口列表。
        /// </summary>
        /// <returns>无线接口信息只读集合。</returns>
        IReadOnlyList<WifiInterfaceInfo> ListInterfaces();

        /// <summary>
        /// 获取指定无线网卡的当前状态快照；若参数为空则自动选择首选无线网卡。
        /// </summary>
        /// <param name="interfaceName">目标无线网卡接口名、硬件描述或 GUID。</param>
        /// <returns>无线网卡当前状态快照。</returns>
        WifiSnapshot GetStatus(string interfaceName);

        /// <summary>
        /// 获取指定无线接口上已保存的 WLAN 配置文件名称列表（不包含密码等敏感信息）。
        /// </summary>
        /// <param name="interfaceName">目标无线接口名或 GUID。</param>
        /// <returns>已保存的配置文件名列表。</returns>
        IReadOnlyList<string> GetSavedProfiles(string interfaceName);

        /// <summary>
        /// 按给定目标 SSID 或已保存策略发起无线连接请求（仅提交异步连接请求，调用方需通过状态监控验证结果）。
        /// </summary>
        /// <param name="interfaceName">目标无线网卡接口名或 GUID。</param>
        /// <param name="targetSsid">期望连接的目标 SSID；为空且 <paramref name="allowAnySavedProfile"/> 为 true 时尝试可用配置。</param>
        /// <param name="allowAnySavedProfile">是否允许回退使用系统已保存的其他可用配置文件。</param>
        /// <param name="allowNetshFallback">Native API 失败时是否允许尝试通过 netsh 辅助发起连接。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>发起连接请求的受理结果。</returns>
        Task<WifiConnectResult> ConnectAsync(
            string interfaceName,
            string targetSsid,
            bool allowAnySavedProfile,
            bool allowNetshFallback,
            CancellationToken cancellationToken);

        /// <summary>
        /// 尝试重新启用被禁用的无线网卡（需要管理员权限）。
        /// </summary>
        /// <param name="interfaceName">无线网卡名称、描述或 GUID。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>操作是否成功及说明文本。</returns>
        Task<WifiConnectResult> TryEnableAdapterAsync(string interfaceName, CancellationToken cancellationToken);

        /// <summary>
        /// 判断当前进程是否具备管理员权限。
        /// </summary>
        /// <returns>若当前进程具有管理员权限返回 true，否则返回 false。</returns>
        bool IsRunningAsAdministrator();
    }
}
