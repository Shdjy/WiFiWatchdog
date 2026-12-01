namespace wifiwatchdog.logging
{
    /// <summary>
    /// 守护程序标准事件类型，用于规范日志检索与审计追踪。
    /// </summary>
    public enum WatchdogEventType
    {
        /// <summary>程序启动。</summary>
        AppStart = 0,

        /// <summary>程序退出。</summary>
        AppExit = 1,

        /// <summary>配置加载与校验。</summary>
        ConfigLoad = 2,

        /// <summary>无线状态变化。</summary>
        StateChange = 3,

        /// <summary>Wi-Fi 连接断开。</summary>
        WifiDisconnected = 4,

        /// <summary>开始自动重连。</summary>
        ReconnectStart = 5,

        /// <summary>重连尝试失败。</summary>
        ReconnectFailed = 6,

        /// <summary>重连恢复成功。</summary>
        ReconnectSuccess = 7,

        /// <summary>网络连通性异常（IP、网关或外网）。</summary>
        NetworkAnomaly = 8,

        /// <summary>系统或无线网卡接口异常。</summary>
        SystemAnomaly = 9,

        /// <summary>系统电源或会话状态变化（如唤醒、锁屏）。</summary>
        PowerEvent = 10,

        /// <summary>常规监控运行信息。</summary>
        MonitorInfo = 11
    }
}
