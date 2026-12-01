using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using wifiwatchdog.common;

namespace wifiwatchdog.logging
{
    /// <summary>
    /// 基于本地按日滚动文件的异步非阻塞日志记录器，支持毫秒级本地时间、过期清理与 IO 容错。
    /// </summary>
    public sealed class WatchdogLogger : IWatchdogLogger
    {
        private const string kLogFilePrefix = "WiFiWatchdog-";
        private const string kLogFileExtension = ".log";
        private const string kDatePattern = "yyyy-MM-dd";
        private const int kMaxQueueCapacity = 4096;

        private readonly string m_logDirectory;
        private readonly int m_retentionDays;
        private readonly bool m_writeToConsole;
        private readonly ISystemClock m_clock;
        private readonly BlockingCollection<LogQueueItem> m_queue;
        private readonly Thread m_writerThread;
        private readonly object m_disposeLock;

        private DateTime m_lastCleanupDate;
        private bool m_disposed;

        /// <summary>
        /// 内部日志队列项，支持普通文本行与同步刷新屏障。
        /// </summary>
        private sealed class LogQueueItem
        {
            private readonly DateTime m_localTimestamp;
            private readonly string m_formattedLine;
            private readonly ManualResetEventSlim m_flushSignal;

            public LogQueueItem(DateTime localTimestamp, string formattedLine, ManualResetEventSlim flushSignal)
            {
                m_localTimestamp = localTimestamp;
                m_formattedLine = formattedLine;
                m_flushSignal = flushSignal;
            }

            public DateTime LocalTimestamp
            {
                get
                {
                    return m_localTimestamp;
                }
            }

            public string FormattedLine
            {
                get
                {
                    return m_formattedLine;
                }
            }

            public ManualResetEventSlim FlushSignal
            {
                get
                {
                    return m_flushSignal;
                }
            }
        }

        /// <summary>
        /// 初始化 <see cref="WatchdogLogger"/> 实例并启动后台异步日志写入线程。
        /// </summary>
        /// <param name="logDirectory">日志文件存储目录。</param>
        /// <param name="retentionDays">历史日志保留天数（最小为 1 天）。</param>
        /// <param name="writeToConsole">是否同时将日志打印到控制台。</param>
        /// <param name="clock">系统时钟实例；为空时使用默认系统时钟。</param>
        public WatchdogLogger(
            string logDirectory,
            int retentionDays = 7,
            bool writeToConsole = false,
            ISystemClock clock = null)
        {
            m_logDirectory = string.IsNullOrWhiteSpace(logDirectory) ? "logs" : logDirectory;
            m_retentionDays = retentionDays < 1 ? 1 : retentionDays;
            m_writeToConsole = writeToConsole;
            m_clock = clock ?? new SystemClock();
            m_queue = new BlockingCollection<LogQueueItem>(kMaxQueueCapacity);
            m_disposeLock = new object();
            m_lastCleanupDate = DateTime.MinValue;

            TryEnsureDirectoryExists();

            m_writerThread = new Thread(ProcessQueueLoop)
            {
                IsBackground = true,
                Name = "WiFiWatchdog-LogWriter"
            };
            m_writerThread.Start();
        }

        /// <summary>
        /// 记录指定级别与事件类型的日志。日志队列已满或写入异常时不会向主流程抛异常。
        /// </summary>
        /// <param name="level">日志严重级别。</param>
        /// <param name="module">所属模块名称。</param>
        /// <param name="eventType">事件类型。</param>
        /// <param name="message">日志内容。</param>
        /// <param name="exception">可选的异常对象。</param>
        public void Log(
            LogLevel level,
            string module,
            WatchdogEventType eventType,
            string message,
            Exception exception = null)
        {
            if (m_disposed)
            {
                return;
            }

            DateTime now = m_clock.NowLocal;
            string formattedLine = FormatLogLine(now, level, module, eventType, message, exception);

            if (m_writeToConsole)
            {
                WriteLineToConsoleSafely(level, formattedLine);
            }

            try
            {
                // 使用 TryAdd 保证日志队列溢出时不阻塞监控主线程。
                m_queue.TryAdd(new LogQueueItem(now, formattedLine, null));
            }
            catch (ObjectDisposedException)
            {
                // 退出销毁阶段忽略入队。
            }
            catch (InvalidOperationException)
            {
                // CompleteAdding 后忽略入队。
            }
        }

        /// <summary>
        /// 记录常规信息日志。
        /// </summary>
        /// <param name="module">所属模块名称。</param>
        /// <param name="eventType">事件类型。</param>
        /// <param name="message">日志文本。</param>
        public void Info(string module, WatchdogEventType eventType, string message)
        {
            Log(LogLevel.Info, module, eventType, message, null);
        }

        /// <summary>
        /// 记录警告信息日志。
        /// </summary>
        /// <param name="module">所属模块名称。</param>
        /// <param name="eventType">事件类型。</param>
        /// <param name="message">日志文本。</param>
        public void Warning(string module, WatchdogEventType eventType, string message)
        {
            Log(LogLevel.Warning, module, eventType, message, null);
        }

        /// <summary>
        /// 记录错误信息日志。
        /// </summary>
        /// <param name="module">所属模块名称。</param>
        /// <param name="eventType">事件类型。</param>
        /// <param name="message">日志文本。</param>
        /// <param name="exception">可选的关联异常。</param>
        public void Error(string module, WatchdogEventType eventType, string message, Exception exception = null)
        {
            Log(LogLevel.Error, module, eventType, message, exception);
        }

        /// <summary>
        /// 记录严重告警日志。
        /// </summary>
        /// <param name="module">所属模块名称。</param>
        /// <param name="eventType">事件类型。</param>
        /// <param name="message">日志文本。</param>
        /// <param name="exception">可选的关联异常。</param>
        public void Critical(string module, WatchdogEventType eventType, string message, Exception exception = null)
        {
            Log(LogLevel.Critical, module, eventType, message, exception);
        }

        /// <summary>
        /// 阻塞等待当前队列中的历史日志写入磁盘。
        /// </summary>
        /// <param name="timeoutMilliseconds">最大等待毫秒数。</param>
        public void Flush(int timeoutMilliseconds = 2000)
        {
            if (m_disposed)
            {
                return;
            }

            using (ManualResetEventSlim flushSignal = new ManualResetEventSlim(false))
            {
                try
                {
                    LogQueueItem barrier = new LogQueueItem(m_clock.NowLocal, null, flushSignal);
                    if (m_queue.TryAdd(barrier, Math.Min(500, Math.Max(50, timeoutMilliseconds))))
                    {
                        flushSignal.Wait(Math.Max(100, timeoutMilliseconds));
                    }
                }
                catch (Exception)
                {
                    // 日志刷新超时或正在销毁时不抛出异常影响主程序退出。
                }
            }
        }

        /// <summary>
        /// 按配置保留天数主动清理历史过期日志文件。
        /// </summary>
        /// <returns>成功清理的过期文件数量。</returns>
        public int CleanupExpiredLogs()
        {
            int deletedCount = 0;

            try
            {
                if (!Directory.Exists(m_logDirectory))
                {
                    return 0;
                }

                DateTime cutoffDate = m_clock.NowLocal.Date.AddDays(-(m_retentionDays - 1));
                string searchPattern = kLogFilePrefix + "*" + kLogFileExtension;
                string[] files = Directory.GetFiles(m_logDirectory, searchPattern, SearchOption.TopDirectoryOnly);

                foreach (string filePath in files)
                {
                    try
                    {
                        string fileName = Path.GetFileNameWithoutExtension(filePath);
                        if (TryParseDateFromLogFileName(fileName, out DateTime fileDate))
                        {
                            if (fileDate.Date < cutoffDate)
                            {
                                File.Delete(filePath);
                                deletedCount++;
                            }
                        }
                        else
                        {
                            DateTime lastWriteLocal = File.GetLastWriteTime(filePath).Date;
                            if (lastWriteLocal < cutoffDate)
                            {
                                File.Delete(filePath);
                                deletedCount++;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine("删除过期日志文件失败: " + filePath + " - " + ex.Message);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("遍历日志目录清理过期文件失败: " + ex.Message);
            }

            return deletedCount;
        }

        /// <summary>
        /// 停止后台写入线程并尽可能将缓冲区日志落盘。
        /// </summary>
        public void Dispose()
        {
            lock (m_disposeLock)
            {
                if (m_disposed)
                {
                    return;
                }

                m_disposed = true;
                try
                {
                    m_queue.CompleteAdding();
                }
                catch (ObjectDisposedException)
                {
                }
            }

            try
            {
                if (m_writerThread.IsAlive)
                {
                    m_writerThread.Join(3000);
                }
            }
            catch (Exception)
            {
            }
            finally
            {
                m_queue.Dispose();
            }
        }

        /// <summary>
        /// 根据本地日期构造对应的日志文件路径。
        /// </summary>
        /// <param name="localDate">本地日期。</param>
        /// <returns>完整日志文件路径。</returns>
        public string BuildLogFilePath(DateTime localDate)
        {
            string fileName = kLogFilePrefix + localDate.ToString(kDatePattern, CultureInfo.InvariantCulture) + kLogFileExtension;
            return Path.Combine(m_logDirectory, fileName);
        }

        private void ProcessQueueLoop()
        {
            StreamWriter activeWriter = null;
            DateTime activeDate = DateTime.MinValue;

            try
            {
                foreach (LogQueueItem item in m_queue.GetConsumingEnumerable())
                {
                    if (item.FlushSignal != null)
                    {
                        FlushWriterSafely(activeWriter);
                        item.FlushSignal.Set();
                        continue;
                    }

                    DateTime itemDate = item.LocalTimestamp.Date;
                    if (activeWriter == null || itemDate != activeDate)
                    {
                        CloseWriterSafely(activeWriter);
                        activeWriter = OpenLogWriterSafely(itemDate);
                        activeDate = itemDate;

                        if (m_lastCleanupDate != itemDate)
                        {
                            m_lastCleanupDate = itemDate;
                            CleanupExpiredLogs();
                        }
                    }

                    if (activeWriter != null && !string.IsNullOrEmpty(item.FormattedLine))
                    {
                        try
                        {
                            activeWriter.WriteLine(item.FormattedLine);

                            // 当队列暂时空闲时立即刷盘，兼顾高吞吐与故障可追溯性。
                            if (m_queue.Count == 0)
                            {
                                activeWriter.Flush();
                            }
                        }
                        catch (Exception ex)
                        {
                            Debug.WriteLine("写入日志行失败: " + ex.Message);
                            CloseWriterSafely(activeWriter);
                            activeWriter = null;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("后台日志写入循环发生未预期异常: " + ex.Message);
            }
            finally
            {
                FlushWriterSafely(activeWriter);
                CloseWriterSafely(activeWriter);
            }
        }

        private StreamWriter OpenLogWriterSafely(DateTime localDate)
        {
            try
            {
                TryEnsureDirectoryExists();
                string filePath = BuildLogFilePath(localDate);
                FileStream fileStream = new FileStream(filePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                return new StreamWriter(fileStream, new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Debug.WriteLine("打开日志文件失败: " + ex.Message);
                return null;
            }
        }

        private void TryEnsureDirectoryExists()
        {
            try
            {
                if (!Directory.Exists(m_logDirectory))
                {
                    Directory.CreateDirectory(m_logDirectory);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("创建日志目录失败: " + ex.Message);
            }
        }

        private static bool TryParseDateFromLogFileName(string fileNameWithoutExtension, out DateTime parsedDate)
        {
            parsedDate = DateTime.MinValue;
            if (string.IsNullOrEmpty(fileNameWithoutExtension) ||
                !fileNameWithoutExtension.StartsWith(kLogFilePrefix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string datePart = fileNameWithoutExtension.Substring(kLogFilePrefix.Length);
            return DateTime.TryParseExact(
                datePart,
                kDatePattern,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out parsedDate);
        }

        private static string FormatLogLine(
            DateTime localTime,
            LogLevel level,
            string module,
            WatchdogEventType eventType,
            string message,
            Exception exception)
        {
            string timestamp = localTime.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
            string safeModule = string.IsNullOrWhiteSpace(module) ? "General" : module.Trim();
            string safeMessage = message ?? string.Empty;

            StringBuilder sb = new StringBuilder();
            sb.Append('[').Append(timestamp).Append("] ");
            sb.Append('[').Append(level.ToString().ToUpperInvariant()).Append("] ");
            sb.Append('[').Append(safeModule).Append("] ");
            sb.Append('[').Append(eventType.ToString()).Append("] ");
            sb.Append(safeMessage);

            if (exception != null)
            {
                sb.Append(" | Exception: ").Append(exception.GetType().Name).Append(": ").Append(exception.Message);
            }

            return sb.ToString();
        }

        private static void FlushWriterSafely(StreamWriter writer)
        {
            if (writer == null)
            {
                return;
            }

            try
            {
                writer.Flush();
            }
            catch (Exception)
            {
            }
        }

        private static void CloseWriterSafely(StreamWriter writer)
        {
            if (writer == null)
            {
                return;
            }

            try
            {
                writer.Flush();
                writer.Dispose();
            }
            catch (Exception)
            {
            }
        }

        private static void WriteLineToConsoleSafely(LogLevel level, string line)
        {
            try
            {
                if (level == LogLevel.Error || level == LogLevel.Critical)
                {
                    Console.Error.WriteLine(line);
                }
                else
                {
                    Console.WriteLine(line);
                }
            }
            catch (Exception)
            {
                // 无控制台句柄（如后台服务或重定向断开）时安全忽略。
            }
        }
    }
}
