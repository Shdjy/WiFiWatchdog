using System;
using System.Threading;
using System.Threading.Tasks;
using wifiwatchdog.common;
using wifiwatchdog.configuration;
using wifiwatchdog.logging;
using wifiwatchdog.network;
using wifiwatchdog.recovery;

namespace wifiwatchdog.monitoring
{
    /// <summary>
    /// WiFiWatchdog 核心监控协调服务：整合 WLAN 状态事件监听、定时巡检、断线二次确认、
    /// 自动重连退避调度、L1-L4 连通性分层监测及睡眠唤醒复检。
    /// </summary>
    public sealed class WifiMonitorService : IDisposable
    {
        private const string kModuleName = "WifiMonitorService";
        private const int kWakeDelayFloorMs = 200;
        private const long kSleepDriftThresholdMs = 15000;
        private const long kIpRenewCooldownMs = 60000;

        private readonly WatchdogConfig m_config;
        private readonly IWifiManager m_wifiManager;
        private readonly INetworkConnectivityChecker m_connectivityChecker;
        private readonly IWifiReconnectManager m_reconnectManager;
        private readonly ISystemPowerNotifier m_powerNotifier;
        private readonly IWatchdogLogger m_logger;
        private readonly ISystemClock m_clock;

        private readonly object m_wakeLock;
        private CancellationTokenSource m_wakeCts;
        private volatile bool m_wakeRequested;

        private MonitorState m_monitorState;
        private WifiConnectionState? m_lastWifiState;
        private string m_lastSsid;
        private ConnectivityHealthStatus? m_lastHealthStatus;
        private int m_consecutiveReconnectFailures;
        private bool m_hasLoggedAlertThreshold;
        private long m_lastGatewayCheckTickMs;
        private long m_lastExternalCheckTickMs;
        private long m_lastIpRenewTickMs;
        private DateTime m_lastLoopUtc;
        private long m_lastLoopElapsedMs;
        private bool m_disposed;

        /// <summary>
        /// 初始化 <see cref="WifiMonitorService"/> 实例。
        /// </summary>
        /// <param name="config">经校验后的守护程序配置。</param>
        /// <param name="wifiManager">无线网卡管理器。</param>
        /// <param name="connectivityChecker">网络连通性检测器。</param>
        /// <param name="reconnectManager">自动重连管理器。</param>
        /// <param name="powerNotifier">电源及会话状态通知器。</param>
        /// <param name="logger">日志记录器。</param>
        /// <param name="clock">系统时钟与延迟接口。</param>
        public WifiMonitorService(
            WatchdogConfig config,
            IWifiManager wifiManager,
            INetworkConnectivityChecker connectivityChecker,
            IWifiReconnectManager reconnectManager,
            ISystemPowerNotifier powerNotifier,
            IWatchdogLogger logger,
            ISystemClock clock = null)
        {
            m_config = config ?? throw new ArgumentNullException(nameof(config));
            m_wifiManager = wifiManager ?? throw new ArgumentNullException(nameof(wifiManager));
            m_connectivityChecker = connectivityChecker ?? throw new ArgumentNullException(nameof(connectivityChecker));
            m_reconnectManager = reconnectManager ?? throw new ArgumentNullException(nameof(reconnectManager));
            m_powerNotifier = powerNotifier;
            m_logger = logger ?? throw new ArgumentNullException(nameof(logger));
            m_clock = clock ?? new SystemClock();

            m_wakeLock = new object();
            m_monitorState = MonitorState.Stopped;
            m_lastSsid = string.Empty;
            m_lastGatewayCheckTickMs = long.MinValue;
            m_lastExternalCheckTickMs = long.MinValue;
            m_lastIpRenewTickMs = long.MinValue;

            m_wifiManager.WifiStateChanged += OnWifiStateChanged;
            if (m_powerNotifier != null)
            {
                m_powerNotifier.PowerEventOccurred += OnPowerEventOccurred;
            }
        }

        /// <summary>获取当前监控状态机状态。</summary>
        public MonitorState CurrentState
        {
            get
            {
                return m_monitorState;
            }
        }

        /// <summary>获取最近一次观察到的无线连接状态。</summary>
        public WifiConnectionState? LastWifiState
        {
            get
            {
                return m_lastWifiState;
            }
        }

        /// <summary>获取最近一次观察到的网络健康状态。</summary>
        public ConnectivityHealthStatus? LastHealthStatus
        {
            get
            {
                return m_lastHealthStatus;
            }
        }

        /// <summary>获取当前连续重连失败次数。</summary>
        public int ConsecutiveReconnectFailures
        {
            get
            {
                return m_consecutiveReconnectFailures;
            }
        }

        /// <summary>
        /// 启动持续监控主循环，直至收到取消信号退出。
        /// 单次循环异常会被完整捕获并记录，不会导致守护进程退出。
        /// </summary>
        /// <param name="cancellationToken">退出取消令牌。</param>
        /// <returns>异步运行任务。</returns>
        public async Task RunAsync(CancellationToken cancellationToken)
        {
            if (m_disposed)
            {
                throw new ObjectDisposedException(nameof(WifiMonitorService));
            }

            m_monitorState = MonitorState.Monitoring;
            m_lastLoopUtc = m_clock.UtcNow;
            m_lastLoopElapsedMs = m_clock.GetElapsedMilliseconds();

            if (m_powerNotifier != null)
            {
                m_powerNotifier.Start();
            }

            m_logger.Info(
                kModuleName,
                WatchdogEventType.MonitorInfo,
                "监控主循环已启动，检查周期=" + m_config.CheckIntervalSeconds + "s，目标接口=" +
                (string.IsNullOrWhiteSpace(m_config.InterfaceName) ? "<自动>" : m_config.InterfaceName) +
                "，目标 SSID=" + (string.IsNullOrWhiteSpace(m_config.TargetSSID) ? "<未指定>" : m_config.TargetSSID) +
                "，自动重连=" + m_config.AutoConnectEnabled + "。");

            try
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    int nextWaitSeconds = m_config.CheckIntervalSeconds;

                    try
                    {
                        DetectAndLogSleepDrift();
                        nextWaitSeconds = await RunSingleCycleAsync(cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        m_logger.Error(
                            kModuleName,
                            WatchdogEventType.SystemAnomaly,
                            "单次监控周期发生未预期异常，系统将在下一周期自动恢复巡检。",
                            ex);
                        nextWaitSeconds = m_config.CheckIntervalSeconds;
                    }

                    m_lastLoopUtc = m_clock.UtcNow;
                    m_lastLoopElapsedMs = m_clock.GetElapsedMilliseconds();

                    await WaitForNextCycleOrWakeupAsync(nextWaitSeconds * 1000, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                // 正常取消退出。
            }
            finally
            {
                m_monitorState = MonitorState.Stopped;
            }
        }

        /// <summary>
        /// 执行单轮完整监控判断与必要的恢复操作，并返回建议的下一轮等待秒数。
        /// 该方法对单元测试开放，以支持确定性的无睡死状态机验证。
        /// </summary>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>建议下一次巡检等待秒数。</returns>
        public async Task<int> RunSingleCycleAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            WifiSnapshot snapshot = m_wifiManager.GetStatus(m_config.InterfaceName);
            if (snapshot == null)
            {
                snapshot = new WifiSnapshot
                {
                    State = WifiConnectionState.Unknown,
                    StatusReason = "无线管理器返回空状态快照。"
                };
            }

            RecordStateTransitionIfChanged(snapshot);

            switch (snapshot.State)
            {
                case WifiConnectionState.Connected:
                    return await HandleConnectedStateAsync(snapshot, cancellationToken).ConfigureAwait(false);

                case WifiConnectionState.Disconnected:
                    return await HandleDisconnectedStateAsync(snapshot, cancellationToken).ConfigureAwait(false);

                case WifiConnectionState.AdapterDisabled:
                    return await HandleAdapterDisabledAsync(snapshot, cancellationToken).ConfigureAwait(false);

                case WifiConnectionState.AdapterUnavailable:
                    return HandleAdapterUnavailable(snapshot);

                case WifiConnectionState.Unknown:
                default:
                    m_monitorState = MonitorState.AdapterFaulted;
                    m_logger.Warning(
                        kModuleName,
                        WatchdogEventType.SystemAnomaly,
                        "无线接口状态未知，将在 " + m_config.CheckIntervalSeconds + " 秒后复查: " + snapshot.StatusReason);
                    return m_config.CheckIntervalSeconds;
            }
        }

        /// <summary>
        /// 主动触发监控线程提前醒来执行一次状态检查（如唤醒恢复或外部触发）。
        /// </summary>
        public void RequestImmediateCheck()
        {
            lock (m_wakeLock)
            {
                m_wakeRequested = true;
                if (m_wakeCts != null && !m_wakeCts.IsCancellationRequested)
                {
                    try
                    {
                        m_wakeCts.Cancel();
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                }
            }
        }

        /// <summary>
        /// 取消事件订阅并清理内部同步资源。
        /// </summary>
        public void Dispose()
        {
            if (m_disposed)
            {
                return;
            }

            m_disposed = true;
            m_wifiManager.WifiStateChanged -= OnWifiStateChanged;
            if (m_powerNotifier != null)
            {
                m_powerNotifier.PowerEventOccurred -= OnPowerEventOccurred;
            }

            lock (m_wakeLock)
            {
                if (m_wakeCts != null)
                {
                    m_wakeCts.Dispose();
                    m_wakeCts = null;
                }
            }
        }

        private async Task<int> HandleConnectedStateAsync(WifiSnapshot snapshot, CancellationToken cancellationToken)
        {
            // 若配置了指定 TargetSSID 且当前连了其他 Wi-Fi：根据策略决定是否切换。
            bool hasTargetSsid = !string.IsNullOrWhiteSpace(m_config.TargetSSID);
            bool connectedToDifferentSsid = hasTargetSsid &&
                !string.Equals(snapshot.CurrentSsid, m_config.TargetSSID, StringComparison.Ordinal);

            if (connectedToDifferentSsid && m_config.SwitchToTargetIfConnectedOther && m_config.AutoConnectEnabled)
            {
                m_logger.Warning(
                    kModuleName,
                    WatchdogEventType.StateChange,
                    "当前连接到其他 Wi-Fi (" + snapshot.CurrentSsid + ")，按 SwitchToTargetIfConnectedOther=true 策略准备切换至目标 SSID (" + m_config.TargetSSID + ")。");

                return await ConfirmAndReconnectAsync(snapshot, true, cancellationToken).ConfigureAwait(false);
            }

            m_monitorState = MonitorState.Monitoring;
            ResetFailureTrackingIfNeeded();

            long currentTick = m_clock.GetElapsedMilliseconds();
            bool shouldCheckGateway = m_config.GatewayCheckEnabled &&
                (m_lastGatewayCheckTickMs == long.MinValue ||
                 (currentTick - m_lastGatewayCheckTickMs) >= m_config.GatewayCheckIntervalSeconds * 1000L);

            bool shouldCheckExternal = m_config.ExternalCheckEnabled &&
                (m_lastExternalCheckTickMs == long.MinValue ||
                 (currentTick - m_lastExternalCheckTickMs) >= m_config.ExternalCheckIntervalSeconds * 1000L);

            ConnectivityCheckResult connectivity = await m_connectivityChecker
                .CheckAsync(snapshot, m_config, shouldCheckGateway, shouldCheckExternal, cancellationToken)
                .ConfigureAwait(false);

            if (connectivity.GatewayChecked)
            {
                m_lastGatewayCheckTickMs = currentTick;
            }

            if (connectivity.ExternalChecked)
            {
                m_lastExternalCheckTickMs = currentTick;
            }

            await HandleConnectivityOutcomeAsync(snapshot, connectivity, currentTick, cancellationToken).ConfigureAwait(false);
            return m_config.CheckIntervalSeconds;
        }

        private async Task HandleConnectivityOutcomeAsync(
            WifiSnapshot snapshot,
            ConnectivityCheckResult connectivity,
            long currentTick,
            CancellationToken cancellationToken)
        {
            if (connectivity == null)
            {
                return;
            }

            ConnectivityHealthStatus? previousHealth = m_lastHealthStatus;
            m_lastHealthStatus = connectivity.HealthStatus;

            switch (connectivity.HealthStatus)
            {
                case ConnectivityHealthStatus.Healthy:
                    if (previousHealth.HasValue && previousHealth.Value != ConnectivityHealthStatus.Healthy)
                    {
                        m_logger.Info(
                            kModuleName,
                            WatchdogEventType.MonitorInfo,
                            "网络连通性已恢复正常: " + connectivity.Summary);
                    }
                    break;

                case ConnectivityHealthStatus.MissingValidIpOrGateway:
                    if (previousHealth != ConnectivityHealthStatus.MissingValidIpOrGateway)
                    {
                        m_logger.Warning(kModuleName, WatchdogEventType.NetworkAnomaly, connectivity.Summary);
                    }

                    if (m_config.RenewIpOnMissingIp &&
                        (m_lastIpRenewTickMs == long.MinValue || (currentTick - m_lastIpRenewTickMs) >= kIpRenewCooldownMs))
                    {
                        m_lastIpRenewTickMs = currentTick;
                        m_logger.Info(
                            kModuleName,
                            WatchdogEventType.NetworkAnomaly,
                            "检测到缺失有效 IP，按配置 RenewIpOnMissingIp=true 尝试执行 DHCP 续租，接口=" + snapshot.InterfaceName);

                        bool renewed = await m_connectivityChecker
                            .TryRenewIpAsync(snapshot.InterfaceName, cancellationToken)
                            .ConfigureAwait(false);

                        m_logger.Info(
                            kModuleName,
                            WatchdogEventType.NetworkAnomaly,
                            renewed ? "DHCP 续租命令执行完成，将在下个周期复检 IP。" : "DHCP 续租命令执行未成功，不触发 Wi-Fi 强断。");
                    }
                    break;

                case ConnectivityHealthStatus.GatewayUnreachable:
                    // 关键设计约束（AT-07）：网关不可达仅记录为网络异常，严禁误判为 Wi-Fi 断开或触发无线重连。
                    if (previousHealth != ConnectivityHealthStatus.GatewayUnreachable)
                    {
                        m_logger.Warning(
                            kModuleName,
                            WatchdogEventType.NetworkAnomaly,
                            connectivity.Summary + "（保持现有无线连接，不触发 Wi-Fi 重连）");
                    }
                    break;

                case ConnectivityHealthStatus.ExternalUnreachable:
                    // 网关可达但外网不可达（AT-07/4.4）：严禁反复断开并重连 Wi-Fi。
                    if (previousHealth != ConnectivityHealthStatus.ExternalUnreachable)
                    {
                        m_logger.Warning(
                            kModuleName,
                            WatchdogEventType.NetworkAnomaly,
                            connectivity.Summary + "（可能为上游外网故障，不执行无线重连）");
                    }
                    break;
            }
        }

        private async Task<int> HandleDisconnectedStateAsync(WifiSnapshot snapshot, CancellationToken cancellationToken)
        {
            if (m_lastHealthStatus != ConnectivityHealthStatus.WifiNotConnected)
            {
                m_lastHealthStatus = ConnectivityHealthStatus.WifiNotConnected;
            }

            if (!m_config.AutoConnectEnabled)
            {
                m_monitorState = MonitorState.Monitoring;
                return m_config.CheckIntervalSeconds;
            }

            bool hasTarget = !string.IsNullOrWhiteSpace(m_config.TargetSSID) || m_config.AllowAnySavedProfile;
            if (!hasTarget)
            {
                m_monitorState = MonitorState.Monitoring;
                return m_config.CheckIntervalSeconds;
            }

            return await ConfirmAndReconnectAsync(snapshot, false, cancellationToken).ConfigureAwait(false);
        }

        private async Task<int> ConfirmAndReconnectAsync(
            WifiSnapshot initialSnapshot,
            bool switchingFromOtherSsid,
            CancellationToken cancellationToken)
        {
            // 二次确认：等待 ConfirmDisconnectSeconds 以排除短暂状态波动或系统自身正在重连。
            m_monitorState = MonitorState.ConfirmingDisconnect;
            int confirmSeconds = m_config.ConfirmDisconnectSeconds;

            if (confirmSeconds > 0)
            {
                m_logger.Info(
                    kModuleName,
                    WatchdogEventType.WifiDisconnected,
                    "检测到无线" + (switchingFromOtherSsid ? "偏离目标 SSID" : "断开") +
                    "（接口=" + (string.IsNullOrWhiteSpace(initialSnapshot.InterfaceName) ? "<默认>" : initialSnapshot.InterfaceName) +
                    "），等待 " + confirmSeconds + " 秒进行二次确认...");

                await m_clock.DelayAsync(confirmSeconds * 1000, cancellationToken).ConfigureAwait(false);
            }

            WifiSnapshot confirmedSnapshot = m_wifiManager.GetStatus(m_config.InterfaceName);
            if (confirmedSnapshot == null)
            {
                return m_config.CheckIntervalSeconds;
            }

            RecordStateTransitionIfChanged(confirmedSnapshot);

            if (confirmedSnapshot.State == WifiConnectionState.Connected)
            {
                bool matchesExpected = string.IsNullOrWhiteSpace(m_config.TargetSSID) ||
                    string.Equals(confirmedSnapshot.CurrentSsid, m_config.TargetSSID, StringComparison.Ordinal) ||
                    !m_config.SwitchToTargetIfConnectedOther;

                if (matchesExpected)
                {
                    m_logger.Info(
                        kModuleName,
                        WatchdogEventType.MonitorInfo,
                        "二次确认期间无线网络已自行恢复连接 (" + confirmedSnapshot.CurrentSsid + ")，取消本次重连。");
                    m_monitorState = MonitorState.Monitoring;
                    ResetFailureTrackingIfNeeded();
                    return m_config.CheckIntervalSeconds;
                }
            }
            else if (confirmedSnapshot.State == WifiConnectionState.AdapterDisabled)
            {
                return await HandleAdapterDisabledAsync(confirmedSnapshot, cancellationToken).ConfigureAwait(false);
            }
            else if (confirmedSnapshot.State == WifiConnectionState.AdapterUnavailable ||
                     confirmedSnapshot.State == WifiConnectionState.Unknown)
            {
                return HandleAdapterUnavailable(confirmedSnapshot);
            }

            // 确认确实断开或需切换，发起单次重连尝试。
            m_monitorState = MonitorState.Reconnecting;
            int attemptNo = m_consecutiveReconnectFailures + 1;

            ReconnectOutcome outcome = await m_reconnectManager
                .ExecuteReconnectAttemptAsync(m_config, attemptNo, cancellationToken)
                .ConfigureAwait(false);

            if (outcome.IsSucceeded)
            {
                ResetFailureTrackingIfNeeded();
                m_lastGatewayCheckTickMs = long.MinValue;
                m_lastExternalCheckTickMs = long.MinValue;
                m_monitorState = MonitorState.Monitoring;
                return m_config.CheckIntervalSeconds;
            }

            if (outcome.Status == ReconnectStatus.AlreadyInProgress ||
                outcome.Status == ReconnectStatus.SkippedByPolicy ||
                outcome.Status == ReconnectStatus.Cancelled)
            {
                m_monitorState = MonitorState.Monitoring;
                return m_config.CheckIntervalSeconds;
            }

            // 失败后递增计数，按阶梯退避策略计算下次重试间隔。
            m_consecutiveReconnectFailures++;
            int retryDelaySeconds = m_reconnectManager.GetRetryDelaySeconds(m_config, m_consecutiveReconnectFailures);

            if (m_consecutiveReconnectFailures >= m_config.ConsecutiveFailureAlertThreshold)
            {
                if (!m_hasLoggedAlertThreshold || (m_consecutiveReconnectFailures % m_config.ConsecutiveFailureAlertThreshold) == 0)
                {
                    m_hasLoggedAlertThreshold = true;
                    m_logger.Critical(
                        kModuleName,
                        WatchdogEventType.ReconnectFailed,
                        "告警：连续自动重连已失败 " + m_consecutiveReconnectFailures +
                        " 次（达到阈值 " + m_config.ConsecutiveFailureAlertThreshold +
                        "），请检查路由器信号、Wi-Fi 配置文件或无线网卡状态！将在 " + retryDelaySeconds + " 秒后继续重试。");
                }
            }
            else
            {
                m_logger.Warning(
                    kModuleName,
                    WatchdogEventType.ReconnectFailed,
                    "第 " + m_consecutiveReconnectFailures + " 次重连未恢复成功，将在 " + retryDelaySeconds + " 秒后进行下一次尝试。");
            }

            return retryDelaySeconds;
        }

        private async Task<int> HandleAdapterDisabledAsync(WifiSnapshot snapshot, CancellationToken cancellationToken)
        {
            m_monitorState = MonitorState.AdapterFaulted;
            m_consecutiveReconnectFailures++;
            int delaySeconds = m_reconnectManager.GetRetryDelaySeconds(m_config, m_consecutiveReconnectFailures);

            if (!m_config.EnableDisabledAdapter)
            {
                m_logger.Warning(
                    kModuleName,
                    WatchdogEventType.SystemAnomaly,
                    snapshot.StatusReason + "。当前策略 EnableDisabledAdapter=false，不自动启用网卡，将在 " + delaySeconds + " 秒后复查。");
                return delaySeconds;
            }

            if (!m_wifiManager.IsRunningAsAdministrator())
            {
                m_logger.Error(
                    kModuleName,
                    WatchdogEventType.SystemAnomaly,
                    "检测到无线网卡被禁用且已开启 EnableDisabledAdapter，但当前进程缺少管理员权限，无法执行启用操作。将在 " + delaySeconds + " 秒后复查。");
                return delaySeconds;
            }

            m_logger.Warning(
                kModuleName,
                WatchdogEventType.SystemAnomaly,
                "检测到无线网卡被禁用，正在以管理员权限尝试重新启用接口: " + snapshot.InterfaceName);

            WifiConnectResult enableResult = await m_wifiManager
                .TryEnableAdapterAsync(snapshot.InterfaceName, cancellationToken)
                .ConfigureAwait(false);

            if (enableResult.RequestAccepted)
            {
                m_logger.Info(kModuleName, WatchdogEventType.SystemAnomaly, enableResult.Message + "，等待接口重新初始化。");
                return m_config.CheckIntervalSeconds;
            }

            m_logger.Error(kModuleName, WatchdogEventType.SystemAnomaly, enableResult.Message);
            return delaySeconds;
        }

        private int HandleAdapterUnavailable(WifiSnapshot snapshot)
        {
            m_monitorState = MonitorState.AdapterFaulted;
            m_consecutiveReconnectFailures++;
            int delaySeconds = m_reconnectManager.GetRetryDelaySeconds(m_config, m_consecutiveReconnectFailures);

            m_logger.Error(
                kModuleName,
                WatchdogEventType.SystemAnomaly,
                "无线接口不可用或驱动/WLAN 服务异常（ErrorCode=" + snapshot.NativeErrorCode +
                "，WlanSvc可用=" + snapshot.IsWlanServiceAvailable + "）: " + snapshot.StatusReason +
                "。将在 " + delaySeconds + " 秒后延迟重试。");

            return delaySeconds;
        }

        private void RecordStateTransitionIfChanged(WifiSnapshot currentSnapshot)
        {
            bool stateChanged = !m_lastWifiState.HasValue || m_lastWifiState.Value != currentSnapshot.State;
            bool ssidChanged = currentSnapshot.State == WifiConnectionState.Connected &&
                !string.Equals(m_lastSsid, currentSnapshot.CurrentSsid, StringComparison.Ordinal);

            if (stateChanged || ssidChanged)
            {
                string oldStateText = m_lastWifiState.HasValue
                    ? m_lastWifiState.Value + (string.IsNullOrEmpty(m_lastSsid) ? string.Empty : " (" + m_lastSsid + ")")
                    : "<初始>";
                string newStateText = currentSnapshot.State +
                    (string.IsNullOrEmpty(currentSnapshot.CurrentSsid) ? string.Empty : " (" + currentSnapshot.CurrentSsid + ")");

                m_logger.Info(
                    kModuleName,
                    WatchdogEventType.StateChange,
                    "无线状态变化: " + oldStateText + " -> " + newStateText +
                    (string.IsNullOrEmpty(currentSnapshot.StatusReason) ? string.Empty : " | " + currentSnapshot.StatusReason));

                if (currentSnapshot.State == WifiConnectionState.Disconnected &&
                    m_lastWifiState == WifiConnectionState.Connected)
                {
                    m_logger.Warning(
                        kModuleName,
                        WatchdogEventType.WifiDisconnected,
                        "Wi-Fi 连接意外断开！接口=" + currentSnapshot.InterfaceName +
                        "，原 SSID=" + (string.IsNullOrEmpty(m_lastSsid) ? "<未知>" : m_lastSsid));
                }

                m_lastWifiState = currentSnapshot.State;
                m_lastSsid = currentSnapshot.State == WifiConnectionState.Connected
                    ? currentSnapshot.CurrentSsid
                    : string.Empty;
            }
        }

        private void ResetFailureTrackingIfNeeded()
        {
            if (m_consecutiveReconnectFailures > 0 || m_hasLoggedAlertThreshold)
            {
                m_consecutiveReconnectFailures = 0;
                m_hasLoggedAlertThreshold = false;
            }
        }

        private void DetectAndLogSleepDrift()
        {
            if (m_lastLoopUtc == DateTime.MinValue)
            {
                return;
            }

            long utcDeltaMs = (long)(m_clock.UtcNow - m_lastLoopUtc).TotalMilliseconds;
            long monotonicDeltaMs = m_clock.GetElapsedMilliseconds() - m_lastLoopElapsedMs;
            long expectedMaxDeltaMs = (Math.Max(1, m_config.CheckIntervalSeconds) * 1000L) + kSleepDriftThresholdMs;

            if (utcDeltaMs > expectedMaxDeltaMs && (utcDeltaMs - monotonicDeltaMs > kSleepDriftThresholdMs || utcDeltaMs > expectedMaxDeltaMs * 2))
            {
                m_logger.Info(
                    kModuleName,
                    WatchdogEventType.PowerEvent,
                    "检测到系统时间跳变（" + (utcDeltaMs / 1000.0).ToString("F1") + "s），系统可能刚从睡眠或休眠恢复，立即刷新接口状态。");
                m_lastGatewayCheckTickMs = long.MinValue;
                m_lastExternalCheckTickMs = long.MinValue;
            }
        }

        private async Task WaitForNextCycleOrWakeupAsync(int delayMilliseconds, CancellationToken cancellationToken)
        {
            int effectiveDelay = Math.Max(kWakeDelayFloorMs, delayMilliseconds);
            CancellationTokenSource localWakeCts;

            lock (m_wakeLock)
            {
                if (m_wakeRequested)
                {
                    m_wakeRequested = false;
                    return;
                }

                m_wakeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                localWakeCts = m_wakeCts;
            }

            try
            {
                await m_clock.DelayAsync(effectiveDelay, localWakeCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // 由系统唤醒或 WLAN 通知触发的提前唤醒等待，吞并内部唤醒令牌异常以进入下一周期检查。
            }
            finally
            {
                lock (m_wakeLock)
                {
                    m_wakeRequested = false;
                    if (ReferenceEquals(m_wakeCts, localWakeCts))
                    {
                        m_wakeCts = null;
                    }
                }

                localWakeCts.Dispose();
            }
        }

        private void OnWifiStateChanged(object sender, WifiStateChangedEventArgs e)
        {
            if (e == null)
            {
                return;
            }

            if (e.EventKind == WifiEventKind.Disconnected ||
                e.EventKind == WifiEventKind.InterfaceArrival ||
                e.EventKind == WifiEventKind.InterfaceRemoval ||
                e.EventKind == WifiEventKind.ConnectionComplete ||
                e.EventKind == WifiEventKind.ConnectionAttemptFailed)
            {
                m_logger.Info(
                    kModuleName,
                    WatchdogEventType.MonitorInfo,
                    "收到 WLAN 系统事件 [" + e.EventKind + "]: " + e.Description);
                RequestImmediateCheck();
            }
        }

        private void OnPowerEventOccurred(object sender, SystemPowerEventArgs e)
        {
            if (e == null)
            {
                return;
            }

            m_logger.Info(
                kModuleName,
                WatchdogEventType.PowerEvent,
                "系统电源/会话事件 [" + e.EventKind + "]: " + e.Detail);

            if (e.EventKind == SystemPowerEventKind.Resumed ||
                e.EventKind == SystemPowerEventKind.SessionUnlocked)
            {
                m_lastGatewayCheckTickMs = long.MinValue;
                m_lastExternalCheckTickMs = long.MinValue;
                RequestImmediateCheck();
            }
        }
    }
}
