using System;

namespace wifiwatchdog.monitoring
{
    /// <summary>
    /// 系统电源及会话状态变更类型。
    /// </summary>
    public enum SystemPowerEventKind
    {
        /// <summary>系统即将进入睡眠或休眠。</summary>
        Suspending = 0,

        /// <summary>系统从睡眠或休眠恢复运行。</summary>
        Resumed = 1,

        /// <summary>用户锁屏（Session Lock）。</summary>
        SessionLocked = 2,

        /// <summary>用户解锁（Session Unlock）。</summary>
        SessionUnlocked = 3
    }

    /// <summary>
    /// 系统电源与会话通知事件参数。
    /// </summary>
    public sealed class SystemPowerEventArgs : EventArgs
    {
        private readonly SystemPowerEventKind m_eventKind;
        private readonly string m_detail;

        /// <summary>
        /// 初始化 <see cref="SystemPowerEventArgs"/> 实例。
        /// </summary>
        /// <param name="eventKind">事件类型。</param>
        /// <param name="detail">详细说明。</param>
        public SystemPowerEventArgs(SystemPowerEventKind eventKind, string detail)
        {
            m_eventKind = eventKind;
            m_detail = detail ?? string.Empty;
        }

        /// <summary>获取电源或会话事件类型。</summary>
        public SystemPowerEventKind EventKind
        {
            get
            {
                return m_eventKind;
            }
        }

        /// <summary>获取事件描述信息。</summary>
        public string Detail
        {
            get
            {
                return m_detail;
            }
        }
    }

    /// <summary>
    /// 系统电源与会话状态通知抽象接口，用于在睡眠唤醒后及时唤醒并复检网络。
    /// </summary>
    public interface ISystemPowerNotifier : IDisposable
    {
        /// <summary>
        /// 当系统发生睡眠、唤醒或锁屏解锁事件时触发。
        /// </summary>
        event EventHandler<SystemPowerEventArgs> PowerEventOccurred;

        /// <summary>
        /// 启动系统电源事件监听。
        /// </summary>
        void Start();

        /// <summary>
        /// 接收来自外部宿主机（如 Windows Service OnPowerEvent）转发的电源通知。
        /// </summary>
        /// <param name="eventKind">电源事件类型。</param>
        /// <param name="detail">事件说明。</param>
        void PublishExternalEvent(SystemPowerEventKind eventKind, string detail);
    }
}
