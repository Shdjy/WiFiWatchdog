namespace wifiwatchdog.logging
{
    /// <summary>
    /// 日志记录严重级别。
    /// </summary>
    public enum LogLevel
    {
        /// <summary>调试跟踪信息。</summary>
        Debug = 0,

        /// <summary>常规运行信息。</summary>
        Info = 1,

        /// <summary>需要注意的警告信息。</summary>
        Warning = 2,

        /// <summary>影响单次操作或异常状态的错误信息。</summary>
        Error = 3,

        /// <summary>需要人工关注的严重告警信息。</summary>
        Critical = 4
    }
}
