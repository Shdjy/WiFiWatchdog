using System;

namespace wifiwatchdog.network
{
    /// <summary>
    /// 单次检测获取的无线接口状态完整快照。
    /// </summary>
    public sealed class WifiSnapshot
    {
        private WifiConnectionState m_state;
        private Guid m_interfaceGuid;
        private string m_interfaceName;
        private string m_interfaceDescription;
        private string m_currentSsid;
        private string m_profileName;
        private uint m_signalQuality;
        private bool m_isConnecting;
        private bool m_isWlanServiceAvailable;
        private bool m_isRadioOff;
        private int m_nativeErrorCode;
        private string m_statusReason;
        private DateTime m_capturedAtLocal;

        /// <summary>
        /// 初始化 <see cref="WifiSnapshot"/> 实例。
        /// </summary>
        public WifiSnapshot()
        {
            m_state = WifiConnectionState.Unknown;
            m_interfaceGuid = Guid.Empty;
            m_interfaceName = string.Empty;
            m_interfaceDescription = string.Empty;
            m_currentSsid = string.Empty;
            m_profileName = string.Empty;
            m_isWlanServiceAvailable = true;
            m_statusReason = string.Empty;
            m_capturedAtLocal = DateTime.Now;
        }

        /// <summary>
        /// 获取或设置无线状态判定枚举。
        /// </summary>
        public WifiConnectionState State
        {
            get
            {
                return m_state;
            }
            set
            {
                m_state = value;
            }
        }

        /// <summary>
        /// 获取或设置无线接口 GUID。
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
        /// 获取或设置无线接口系统名称（如 "WLAN"）。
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
        /// 获取或设置无线网卡硬件描述。
        /// </summary>
        public string InterfaceDescription
        {
            get
            {
                return m_interfaceDescription ?? string.Empty;
            }
            set
            {
                m_interfaceDescription = value ?? string.Empty;
            }
        }

        /// <summary>
        /// 获取或设置当前已连接的 SSID。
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
        /// 获取或设置当前信号质量（0-100）。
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

        /// <summary>
        /// 获取或设置无线网卡当前是否正在执行系统关联/认证过程。
        /// </summary>
        public bool IsConnecting
        {
            get
            {
                return m_isConnecting;
            }
            set
            {
                m_isConnecting = value;
            }
        }

        /// <summary>
        /// 获取或设置 Windows WLAN AutoConfig 服务是否处于可用状态。
        /// </summary>
        public bool IsWlanServiceAvailable
        {
            get
            {
                return m_isWlanServiceAvailable;
            }
            set
            {
                m_isWlanServiceAvailable = value;
            }
        }

        /// <summary>
        /// 获取或设置无线电射频开关是否处于关闭状态。
        /// </summary>
        public bool IsRadioOff
        {
            get
            {
                return m_isRadioOff;
            }
            set
            {
                m_isRadioOff = value;
            }
        }

        /// <summary>
        /// 获取或设置底层 Windows API 返回的错误码（0 表示无错误）。
        /// </summary>
        public int NativeErrorCode
        {
            get
            {
                return m_nativeErrorCode;
            }
            set
            {
                m_nativeErrorCode = value;
            }
        }

        /// <summary>
        /// 获取或设置状态或异常详细说明。
        /// </summary>
        public string StatusReason
        {
            get
            {
                return m_statusReason ?? string.Empty;
            }
            set
            {
                m_statusReason = value ?? string.Empty;
            }
        }

        /// <summary>
        /// 获取或设置采样时间（本地时间）。
        /// </summary>
        public DateTime CapturedAtLocal
        {
            get
            {
                return m_capturedAtLocal;
            }
            set
            {
                m_capturedAtLocal = value;
            }
        }
    }
}
