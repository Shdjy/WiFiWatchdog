using System;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;
using wifiwatchdog.common;
using wifiwatchdog.logging;
using wifiwatchdog.monitoring;

namespace wifiwatchdog.hosting
{
    /// <summary>
    /// Windows Service 模式宿主机，支持系统开机后台驻留、电源恢复事件及会话锁屏事件转发。
    /// </summary>
    public sealed class WindowsServiceHost : ServiceBase
    {
        /// <summary>Windows 服务注册名称。</summary>
        public const string kDefaultServiceName = "WiFiWatchdogService";

        private const string kModuleName = "WindowsServiceHost";

        private readonly WifiMonitorService m_monitorService;
        private readonly ISystemPowerNotifier m_powerNotifier;
        private readonly IWatchdogLogger m_logger;
        private readonly ISystemClock m_clock;
        private readonly Action m_releaseResourcesCallback;

        private CancellationTokenSource m_cts;
        private Task m_runTask;

        /// <summary>
        /// 初始化 <see cref="WindowsServiceHost"/> 实例。
        /// </summary>
        /// <param name="monitorService">核心监控服务。</param>
        /// <param name="powerNotifier">电源事件通知器。</param>
        /// <param name="logger">日志记录器。</param>
        /// <param name="clock">系统时钟。</param>
        /// <param name="releaseResourcesCallback">服务停止后释放核心组件的回调。</param>
        public WindowsServiceHost(
            WifiMonitorService monitorService,
            ISystemPowerNotifier powerNotifier,
            IWatchdogLogger logger,
            ISystemClock clock,
            Action releaseResourcesCallback)
        {
            m_monitorService = monitorService ?? throw new ArgumentNullException(nameof(monitorService));
            m_powerNotifier = powerNotifier;
            m_logger = logger ?? throw new ArgumentNullException(nameof(logger));
            m_clock = clock ?? new SystemClock();
            m_releaseResourcesCallback = releaseResourcesCallback;

            ServiceName = kDefaultServiceName;
            CanStop = true;
            CanShutdown = true;
            CanHandlePowerEvent = true;
            CanHandleSessionChangeEvent = true;
            AutoLog = false;
        }

        /// <summary>
        /// 服务启动入口，在后台线程启动 Wi-Fi 监控循环。
        /// </summary>
        /// <param name="args">服务启动参数。</param>
        protected override void OnStart(string[] args)
        {
            m_cts = new CancellationTokenSource();
            m_runTask = Task.Run(() => RunMonitorLoopSafelyAsync(m_cts.Token));
        }

        /// <summary>
        /// 服务停止处理，通知监控循环退出并刷盘日志。
        /// </summary>
        protected override void OnStop()
        {
            StopServiceSafely("收到 Windows SCM 服务停止请求 (OnStop)");
        }

        /// <summary>
        /// 系统关机处理，尽快释放资源并记录退出日志。
        /// </summary>
        protected override void OnShutdown()
        {
            StopServiceSafely("收到系统关机通知 (OnShutdown)");
        }

        /// <summary>
        /// 接收 Windows 服务电源状态广播事件，在系统唤醒后触发即时重检。
        /// </summary>
        /// <param name="powerStatus">电源广播状态。</param>
        /// <returns>是否成功处理电源事件。</returns>
        protected override bool OnPowerEvent(PowerBroadcastStatus powerStatus)
        {
            if (m_powerNotifier != null)
            {
                switch (powerStatus)
                {
                    case PowerBroadcastStatus.Suspend:
                    case PowerBroadcastStatus.QuerySuspend:
                        m_powerNotifier.PublishExternalEvent(
                            SystemPowerEventKind.Suspending,
                            "ServiceBase.OnPowerEvent: " + powerStatus);
                        break;

                    case PowerBroadcastStatus.ResumeAutomatic:
                    case PowerBroadcastStatus.ResumeSuspend:
                    case PowerBroadcastStatus.ResumeCritical:
                        m_powerNotifier.PublishExternalEvent(
                            SystemPowerEventKind.Resumed,
                            "ServiceBase.OnPowerEvent: " + powerStatus);
                        break;
                }
            }

            return true;
        }

        /// <summary>
        /// 接收系统用户会话锁屏与解锁通知，便于完整记录锁屏期间监控轨迹。
        /// </summary>
        /// <param name="changeDescription">会话变更详情。</param>
        protected override void OnSessionChange(SessionChangeDescription changeDescription)
        {
            if (m_powerNotifier == null)
            {
                return;
            }

            if (changeDescription.Reason == SessionChangeReason.SessionLock)
            {
                m_powerNotifier.PublishExternalEvent(
                    SystemPowerEventKind.SessionLocked,
                    "ServiceBase.OnSessionChange: 用户锁屏 (SessionId=" + changeDescription.SessionId + ")");
            }
            else if (changeDescription.Reason == SessionChangeReason.SessionUnlock)
            {
                m_powerNotifier.PublishExternalEvent(
                    SystemPowerEventKind.SessionUnlocked,
                    "ServiceBase.OnSessionChange: 用户解锁 (SessionId=" + changeDescription.SessionId + ")");
            }
        }

        private async Task RunMonitorLoopSafelyAsync(CancellationToken token)
        {
            try
            {
                await m_monitorService.RunAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                m_logger.Critical(kModuleName, WatchdogEventType.AppExit, "Windows Service 监控线程异常退出。", ex);
            }
        }

        private void StopServiceSafely(string reason)
        {
            try
            {
                if (m_cts != null && !m_cts.IsCancellationRequested)
                {
                    m_cts.Cancel();
                }

                if (m_runTask != null)
                {
                    m_runTask.Wait(5000);
                }

                m_logger.Info(
                    kModuleName,
                    WatchdogEventType.AppExit,
                    "服务即将退出（模式=WindowsService，时间=" + m_clock.NowLocal.ToString("yyyy-MM-dd HH:mm:ss.fff") + "），原因=" + reason);
                m_logger.Flush(2000);
            }
            catch (Exception)
            {
            }
            finally
            {
                if (m_cts != null)
                {
                    m_cts.Dispose();
                    m_cts = null;
                }

                if (m_releaseResourcesCallback != null)
                {
                    m_releaseResourcesCallback();
                }
            }
        }
    }
}
