using System.Collections.Generic;

namespace wifiwatchdog.network
{
    /// <summary>
    /// 总体网络连通性状态等级（对应需求文档 4.4 节 L1-L4 分层模型）。
    /// </summary>
    public enum ConnectivityHealthStatus
    {
        /// <summary>连通性完全正常。</summary>
        Healthy = 0,

        /// <summary>L1 无线链路未连接。</summary>
        WifiNotConnected = 1,

        /// <summary>L2 已连上 Wi-Fi 但未获取到有效 IP 或默认网关。</summary>
        MissingValidIpOrGateway = 2,

        /// <summary>L3 已分配有效 IP，但默认网关不可达。</summary>
        GatewayUnreachable = 3,

        /// <summary>L4 默认网关可达，但配置的外部网络目标不可达。</summary>
        ExternalUnreachable = 4
    }

    /// <summary>
    /// L1-L4 分层网络连通性检测汇总结果。
    /// </summary>
    public sealed class ConnectivityCheckResult
    {
        private ConnectivityHealthStatus m_healthStatus;
        private bool m_hasValidIpv4;
        private string m_ipv4Address;
        private List<string> m_gatewayAddresses;
        private bool m_gatewayChecked;
        private bool m_gatewayReachable;
        private long m_gatewayRoundtripMs;
        private bool m_externalChecked;
        private bool m_externalReachable;
        private string m_reachedExternalTarget;
        private string m_summary;

        /// <summary>
        /// 初始化 <see cref="ConnectivityCheckResult"/> 实例。
        /// </summary>
        public ConnectivityCheckResult()
        {
            m_healthStatus = ConnectivityHealthStatus.Healthy;
            m_ipv4Address = string.Empty;
            m_gatewayAddresses = new List<string>();
            m_reachedExternalTarget = string.Empty;
            m_summary = string.Empty;
        }

        /// <summary>
        /// 获取或设置总体连通性健康状态。
        /// </summary>
        public ConnectivityHealthStatus HealthStatus
        {
            get
            {
                return m_healthStatus;
            }
            set
            {
                m_healthStatus = value;
            }
        }

        /// <summary>
        /// 获取或设置是否具有有效的单播 IPv4 地址（非 169.254.x.x APIPA）。
        /// </summary>
        public bool HasValidIpv4
        {
            get
            {
                return m_hasValidIpv4;
            }
            set
            {
                m_hasValidIpv4 = value;
            }
        }

        /// <summary>
        /// 获取或设置本机当前 IPv4 地址文本。
        /// </summary>
        public string Ipv4Address
        {
            get
            {
                return m_ipv4Address ?? string.Empty;
            }
            set
            {
                m_ipv4Address = value ?? string.Empty;
            }
        }

        /// <summary>
        /// 获取或设置网卡的默认网关地址列表。
        /// </summary>
        public List<string> GatewayAddresses
        {
            get
            {
                return m_gatewayAddresses;
            }
            set
            {
                m_gatewayAddresses = value ?? new List<string>();
            }
        }

        /// <summary>
        /// 获取或设置本次检测是否执行了网关可达性探测。
        /// </summary>
        public bool GatewayChecked
        {
            get
            {
                return m_gatewayChecked;
            }
            set
            {
                m_gatewayChecked = value;
            }
        }

        /// <summary>
        /// 获取或设置网关是否可达。
        /// </summary>
        public bool GatewayReachable
        {
            get
            {
                return m_gatewayReachable;
            }
            set
            {
                m_gatewayReachable = value;
            }
        }

        /// <summary>
        /// 获取或设置网关探测往返耗时（毫秒）。
        /// </summary>
        public long GatewayRoundtripMs
        {
            get
            {
                return m_gatewayRoundtripMs;
            }
            set
            {
                m_gatewayRoundtripMs = value;
            }
        }

        /// <summary>
        /// 获取或设置本次检测是否执行了外部网络目标探测。
        /// </summary>
        public bool ExternalChecked
        {
            get
            {
                return m_externalChecked;
            }
            set
            {
                m_externalChecked = value;
            }
        }

        /// <summary>
        /// 获取或设置外部网络目标是否至少有一个可达。
        /// </summary>
        public bool ExternalReachable
        {
            get
            {
                return m_externalReachable;
            }
            set
            {
                m_externalReachable = value;
            }
        }

        /// <summary>
        /// 获取或设置成功响应探测的外网目标地址。
        /// </summary>
        public string ReachedExternalTarget
        {
            get
            {
                return m_reachedExternalTarget ?? string.Empty;
            }
            set
            {
                m_reachedExternalTarget = value ?? string.Empty;
            }
        }

        /// <summary>
        /// 获取或设置检测结果可读摘要信息。
        /// </summary>
        public string Summary
        {
            get
            {
                return m_summary ?? string.Empty;
            }
            set
            {
                m_summary = value ?? string.Empty;
            }
        }
    }
}
