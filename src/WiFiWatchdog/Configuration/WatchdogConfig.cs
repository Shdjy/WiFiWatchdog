using System;
using System.Collections.Generic;

namespace wifiwatchdog.configuration
{
    /// <summary>
    /// WiFiWatchdog 运行配置实体，包含所有监控、重连、连通性检测及日志参数。
    /// </summary>
    public sealed class WatchdogConfig
    {
        /// <summary>默认状态检查周期（秒）。</summary>
        public const int kDefaultCheckIntervalSeconds = 5;

        /// <summary>默认断线二次确认间隔（秒）。</summary>
        public const int kDefaultConfirmDisconnectSeconds = 3;

        /// <summary>默认单次连接等待超时（秒）。</summary>
        public const int kDefaultConnectTimeoutSeconds = 15;

        /// <summary>默认连续失败告警阈值（次）。</summary>
        public const int kDefaultConsecutiveFailureAlertThreshold = 5;

        /// <summary>默认恢复稳定确认时间（秒）。</summary>
        public const int kDefaultRecoveryStabilizationSeconds = 10;

        /// <summary>默认网关检测周期（秒）。</summary>
        public const int kDefaultGatewayCheckIntervalSeconds = 15;

        /// <summary>默认网关 Ping 超时时间（毫秒）。</summary>
        public const int kDefaultPingTimeoutMs = 2000;

        /// <summary>默认外网检测周期（秒）。</summary>
        public const int kDefaultExternalCheckIntervalSeconds = 30;

        /// <summary>默认外网检测超时时间（毫秒）。</summary>
        public const int kDefaultExternalCheckTimeoutMs = 3000;

        /// <summary>默认日志目录。</summary>
        public const string kDefaultLogDirectory = "logs";

        /// <summary>默认日志保留天数。</summary>
        public const int kDefaultLogRetentionDays = 7;

        private string m_interfaceName;
        private string m_targetSsid;
        private bool m_allowAnySavedProfile;
        private bool m_switchToTargetIfConnectedOther;
        private int m_checkIntervalSeconds;
        private int m_confirmDisconnectSeconds;
        private int m_connectTimeoutSeconds;
        private List<int> m_retryIntervalsSeconds;
        private int m_consecutiveFailureAlertThreshold;
        private int m_recoveryStabilizationSeconds;
        private bool m_autoConnectEnabled;
        private bool m_allowNetshFallback;
        private bool m_gatewayCheckEnabled;
        private int m_gatewayCheckIntervalSeconds;
        private int m_pingTimeoutMs;
        private bool m_externalCheckEnabled;
        private int m_externalCheckIntervalSeconds;
        private int m_externalCheckTimeoutMs;
        private List<string> m_externalCheckTargets;
        private bool m_enableDisabledAdapter;
        private bool m_renewIpOnMissingIp;
        private string m_logDirectory;
        private int m_logRetentionDays;

        /// <summary>
        /// 初始化带有安全默认值的 <see cref="WatchdogConfig"/> 实例。
        /// </summary>
        public WatchdogConfig()
        {
            m_interfaceName = string.Empty;
            m_targetSsid = string.Empty;
            m_allowAnySavedProfile = false;
            m_switchToTargetIfConnectedOther = false;
            m_checkIntervalSeconds = kDefaultCheckIntervalSeconds;
            m_confirmDisconnectSeconds = kDefaultConfirmDisconnectSeconds;
            m_connectTimeoutSeconds = kDefaultConnectTimeoutSeconds;
            m_retryIntervalsSeconds = CreateDefaultRetryIntervals();
            m_consecutiveFailureAlertThreshold = kDefaultConsecutiveFailureAlertThreshold;
            m_recoveryStabilizationSeconds = kDefaultRecoveryStabilizationSeconds;
            m_autoConnectEnabled = true;
            m_allowNetshFallback = true;
            m_gatewayCheckEnabled = true;
            m_gatewayCheckIntervalSeconds = kDefaultGatewayCheckIntervalSeconds;
            m_pingTimeoutMs = kDefaultPingTimeoutMs;
            m_externalCheckEnabled = false;
            m_externalCheckIntervalSeconds = kDefaultExternalCheckIntervalSeconds;
            m_externalCheckTimeoutMs = kDefaultExternalCheckTimeoutMs;
            m_externalCheckTargets = CreateDefaultExternalTargets();
            m_enableDisabledAdapter = false;
            m_renewIpOnMissingIp = false;
            m_logDirectory = kDefaultLogDirectory;
            m_logRetentionDays = kDefaultLogRetentionDays;
        }

        /// <summary>
        /// 获取或设置目标无线网卡接口名称、描述或 GUID；为空时自动选择首个无线网卡。
        /// </summary>
        public string InterfaceName
        {
            get
            {
                return m_interfaceName;
            }
            set
            {
                m_interfaceName = value ?? string.Empty;
            }
        }

        /// <summary>
        /// 获取或设置目标无线网络名称（SSID）。
        /// </summary>
        public string TargetSSID
        {
            get
            {
                return m_targetSsid;
            }
            set
            {
                m_targetSsid = value ?? string.Empty;
            }
        }

        /// <summary>
        /// 获取或设置是否允许连接 Windows 已保存的任意可用配置文件（当未指定 TargetSSID 或目标不可用时）。
        /// </summary>
        public bool AllowAnySavedProfile
        {
            get
            {
                return m_allowAnySavedProfile;
            }
            set
            {
                m_allowAnySavedProfile = value;
            }
        }

        /// <summary>
        /// 获取或设置当前已连接其他无线网络时是否自动切换回 TargetSSID。
        /// </summary>
        public bool SwitchToTargetIfConnectedOther
        {
            get
            {
                return m_switchToTargetIfConnectedOther;
            }
            set
            {
                m_switchToTargetIfConnectedOther = value;
            }
        }

        /// <summary>
        /// 获取或设置正常监控期间的状态检查周期（秒）。
        /// </summary>
        public int CheckIntervalSeconds
        {
            get
            {
                return m_checkIntervalSeconds;
            }
            set
            {
                m_checkIntervalSeconds = value;
            }
        }

        /// <summary>
        /// 获取或设置检测到断开后的二次确认等待时间（秒）。
        /// </summary>
        public int ConfirmDisconnectSeconds
        {
            get
            {
                return m_confirmDisconnectSeconds;
            }
            set
            {
                m_confirmDisconnectSeconds = value;
            }
        }

        /// <summary>
        /// 获取或设置发起重连后的单次等待超时时间（秒）。
        /// </summary>
        public int ConnectTimeoutSeconds
        {
            get
            {
                return m_connectTimeoutSeconds;
            }
            set
            {
                m_connectTimeoutSeconds = value;
            }
        }

        /// <summary>
        /// 获取或设置重连失败后的阶梯重试间隔列表（秒）。
        /// </summary>
        public List<int> RetryIntervalsSeconds
        {
            get
            {
                return m_retryIntervalsSeconds;
            }
            set
            {
                m_retryIntervalsSeconds = value ?? new List<int>();
            }
        }

        /// <summary>
        /// 获取或设置触发严重告警的连续重连失败次数阈值。
        /// </summary>
        public int ConsecutiveFailureAlertThreshold
        {
            get
            {
                return m_consecutiveFailureAlertThreshold;
            }
            set
            {
                m_consecutiveFailureAlertThreshold = value;
            }
        }

        /// <summary>
        /// 获取或设置重连成功后的稳定观察确认时间（秒）。
        /// </summary>
        public int RecoveryStabilizationSeconds
        {
            get
            {
                return m_recoveryStabilizationSeconds;
            }
            set
            {
                m_recoveryStabilizationSeconds = value;
            }
        }

        /// <summary>
        /// 获取或设置是否启用自动重连功能。
        /// </summary>
        public bool AutoConnectEnabled
        {
            get
            {
                return m_autoConnectEnabled;
            }
            set
            {
                m_autoConnectEnabled = value;
            }
        }

        /// <summary>
        /// 获取或设置在 Native WLAN API 连接异常时是否允许回退使用 netsh 辅助连接。
        /// </summary>
        public bool AllowNetshFallback
        {
            get
            {
                return m_allowNetshFallback;
            }
            set
            {
                m_allowNetshFallback = value;
            }
        }

        /// <summary>
        /// 获取或设置是否启用 L3 默认网关可达性检测。
        /// </summary>
        public bool GatewayCheckEnabled
        {
            get
            {
                return m_gatewayCheckEnabled;
            }
            set
            {
                m_gatewayCheckEnabled = value;
            }
        }

        /// <summary>
        /// 获取或设置网关检测周期（秒）。
        /// </summary>
        public int GatewayCheckIntervalSeconds
        {
            get
            {
                return m_gatewayCheckIntervalSeconds;
            }
            set
            {
                m_gatewayCheckIntervalSeconds = value;
            }
        }

        /// <summary>
        /// 获取或设置网关探测 Ping 超时时间（毫秒）。
        /// </summary>
        public int PingTimeoutMs
        {
            get
            {
                return m_pingTimeoutMs;
            }
            set
            {
                m_pingTimeoutMs = value;
            }
        }

        /// <summary>
        /// 获取或设置是否启用 L4 外部网络连通性检测。
        /// </summary>
        public bool ExternalCheckEnabled
        {
            get
            {
                return m_externalCheckEnabled;
            }
            set
            {
                m_externalCheckEnabled = value;
            }
        }

        /// <summary>
        /// 获取或设置外部网络检测周期（秒）。
        /// </summary>
        public int ExternalCheckIntervalSeconds
        {
            get
            {
                return m_externalCheckIntervalSeconds;
            }
            set
            {
                m_externalCheckIntervalSeconds = value;
            }
        }

        /// <summary>
        /// 获取或设置外部网络检测超时时间（毫秒）。
        /// </summary>
        public int ExternalCheckTimeoutMs
        {
            get
            {
                return m_externalCheckTimeoutMs;
            }
            set
            {
                m_externalCheckTimeoutMs = value;
            }
        }

        /// <summary>
        /// 获取或设置外部网络连通性检测目标地址列表（IP 或域名）。
        /// </summary>
        public List<string> ExternalCheckTargets
        {
            get
            {
                return m_externalCheckTargets;
            }
            set
            {
                m_externalCheckTargets = value ?? new List<string>();
            }
        }

        /// <summary>
        /// 获取或设置在检测到无线网卡被禁用时是否尝试自动重新启用（需管理员权限，默认关闭）。
        /// </summary>
        public bool EnableDisabledAdapter
        {
            get
            {
                return m_enableDisabledAdapter;
            }
            set
            {
                m_enableDisabledAdapter = value;
            }
        }

        /// <summary>
        /// 获取或设置在已连接 Wi-Fi 但缺失有效 IP 时是否尝试执行 DHCP 续租（默认关闭）。
        /// </summary>
        public bool RenewIpOnMissingIp
        {
            get
            {
                return m_renewIpOnMissingIp;
            }
            set
            {
                m_renewIpOnMissingIp = value;
            }
        }

        /// <summary>
        /// 获取或设置日志文件保存目录，支持相对路径（相对程序基目录）或绝对路径。
        /// </summary>
        public string LogDirectory
        {
            get
            {
                return m_logDirectory;
            }
            set
            {
                m_logDirectory = value ?? string.Empty;
            }
        }

        /// <summary>
        /// 获取或设置历史日志文件保留天数。
        /// </summary>
        public int LogRetentionDays
        {
            get
            {
                return m_logRetentionDays;
            }
            set
            {
                m_logRetentionDays = value;
            }
        }

        /// <summary>
        /// 创建默认重试间隔序列副本（5, 10, 20, 30 秒）。
        /// </summary>
        /// <returns>默认重试间隔列表。</returns>
        public static List<int> CreateDefaultRetryIntervals()
        {
            return new List<int> { 5, 10, 20, 30 };
        }

        /// <summary>
        /// 创建默认外网检测目标列表副本。
        /// </summary>
        /// <returns>默认外网检测目标列表。</returns>
        public static List<string> CreateDefaultExternalTargets()
        {
            return new List<string> { "223.5.5.5", "8.8.8.8" };
        }

        /// <summary>
        /// 深拷贝当前配置对象。
        /// </summary>
        /// <returns>包含相同配置值的独立副本。</returns>
        public WatchdogConfig Clone()
        {
            WatchdogConfig copy = new WatchdogConfig
            {
                InterfaceName = m_interfaceName,
                TargetSSID = m_targetSsid,
                AllowAnySavedProfile = m_allowAnySavedProfile,
                SwitchToTargetIfConnectedOther = m_switchToTargetIfConnectedOther,
                CheckIntervalSeconds = m_checkIntervalSeconds,
                ConfirmDisconnectSeconds = m_confirmDisconnectSeconds,
                ConnectTimeoutSeconds = m_connectTimeoutSeconds,
                RetryIntervalsSeconds = m_retryIntervalsSeconds != null
                    ? new List<int>(m_retryIntervalsSeconds)
                    : new List<int>(),
                ConsecutiveFailureAlertThreshold = m_consecutiveFailureAlertThreshold,
                RecoveryStabilizationSeconds = m_recoveryStabilizationSeconds,
                AutoConnectEnabled = m_autoConnectEnabled,
                AllowNetshFallback = m_allowNetshFallback,
                GatewayCheckEnabled = m_gatewayCheckEnabled,
                GatewayCheckIntervalSeconds = m_gatewayCheckIntervalSeconds,
                PingTimeoutMs = m_pingTimeoutMs,
                ExternalCheckEnabled = m_externalCheckEnabled,
                ExternalCheckIntervalSeconds = m_externalCheckIntervalSeconds,
                ExternalCheckTimeoutMs = m_externalCheckTimeoutMs,
                ExternalCheckTargets = m_externalCheckTargets != null
                    ? new List<string>(m_externalCheckTargets)
                    : new List<string>(),
                EnableDisabledAdapter = m_enableDisabledAdapter,
                RenewIpOnMissingIp = m_renewIpOnMissingIp,
                LogDirectory = m_logDirectory,
                LogRetentionDays = m_logRetentionDays
            };

            return copy;
        }
    }
}
