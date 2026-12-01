using System;

namespace wifiwatchdog.logging
{
    /// <summary>
    /// 守护程序统一日志记录接口。
    /// </summary>
    public interface IWatchdogLogger : IDisposable
    {
        /// <summary>
        /// 记录指定级别和事件类型的日志消息。
        /// </summary>
        /// <param name="level">日志严重级别。</param>
        /// <param name="module">所属功能模块名称。</param>
        /// <param name="eventType">事件分类。</param>
        /// <param name="message">日志内容描述（禁止包含 Wi-Fi 密码等敏感信息）。</param>
        /// <param name="exception">可选的关联异常对象。</param>
        void Log(
            LogLevel level,
            string module,
            WatchdogEventType eventType,
            string message,
            Exception exception = null);

        /// <summary>
        /// 记录常规信息日志。
        /// </summary>
        /// <param name="module">所属模块名称。</param>
        /// <param name="eventType">事件分类。</param>
        /// <param name="message">日志文本。</param>
        void Info(string module, WatchdogEventType eventType, string message);

        /// <summary>
        /// 记录警告信息日志。
        /// </summary>
        /// <param name="module">所属模块名称。</param>
        /// <param name="eventType">事件分类。</param>
        /// <param name="message">日志文本。</param>
        void Warning(string module, WatchdogEventType eventType, string message);

        /// <summary>
        /// 记录错误日志。
        /// </summary>
        /// <param name="module">所属模块名称。</param>
        /// <param name="eventType">事件分类。</param>
        /// <param name="message">日志文本。</param>
        /// <param name="exception">可选异常信息。</param>
        void Error(string module, WatchdogEventType eventType, string message, Exception exception = null);

        /// <summary>
        /// 记录严重告警日志。
        /// </summary>
        /// <param name="module">所属模块名称。</param>
        /// <param name="eventType">事件分类。</param>
        /// <param name="message">日志文本。</param>
        /// <param name="exception">可选异常信息。</param>
        void Critical(string module, WatchdogEventType eventType, string message, Exception exception = null);

        /// <summary>
        /// 尝试刷新日志缓冲区，等待后台写入线程在指定时间内落盘。
        /// </summary>
        /// <param name="timeoutMilliseconds">最大等待超时时间（毫秒）。</param>
        void Flush(int timeoutMilliseconds = 2000);
    }
}
