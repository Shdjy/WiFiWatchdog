using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using wifiwatchdog.common;
using wifiwatchdog.configuration;
using wifiwatchdog.logging;
using wifiwatchdog.network;

namespace wifiwatchdog.recovery
{
    /// <summary>
    /// Wi-Fi 自动重连管理器，负责互斥锁保护、调用底层接口连接、持续验证结果及稳定期观察。
    /// </summary>
    public sealed class WifiReconnectManager : IWifiReconnectManager, IDisposable
    {
        private const string kModuleName = "WifiReconnectManager";
        private const int kPollStepMilliseconds = 500;
        private const int kStabilizeStepMilliseconds = 1000;

        private readonly IWifiManager m_wifiManager;
        private readonly IWatchdogLogger m_logger;
        private readonly ISystemClock m_clock;
        private readonly SemaphoreSlim m_reconnectLock;
        private bool m_disposed;

        /// <summary>
        /// 初始化 <see cref="WifiReconnectManager"/> 实例。
        /// </summary>
        /// <param name="wifiManager">无线网卡管理器。</param>
        /// <param name="logger">日志记录器。</param>
        /// <param name="clock">系统时钟与延迟接口。</param>
        public WifiReconnectManager(
            IWifiManager wifiManager,
            IWatchdogLogger logger,
            ISystemClock clock = null)
        {
            m_wifiManager = wifiManager ?? throw new ArgumentNullException(nameof(wifiManager));
            m_logger = logger ?? throw new ArgumentNullException(nameof(logger));
            m_clock = clock ?? new SystemClock();
            m_reconnectLock = new SemaphoreSlim(1, 1);
        }

        /// <summary>
        /// 获取当前是否有重连任务正在进行。
        /// </summary>
        public bool IsReconnecting
        {
            get
            {
                return m_reconnectLock.CurrentCount == 0;
            }
        }

        /// <summary>
        /// 执行单次重连并等待稳定确认。
        /// </summary>
        /// <param name="config">当前运行配置。</param>
        /// <param name="attemptNumber">当前尝试次数（从 1 开始）。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>重连执行结果。</returns>
        public async Task<ReconnectOutcome> ExecuteReconnectAttemptAsync(
            WatchdogConfig config,
            int attemptNumber,
            CancellationToken cancellationToken)
        {
            if (m_disposed)
            {
                throw new ObjectDisposedException(nameof(WifiReconnectManager));
            }

            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            if (!config.AutoConnectEnabled)
            {
                return new ReconnectOutcome(
                    ReconnectStatus.SkippedByPolicy,
                    string.Empty,
                    string.Empty,
                    0,
                    0,
                    "配置已禁用 AutoConnectEnabled，跳过自动重连。");
            }

            bool hasExplicitTarget = !string.IsNullOrWhiteSpace(config.TargetSSID);
            if (!hasExplicitTarget && !config.AllowAnySavedProfile)
            {
                return new ReconnectOutcome(
                    ReconnectStatus.SkippedByPolicy,
                    string.Empty,
                    string.Empty,
                    0,
                    0,
                    "未配置 TargetSSID 且 AllowAnySavedProfile 为 false，跳过自动重连。");
            }

            // 严格禁止并发执行多个相同重连任务。
            if (!await m_reconnectLock.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            {
                return new ReconnectOutcome(
                    ReconnectStatus.AlreadyInProgress,
                    string.Empty,
                    string.Empty,
                    0,
                    0,
                    "已有重连流程正在执行，拒绝并发重连。");
            }

            long startTickMs = m_clock.GetElapsedMilliseconds();

            try
            {
                string displayTarget = hasExplicitTarget ? config.TargetSSID : "<任意已保存可用网络>";
                m_logger.Info(
                    kModuleName,
                    WatchdogEventType.ReconnectStart,
                    "开始第 " + attemptNumber + " 次自动重连，接口=" +
                    (string.IsNullOrWhiteSpace(config.InterfaceName) ? "<默认>" : config.InterfaceName) +
                    "，目标 SSID=" + displayTarget + "。");

                WifiConnectResult connectRequest = await m_wifiManager.ConnectAsync(
                    config.InterfaceName,
                    config.TargetSSID,
                    config.AllowAnySavedProfile,
                    config.AllowNetshFallback,
                    cancellationToken).ConfigureAwait(false);

                if (connectRequest == null || !connectRequest.RequestAccepted)
                {
                    long elapsedMs = m_clock.GetElapsedMilliseconds() - startTickMs;
                    int errorCode = connectRequest != null ? connectRequest.ErrorCode : -1;
                    string reason = connectRequest != null ? connectRequest.Message : "连接请求返回为空";
                    m_logger.Warning(
                        kModuleName,
                        WatchdogEventType.ReconnectFailed,
                        "第 " + attemptNumber + " 次重连请求未被受理（ErrorCode=" + errorCode + "）: " + reason);

                    return new ReconnectOutcome(
                        ReconnectStatus.Failed,
                        string.Empty,
                        connectRequest != null ? connectRequest.UsedProfileName : string.Empty,
                        errorCode,
                        elapsedMs,
                        reason);
                }

                // 在 ConnectTimeoutSeconds 内持续验证真实连接状态。
                string expectedSsid = !string.IsNullOrWhiteSpace(config.TargetSSID)
                    ? config.TargetSSID
                    : connectRequest.TargetSsid;

                PollWaitResult connectWait = await WaitForTargetConnectionAsync(
                    config.InterfaceName,
                    expectedSsid,
                    config.AllowAnySavedProfile,
                    config.ConnectTimeoutSeconds,
                    cancellationToken).ConfigureAwait(false);

                if (!connectWait.Succeeded)
                {
                    long elapsedMs = m_clock.GetElapsedMilliseconds() - startTickMs;
                    string latestStateDesc = connectWait.Snapshot != null
                        ? connectWait.Snapshot.State + " (" + connectWait.Snapshot.StatusReason + ")"
                        : "未知";
                    string failMsg = "第 " + attemptNumber + " 次重连等待 " + config.ConnectTimeoutSeconds +
                                     " 秒后未达到目标连接状态，当前状态: " + latestStateDesc;
                    m_logger.Warning(kModuleName, WatchdogEventType.ReconnectFailed, failMsg);

                    return new ReconnectOutcome(
                        ReconnectStatus.Failed,
                        connectWait.Snapshot != null ? connectWait.Snapshot.CurrentSsid : string.Empty,
                        connectRequest.UsedProfileName,
                        connectWait.Snapshot != null ? connectWait.Snapshot.NativeErrorCode : 0,
                        elapsedMs,
                        failMsg);
                }

                // 进入恢复稳定期确认，避免虚连或瞬时掉线被误判为恢复成功。
                PollWaitResult stabilizeWait = await WaitForStabilizationAsync(
                    config.InterfaceName,
                    connectWait.Snapshot.CurrentSsid,
                    config.RecoveryStabilizationSeconds,
                    cancellationToken).ConfigureAwait(false);

                long totalElapsedMs = m_clock.GetElapsedMilliseconds() - startTickMs;

                if (!stabilizeWait.Succeeded)
                {
                    string unstableMsg = "连接后未通过 " + config.RecoveryStabilizationSeconds +
                                         " 秒稳定确认期，连接再次中断或偏离: " +
                                         (stabilizeWait.Snapshot != null ? stabilizeWait.Snapshot.StatusReason : "状态异常");
                    m_logger.Warning(kModuleName, WatchdogEventType.ReconnectFailed, unstableMsg);

                    return new ReconnectOutcome(
                        ReconnectStatus.Failed,
                        stabilizeWait.Snapshot != null ? stabilizeWait.Snapshot.CurrentSsid : string.Empty,
                        connectRequest.UsedProfileName,
                        stabilizeWait.Snapshot != null ? stabilizeWait.Snapshot.NativeErrorCode : 0,
                        totalElapsedMs,
                        unstableMsg);
                }

                string successMsg = "Wi-Fi 自动重连并稳定恢复成功！SSID=" + connectWait.Snapshot.CurrentSsid +
                                    "，接口=" + connectWait.Snapshot.InterfaceName +
                                    "，信号=" + connectWait.Snapshot.SignalQuality + "%" +
                                    "，总耗时=" + totalElapsedMs + " ms。";
                m_logger.Info(kModuleName, WatchdogEventType.ReconnectSuccess, successMsg);

                return new ReconnectOutcome(
                    ReconnectStatus.Succeeded,
                    connectWait.Snapshot.CurrentSsid,
                    connectRequest.UsedProfileName,
                    0,
                    totalElapsedMs,
                    successMsg);
            }
            catch (OperationCanceledException)
            {
                long elapsedMs = m_clock.GetElapsedMilliseconds() - startTickMs;
                return new ReconnectOutcome(
                    ReconnectStatus.Cancelled,
                    string.Empty,
                    string.Empty,
                    0,
                    elapsedMs,
                    "重连过程收到取消信号并已中止。");
            }
            finally
            {
                m_reconnectLock.Release();
            }
        }

        /// <summary>
        /// 按退避策略计算第 N 次连续失败后的等待秒数。
        /// </summary>
        /// <param name="config">配置对象。</param>
        /// <param name="consecutiveFailures">连续失败次数（>= 1）。</param>
        /// <returns>重试等待秒数。</returns>
        public int GetRetryDelaySeconds(WatchdogConfig config, int consecutiveFailures)
        {
            List<int> intervals = config != null && config.RetryIntervalsSeconds != null && config.RetryIntervalsSeconds.Count > 0
                ? config.RetryIntervalsSeconds
                : WatchdogConfig.CreateDefaultRetryIntervals();

            if (consecutiveFailures <= 1)
            {
                return intervals[0];
            }

            int index = Math.Min(consecutiveFailures - 1, intervals.Count - 1);
            return Math.Max(1, intervals[index]);
        }

        /// <summary>
        /// 判断当前无线快照是否符合配置中的目标连接状态。
        /// </summary>
        /// <param name="snapshot">当前无线状态快照。</param>
        /// <param name="expectedSsid">预期连接的 SSID。</param>
        /// <param name="allowAnySavedProfile">是否允许任意有效已连接 SSID。</param>
        /// <returns>若连接状态及目标匹配均满足要求则返回 true。</returns>
        public static bool IsConnectedToExpectedTarget(WifiSnapshot snapshot, string expectedSsid, bool allowAnySavedProfile)
        {
            if (snapshot == null || snapshot.State != WifiConnectionState.Connected)
            {
                return false;
            }

            if (string.IsNullOrEmpty(snapshot.CurrentSsid))
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(expectedSsid))
            {
                if (string.Equals(snapshot.CurrentSsid, expectedSsid, StringComparison.Ordinal))
                {
                    return true;
                }

                // 若配置同时允许任意已保存网络，也可接受连接到其他有效 SSID。
                return allowAnySavedProfile;
            }

            return allowAnySavedProfile;
        }

        /// <summary>
        /// 释放内部信号量资源。
        /// </summary>
        public void Dispose()
        {
            if (m_disposed)
            {
                return;
            }

            m_disposed = true;
            m_reconnectLock.Dispose();
        }

        private sealed class PollWaitResult
        {
            private readonly bool m_succeeded;
            private readonly WifiSnapshot m_snapshot;

            public PollWaitResult(bool succeeded, WifiSnapshot snapshot)
            {
                m_succeeded = succeeded;
                m_snapshot = snapshot;
            }

            public bool Succeeded
            {
                get
                {
                    return m_succeeded;
                }
            }

            public WifiSnapshot Snapshot
            {
                get
                {
                    return m_snapshot;
                }
            }
        }

        private async Task<PollWaitResult> WaitForTargetConnectionAsync(
            string interfaceName,
            string expectedSsid,
            bool allowAnySavedProfile,
            int timeoutSeconds,
            CancellationToken cancellationToken)
        {
            long timeoutMs = Math.Max(1, timeoutSeconds) * 1000L;
            long deadlineTick = m_clock.GetElapsedMilliseconds() + timeoutMs;
            WifiSnapshot lastSnapshot = null;

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                lastSnapshot = m_wifiManager.GetStatus(interfaceName);
                if (IsConnectedToExpectedTarget(lastSnapshot, expectedSsid, allowAnySavedProfile))
                {
                    return new PollWaitResult(true, lastSnapshot);
                }

                long remainingMs = deadlineTick - m_clock.GetElapsedMilliseconds();
                if (remainingMs <= 0)
                {
                    return new PollWaitResult(false, lastSnapshot);
                }

                int stepMs = (int)Math.Min(kPollStepMilliseconds, remainingMs);
                await m_clock.DelayAsync(stepMs, cancellationToken).ConfigureAwait(false);
            }
        }

        private async Task<PollWaitResult> WaitForStabilizationAsync(
            string interfaceName,
            string connectedSsid,
            int stabilizationSeconds,
            CancellationToken cancellationToken)
        {
            if (stabilizationSeconds <= 0)
            {
                return new PollWaitResult(true, null);
            }

            long deadlineTick = m_clock.GetElapsedMilliseconds() + (stabilizationSeconds * 1000L);

            while (true)
            {
                long remainingMs = deadlineTick - m_clock.GetElapsedMilliseconds();
                if (remainingMs <= 0)
                {
                    return new PollWaitResult(true, null);
                }

                int stepMs = (int)Math.Min(kStabilizeStepMilliseconds, remainingMs);
                await m_clock.DelayAsync(stepMs, cancellationToken).ConfigureAwait(false);

                WifiSnapshot check = m_wifiManager.GetStatus(interfaceName);
                if (check == null ||
                    check.State != WifiConnectionState.Connected ||
                    !string.Equals(check.CurrentSsid, connectedSsid, StringComparison.Ordinal))
                {
                    return new PollWaitResult(false, check);
                }
            }
        }
    }
}
