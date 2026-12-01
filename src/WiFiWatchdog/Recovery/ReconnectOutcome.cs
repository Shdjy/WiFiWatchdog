using System;

namespace wifiwatchdog.recovery
{
    /// <summary>
    /// 单次自动重连尝试的执行状态分类。
    /// </summary>
    public enum ReconnectStatus
    {
        /// <summary>重连并稳定确认成功。</summary>
        Succeeded = 0,

        /// <summary>重连失败（请求被拒绝、超时或稳定期内再次掉线）。</summary>
        Failed = 1,

        /// <summary>已有其他重连任务正在执行，本次并发请求被跳过。</summary>
        AlreadyInProgress = 2,

        /// <summary>当前配置策略禁止或未定义重连目标，未执行重连。</summary>
        SkippedByPolicy = 3,

        /// <summary>因程序退出或取消信号中止。</summary>
        Cancelled = 4
    }

    /// <summary>
    /// 自动重连单次执行结果详情。
    /// </summary>
    public sealed class ReconnectOutcome
    {
        private readonly ReconnectStatus m_status;
        private readonly string m_connectedSsid;
        private readonly string m_usedProfile;
        private readonly int m_errorCode;
        private readonly long m_durationMilliseconds;
        private readonly string m_message;

        /// <summary>
        /// 初始化 <see cref="ReconnectOutcome"/> 实例。
        /// </summary>
        /// <param name="status">执行状态分类。</param>
        /// <param name="connectedSsid">已成功连接到的 SSID。</param>
        /// <param name="usedProfile">使用的 WLAN 配置文件名。</param>
        /// <param name="errorCode">底层错误码（0 表示无错误）。</param>
        /// <param name="durationMilliseconds">耗时毫秒数。</param>
        /// <param name="message">结果详细说明。</param>
        public ReconnectOutcome(
            ReconnectStatus status,
            string connectedSsid,
            string usedProfile,
            int errorCode,
            long durationMilliseconds,
            string message)
        {
            m_status = status;
            m_connectedSsid = connectedSsid ?? string.Empty;
            m_usedProfile = usedProfile ?? string.Empty;
            m_errorCode = errorCode;
            m_durationMilliseconds = durationMilliseconds;
            m_message = message ?? string.Empty;
        }

        /// <summary>获取重连状态结果。</summary>
        public ReconnectStatus Status
        {
            get
            {
                return m_status;
            }
        }

        /// <summary>获取是否成功恢复并稳定。</summary>
        public bool IsSucceeded
        {
            get
            {
                return m_status == ReconnectStatus.Succeeded;
            }
        }

        /// <summary>获取已连接到的 SSID。</summary>
        public string ConnectedSsid
        {
            get
            {
                return m_connectedSsid;
            }
        }

        /// <summary>获取实际使用的配置文件名。</summary>
        public string UsedProfile
        {
            get
            {
                return m_usedProfile;
            }
        }

        /// <summary>获取底层错误码。</summary>
        public int ErrorCode
        {
            get
            {
                return m_errorCode;
            }
        }

        /// <summary>获取本次重连流程耗时（毫秒）。</summary>
        public long DurationMilliseconds
        {
            get
            {
                return m_durationMilliseconds;
            }
        }

        /// <summary>获取结果摘要描述。</summary>
        public string Message
        {
            get
            {
                return m_message;
            }
        }
    }
}
