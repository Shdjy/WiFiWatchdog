using System;

namespace wifiwatchdog.network
{
    /// <summary>
    /// 系统 WLAN 状态异步通知事件类型。
    /// </summary>
    public enum WifiEventKind
    {
        /// <summary>其他一般性无线状态变更。</summary>
        Other = 0,

        /// <summary>无线连接完成。</summary>
        ConnectionComplete = 1,

        /// <summary>无线连接断开。</summary>
        Disconnected = 2,

        /// <summary>无线接口到达（如驱动重初始化完成或设备接入）。</summary>
        InterfaceArrival = 3,

        /// <summary>无线接口移除（如网卡禁用或驱动重置）。</summary>
        InterfaceRemoval = 4,

        /// <summary>尝试连接失败。</summary>
        ConnectionAttemptFailed = 5
    }

    /// <summary>
    /// WLAN 原生状态变更事件参数。
    /// </summary>
    public sealed class WifiStateChangedEventArgs : EventArgs
    {
        private readonly WifiEventKind m_eventKind;
        private readonly Guid m_interfaceGuid;
        private readonly uint m_notificationCode;
        private readonly string m_description;

        /// <summary>
        /// 初始化 <see cref="WifiStateChangedEventArgs"/> 实例。
        /// </summary>
        /// <param name="eventKind">事件分类。</param>
        /// <param name="interfaceGuid">触发事件的无线接口 GUID。</param>
        /// <param name="notificationCode">原始 WLAN 通知代码。</param>
        /// <param name="description">事件描述。</param>
        public WifiStateChangedEventArgs(
            WifiEventKind eventKind,
            Guid interfaceGuid,
            uint notificationCode,
            string description)
        {
            m_eventKind = eventKind;
            m_interfaceGuid = interfaceGuid;
            m_notificationCode = notificationCode;
            m_description = description ?? string.Empty;
        }

        /// <summary>
        /// 获取事件分类。
        /// </summary>
        public WifiEventKind EventKind
        {
            get
            {
                return m_eventKind;
            }
        }

        /// <summary>
        /// 获取发生变更的接口 GUID。
        /// </summary>
        public Guid InterfaceGuid
        {
            get
            {
                return m_interfaceGuid;
            }
        }

        /// <summary>
        /// 获取原始 Windows WLAN 通知码。
        /// </summary>
        public uint NotificationCode
        {
            get
            {
                return m_notificationCode;
            }
        }

        /// <summary>
        /// 获取事件说明文本。
        /// </summary>
        public string Description
        {
            get
            {
                return m_description;
            }
        }
    }

    /// <summary>
    /// 单次发起无线连接请求的操作结果。
    /// </summary>
    public sealed class WifiConnectResult
    {
        private readonly bool m_requestAccepted;
        private readonly int m_errorCode;
        private readonly string m_usedProfileName;
        private readonly string m_targetSsid;
        private readonly string m_message;

        /// <summary>
        /// 初始化 <see cref="WifiConnectResult"/> 实例。
        /// </summary>
        /// <param name="requestAccepted">连接请求是否已被系统成功受理。</param>
        /// <param name="errorCode">错误码（0 表示成功）。</param>
        /// <param name="usedProfileName">使用的配置文件名。</param>
        /// <param name="targetSsid">目标 SSID。</param>
        /// <param name="message">结果描述。</param>
        public WifiConnectResult(
            bool requestAccepted,
            int errorCode,
            string usedProfileName,
            string targetSsid,
            string message)
        {
            m_requestAccepted = requestAccepted;
            m_errorCode = errorCode;
            m_usedProfileName = usedProfileName ?? string.Empty;
            m_targetSsid = targetSsid ?? string.Empty;
            m_message = message ?? string.Empty;
        }

        /// <summary>
        /// 获取连接指令是否已被底层接口接受。
        /// </summary>
        public bool RequestAccepted
        {
            get
            {
                return m_requestAccepted;
            }
        }

        /// <summary>
        /// 获取底层错误码。
        /// </summary>
        public int ErrorCode
        {
            get
            {
                return m_errorCode;
            }
        }

        /// <summary>
        /// 获取实际使用的 WLAN 配置文件名称。
        /// </summary>
        public string UsedProfileName
        {
            get
            {
                return m_usedProfileName;
            }
        }

        /// <summary>
        /// 获取目标 SSID。
        /// </summary>
        public string TargetSsid
        {
            get
            {
                return m_targetSsid;
            }
        }

        /// <summary>
        /// 获取操作详情说明。
        /// </summary>
        public string Message
        {
            get
            {
                return m_message;
            }
        }
    }
}
