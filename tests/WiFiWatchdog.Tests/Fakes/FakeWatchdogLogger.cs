using System;
using System.Collections.Generic;
using wifiwatchdog.logging;

namespace wifiwatchdog.tests.fakes
{
    /// <summary>
    /// 记录在内存中的日志条目快照，用于单元测试断言日志内容、级别与事件分类。
    /// </summary>
    internal sealed class RecordedLogEntry
    {
        private LogLevel m_level;
        private string m_module;
        private WatchdogEventType m_eventType;
        private string m_message;
        private Exception m_exception;

        public LogLevel Level
        {
            get { return m_level; }
            set { m_level = value; }
        }

        public string Module
        {
            get { return m_module; }
            set { m_module = value; }
        }

        public WatchdogEventType EventType
        {
            get { return m_eventType; }
            set { m_eventType = value; }
        }

        public string Message
        {
            get { return m_message; }
            set { m_message = value; }
        }

        public Exception Exception
        {
            get { return m_exception; }
            set { m_exception = value; }
        }
    }

    /// <summary>
    /// 线程安全内存日志记录器替身。
    /// </summary>
    internal sealed class FakeWatchdogLogger : IWatchdogLogger
    {
        private readonly object m_lock = new object();
        private readonly List<RecordedLogEntry> m_entries = new List<RecordedLogEntry>();

        public IReadOnlyList<RecordedLogEntry> Entries
        {
            get
            {
                lock (m_lock)
                {
                    return m_entries.ToArray();
                }
            }
        }

        public void Log(
            LogLevel level,
            string module,
            WatchdogEventType eventType,
            string message,
            Exception exception = null)
        {
            lock (m_lock)
            {
                m_entries.Add(new RecordedLogEntry
                {
                    Level = level,
                    Module = module,
                    EventType = eventType,
                    Message = message,
                    Exception = exception
                });
            }
        }

        public void Info(string module, WatchdogEventType eventType, string message)
        {
            Log(LogLevel.Info, module, eventType, message, null);
        }

        public void Warning(string module, WatchdogEventType eventType, string message)
        {
            Log(LogLevel.Warning, module, eventType, message, null);
        }

        public void Error(string module, WatchdogEventType eventType, string message, Exception exception = null)
        {
            Log(LogLevel.Error, module, eventType, message, exception);
        }

        public void Critical(string module, WatchdogEventType eventType, string message, Exception exception = null)
        {
            Log(LogLevel.Critical, module, eventType, message, exception);
        }

        public void Flush(int timeoutMilliseconds = 2000)
        {
        }

        public void Dispose()
        {
        }
    }
}
