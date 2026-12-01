using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using wifiwatchdog.configuration;
using wifiwatchdog.logging;
using wifiwatchdog.network;
using wifiwatchdog.recovery;
using wifiwatchdog.tests.fakes;
using Xunit;

namespace wifiwatchdog.tests
{
    public sealed class WifiReconnectManagerTests
    {
        [Fact]
        public async Task ExecuteReconnectAttemptAsync_ConnectsAndPassesStabilization_ReturnsSucceeded()
        {
            FakeSystemClock clock = new FakeSystemClock();
            FakeWatchdogLogger logger = new FakeWatchdogLogger();
            FakeWifiManager wifiManager = new FakeWifiManager();

            int statusReadCount = 0;
            wifiManager.StatusFactory = () =>
            {
                statusReadCount++;
                // 第 1-2 次轮询仍处于连接中，第 3 次及之后已成功连接目标 SSID 并通过稳定观察。
                if (statusReadCount < 3)
                {
                    return new WifiSnapshot
                    {
                        State = WifiConnectionState.Disconnected,
                        InterfaceName = "WLAN"
                    };
                }

                return new WifiSnapshot
                {
                    State = WifiConnectionState.Connected,
                    InterfaceName = "WLAN",
                    CurrentSsid = "OfficeWiFi",
                    SignalQuality = 95
                };
            };

            WatchdogConfig config = new WatchdogConfig
            {
                InterfaceName = "WLAN",
                TargetSSID = "OfficeWiFi",
                ConnectTimeoutSeconds = 10,
                RecoveryStabilizationSeconds = 3
            };

            using (WifiReconnectManager manager = new WifiReconnectManager(wifiManager, logger, clock))
            {
                ReconnectOutcome outcome = await manager.ExecuteReconnectAttemptAsync(config, 1, CancellationToken.None);

                Assert.Equal(ReconnectStatus.Succeeded, outcome.Status);
                Assert.True(outcome.IsSucceeded);
                Assert.Equal("OfficeWiFi", outcome.ConnectedSsid);
                Assert.Equal(1, wifiManager.ConnectCallCount);
                Assert.Contains(logger.Entries, e => e.EventType == WatchdogEventType.ReconnectStart);
                Assert.Contains(logger.Entries, e => e.EventType == WatchdogEventType.ReconnectSuccess);
            }
        }

        [Fact]
        public async Task ExecuteReconnectAttemptAsync_DropsDuringStabilization_ReturnsFailed()
        {
            FakeSystemClock clock = new FakeSystemClock();
            FakeWatchdogLogger logger = new FakeWatchdogLogger();
            FakeWifiManager wifiManager = new FakeWifiManager();

            int pollCount = 0;
            wifiManager.StatusFactory = () =>
            {
                pollCount++;
                if (pollCount == 1)
                {
                    return new WifiSnapshot
                    {
                        State = WifiConnectionState.Connected,
                        InterfaceName = "WLAN",
                        CurrentSsid = "OfficeWiFi"
                    };
                }

                // 稳定确认期间再次断开。
                return new WifiSnapshot
                {
                    State = WifiConnectionState.Disconnected,
                    InterfaceName = "WLAN",
                    StatusReason = "信号波动断开"
                };
            };

            WatchdogConfig config = new WatchdogConfig
            {
                InterfaceName = "WLAN",
                TargetSSID = "OfficeWiFi",
                ConnectTimeoutSeconds = 5,
                RecoveryStabilizationSeconds = 4
            };

            using (WifiReconnectManager manager = new WifiReconnectManager(wifiManager, logger, clock))
            {
                ReconnectOutcome outcome = await manager.ExecuteReconnectAttemptAsync(config, 1, CancellationToken.None);

                Assert.Equal(ReconnectStatus.Failed, outcome.Status);
                Assert.False(outcome.IsSucceeded);
                Assert.Contains("稳定确认期", outcome.Message);
                Assert.Contains(logger.Entries, e => e.EventType == WatchdogEventType.ReconnectFailed);
            }
        }

        [Fact]
        public async Task ExecuteReconnectAttemptAsync_TimeoutWithoutConnectingToTarget_ReturnsFailed()
        {
            FakeSystemClock clock = new FakeSystemClock();
            FakeWatchdogLogger logger = new FakeWatchdogLogger();
            FakeWifiManager wifiManager = new FakeWifiManager();

            // 连接了非目标网络且不允许回退任意配置时，必须不误判成功。
            wifiManager.DefaultStatus = new WifiSnapshot
            {
                State = WifiConnectionState.Connected,
                InterfaceName = "WLAN",
                CurrentSsid = "OtherGuestWiFi"
            };

            WatchdogConfig config = new WatchdogConfig
            {
                InterfaceName = "WLAN",
                TargetSSID = "OfficeWiFi",
                AllowAnySavedProfile = false,
                ConnectTimeoutSeconds = 3,
                RecoveryStabilizationSeconds = 2
            };

            using (WifiReconnectManager manager = new WifiReconnectManager(wifiManager, logger, clock))
            {
                ReconnectOutcome outcome = await manager.ExecuteReconnectAttemptAsync(config, 1, CancellationToken.None);

                Assert.Equal(ReconnectStatus.Failed, outcome.Status);
                Assert.Contains(logger.Entries, e => e.EventType == WatchdogEventType.ReconnectFailed);
            }
        }

        [Fact]
        public async Task ExecuteReconnectAttemptAsync_ConcurrentCalls_SecondCallRejectedAsAlreadyInProgress()
        {
            FakeSystemClock clock = new FakeSystemClock();
            FakeWatchdogLogger logger = new FakeWatchdogLogger();
            FakeWifiManager wifiManager = new FakeWifiManager();

            TaskCompletionSource<WifiConnectResult> blockingConnectTcs = new TaskCompletionSource<WifiConnectResult>();
            wifiManager.ConnectHandler = (iface, ssid, any, netsh) => blockingConnectTcs.Task;

            WatchdogConfig config = new WatchdogConfig
            {
                TargetSSID = "OfficeWiFi",
                RecoveryStabilizationSeconds = 0
            };

            using (WifiReconnectManager manager = new WifiReconnectManager(wifiManager, logger, clock))
            {
                Task<ReconnectOutcome> firstTask = manager.ExecuteReconnectAttemptAsync(config, 1, CancellationToken.None);

                // 等待锁被第一任务占用后并发发起第二次重连。
                Assert.True(manager.IsReconnecting);
                ReconnectOutcome concurrentOutcome = await manager.ExecuteReconnectAttemptAsync(config, 2, CancellationToken.None);
                Assert.Equal(ReconnectStatus.AlreadyInProgress, concurrentOutcome.Status);

                blockingConnectTcs.SetResult(new WifiConnectResult(true, 0, "OfficeWiFi", "OfficeWiFi", "ok"));
                ReconnectOutcome firstOutcome = await firstTask;
                Assert.Equal(ReconnectStatus.Succeeded, firstOutcome.Status);
                Assert.Equal(1, wifiManager.ConnectCallCount);
            }
        }

        [Fact]
        public void GetRetryDelaySeconds_FollowsBackoffScheduleAndClampsAtLast()
        {
            FakeWifiManager wifiManager = new FakeWifiManager();
            FakeWatchdogLogger logger = new FakeWatchdogLogger();
            WatchdogConfig config = new WatchdogConfig
            {
                RetryIntervalsSeconds = new List<int> { 5, 10, 20, 30 }
            };

            using (WifiReconnectManager manager = new WifiReconnectManager(wifiManager, logger))
            {
                Assert.Equal(5, manager.GetRetryDelaySeconds(config, 1));
                Assert.Equal(10, manager.GetRetryDelaySeconds(config, 2));
                Assert.Equal(20, manager.GetRetryDelaySeconds(config, 3));
                Assert.Equal(30, manager.GetRetryDelaySeconds(config, 4));
                Assert.Equal(30, manager.GetRetryDelaySeconds(config, 10));
            }
        }

        [Fact]
        public async Task ExecuteReconnectAttemptAsync_AutoConnectDisabled_SkipsSafely()
        {
            FakeWifiManager wifiManager = new FakeWifiManager();
            FakeWatchdogLogger logger = new FakeWatchdogLogger();
            WatchdogConfig config = new WatchdogConfig
            {
                TargetSSID = "OfficeWiFi",
                AutoConnectEnabled = false
            };

            using (WifiReconnectManager manager = new WifiReconnectManager(wifiManager, logger))
            {
                ReconnectOutcome outcome = await manager.ExecuteReconnectAttemptAsync(config, 1, CancellationToken.None);

                Assert.Equal(ReconnectStatus.SkippedByPolicy, outcome.Status);
                Assert.Equal(0, wifiManager.ConnectCallCount);
            }
        }
    }
}
