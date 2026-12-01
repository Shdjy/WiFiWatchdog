namespace wifiwatchdog.monitoring
{
    /// <summary>
    /// 后台监控服务主状态机状态枚举。
    /// </summary>
    public enum MonitorState
    {
        /// <summary>尚未启动或已停止。</summary>
        Stopped = 0,

        /// <summary>正常监控周期巡检中。</summary>
        Monitoring = 1,

        /// <summary>检测到断开，正在进行二次确认以排除抖动。</summary>
        ConfirmingDisconnect = 2,

        /// <summary>正在执行自动重连或退避重试等待。</summary>
        Reconnecting = 3,

        /// <summary>检测到无线网卡禁用或接口不可用等系统异常，处于异常延迟复查状态。</summary>
        AdapterFaulted = 4
    }
}
