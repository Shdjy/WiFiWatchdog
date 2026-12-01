using System;

namespace wifiwatchdog.network
{
    /// <summary>
    /// 无线网卡接口元数据，汇总 Native WLAN 接口信息与系统网络接口名称。
    /// </summary>
    public sealed class WifiInterfaceInfo
    {
        private Guid m_interfaceGuid;
        private string m_interfaceName;
        private string m_description;
        private bool m_isConnected;
        private string m_currentSsid;
        private string m_profileName;
        private uint m_signalQuality;

        /// <summary>
        /// 获取或设置无线网卡接口 GUID。
        /// </summary>
        public Guid InterfaceGuid
        {
            get
            {
                return m_interfaceGuid;
            }
            set
            {
                m_interfaceGuid = value;
            }
        }

        /// <summary>
        /// 获取或设置系统网络连接名称（如 "WLAN" 或 "Wi-Fi"）。
        /// </summary>
        public string InterfaceName
        {
            get
            {
                return m_interfaceName ?? string.Empty;
            }
            set
            {
                m_interfaceName = value ?? string.Empty;
            }
        }

        /// <summary>
        /// 获取或设置网卡硬件描述名称。
        /// </summary>
        public string Description
        {
            get
            {
                return m_description ?? string.Empty;
            }
            set
            {
                m_description = value ?? string.Empty;
            }
        }

        /// <summary>
        /// 获取或设置当前接口是否处于已连接状态。
        /// </summary>
        public bool IsConnected
        {
            get
            {
                return m_isConnected;
            }
            set
            {
                m_isConnected = value;
            }
        }

        /// <summary>
        /// 获取或设置当前连接的 SSID（未连接时为空字符串）。
        /// </summary>
        public string CurrentSsid
        {
            get
            {
                return m_currentSsid ?? string.Empty;
            }
            set
            {
                m_currentSsid = value ?? string.Empty;
            }
        }

        /// <summary>
        /// 获取或设置当前使用的 WLAN 配置文件名称。
        /// </summary>
        public string ProfileName
        {
            get
            {
                return m_profileName ?? string.Empty;
            }
            set
            {
                m_profileName = value ?? string.Empty;
            }
        }

        /// <summary>
        /// 获取或设置无线信号质量百分比（0-100）。
        /// </summary>
        public uint SignalQuality
        {
            get
            {
                return m_signalQuality;
            }
            set
            {
                m_signalQuality = value;
            }
        }
    }
}
