using System;
using System.Threading;
using System.Threading.Tasks;
using wifiwatchdog.common;
using wifiwatchdog.logging;
using wifiwatchdog.monitoring;

namespace wifiwatchdog.hosting
{
    /// <summary>
    /// 控制台及任务计划程序模式宿主机，支持后台无界面常驻与优雅信号退出。
    /// </summary>
    public sealed class ConsoleHost
    {
        private const string kModuleName = "ConsoleHost";

        private readonly WifiMonitorService m_monitorService;
        private readonly IWatchdogLogger m_logger;
        private readonly ISystemClock m_clock;
        private readonly bool m_quietConsole;

        /// <summary>
        /// 初始化 <see cref="ConsoleHost"/> 实例。
        /// </summary>
        /// <param name="monitorService">核心监控服务。</param>
        /// <param name="logger">日志记录器。</param>
        /// <param name="clock">系统时钟。</param>
        /// <param name="quietConsole">是否安静模式（无多余控制台横幅）。</param>
        public ConsoleHost(
            WifiMonitorService monitorService,
            IWatchdogLogger logger,
            ISystemClock clock,
            bool quietConsole = false)
        {
            m_monitorService = monitorService ?? throw new ArgumentNullException(nameof(monitorService));
            m_logger = logger ?? throw new ArgumentNullException(nameof(logger));
            m_clock = clock ?? new SystemClock();
            m_quietConsole = quietConsole;
        }

        /// <summary>
        /// 以异步阻塞方式运行控制台监控宿主机，直到收到 Ctrl+C 或进程退出事件。
        /// </summary>
        /// <returns>进程退出码（0 表示正常退出）。</returns>
        public async Task<int> RunAsync()
        {
            using (CancellationTokenSource cts = new CancellationTokenSource())
            {
                string exitReason = "监控循环自然结束";
                object reasonLock = new object();
                ManualResetEventSlim exitCompletedSignal = new ManualResetEventSlim(false);

                ConsoleCancelEventHandler cancelHandler = (sender, eventArgs) =>
                {
                    eventArgs.Cancel = true;
                    lock (reasonLock)
                    {
                        exitReason = "收到控制台中断信号 (Ctrl+C / Break)";
                    }

                    if (!cts.IsCancellationRequested)
                    {
                        cts.Cancel();
                    }
                };

                EventHandler processExitHandler = (sender, eventArgs) =>
                {
                    lock (reasonLock)
                    {
                        exitReason = "收到进程关闭通知 (ProcessExit)";
                    }

                    if (!cts.IsCancellationRequested)
                    {
                        cts.Cancel();
                    }

                    // 给予后台主循环短暂收尾时间，确保日志刷盘。
                    exitCompletedSignal.Wait(1500);
                };

                Console.CancelKeyPress += cancelHandler;
                AppDomain.CurrentDomain.ProcessExit += processExitHandler;

                if (!m_quietConsole)
                {
                    try
                    {
                        Console.WriteLine("WiFiWatchdog 正在后台/控制台模式运行中，按 Ctrl+C 安全停止...");
                    }
                    catch (Exception)
                    {
                    }
                }

                try
                {
                    await m_monitorService.RunAsync(cts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // 正常取消退出。
                }
                catch (Exception ex)
                {
                    lock (reasonLock)
                    {
                        exitReason = "监控宿主机发生未捕获异常: " + ex.Message;
                    }

                    m_logger.Critical(kModuleName, WatchdogEventType.AppExit, exitReason, ex);
                    return 1;
                }
                finally
                {
                    Console.CancelKeyPress -= cancelHandler;
                    AppDomain.CurrentDomain.ProcessExit -= processExitHandler;

                    string finalReason;
                    lock (reasonLock)
                    {
                        finalReason = exitReason;
                    }

                    m_logger.Info(
                        kModuleName,
                        WatchdogEventType.AppExit,
                        "程序即将退出（模式=Console，时间=" + m_clock.NowLocal.ToString("yyyy-MM-dd HH:mm:ss.fff") + "），原因=" + finalReason);
                    m_logger.Flush(2000);
                    exitCompletedSignal.Set();
                    exitCompletedSignal.Dispose();
                }

                return 0;
            }
        }
    }
}
