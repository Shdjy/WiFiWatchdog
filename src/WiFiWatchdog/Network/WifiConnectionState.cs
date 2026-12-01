namespace wifiwatchdog.network
{
    /// <summary>
    /// 无线网卡及 Wi-Fi 连接运行状态枚举，与需求文档 4.2 节定义一致。
    /// </summary>
    public enum WifiConnectionState
    {
        /// <summary>无线网卡已连接到 Wi-Fi。</summary>
        Connected = 0,

        /// <summary>无线网卡可用但未连接到任何 Wi-Fi。</summary>
        Disconnected = 1,

        /// <summary>无线网卡被系统禁用或无线电开关已关闭。</summary>
        AdapterDisabled = 2,

        /// <summary>网卡不存在、驱动异常、WLAN AutoConfig 服务未运行或接口无法访问。</summary>
        AdapterUnavailable = 3,

        /// <summary>系统接口未能返回有效状态。</summary>
        Unknown = 4
    }
}
