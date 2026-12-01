using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using wifiwatchdog.common;
using wifiwatchdog.configuration;
using wifiwatchdog.logging;
using wifiwatchdog.monitoring;
using wifiwatchdog.network;
using wifiwatchdog.recovery;
using wifiwatchdog.tests.fakes;
using Xunit;

namespace wifiwatchdog.tests
{
    public sealed class WifiMonitorServiceTests
    {
        private static WatchdogConfig CreateStandardConfig()
        {
            return new WatchdogConfig
            {
                InterfaceName = "WLAN",
                TargetSSID = "OfficeWiFi",
                CheckIntervalSeconds = 5,
                ConfirmDisconnectSeconds = 3,
                ConnectTimeoutSeconds = 10,
                RetryIntervalsSeconds = new List<int> { 5, 10, 20, 30 },
                ConsecutiveFailureAlertThreshold = 3,
                RecoveryStabilizationSeconds = 0,
                AutoConnectEnabled = true,
                GatewayCheckEnabled = true,
                GatewayCheckIntervalSeconds = 15,
                ExternalCheckEnabled = false
            };
        }

        [Fact]
        public async Task RunSingleCycleAsync_NormalConnected_MonitorsWithoutDisconnectingOrReconnecting()
        {
            // AT-02：正常连接 Wi-Fi 时持续监控，不主动断开或重连。
            FakeSystemClock clock = new FakeSystemClock();
            FakeWatchdogLogger logger = new FakeWatchdogLogger();
            FakeWifiManager wifiManager = new FakeWifiManager();
            FakeConnectivityChecker checker = new FakeConnectivityChecker();
            FakePowerNotifier powerNotifier = new FakePowerNotifier();
            WatchdogConfig config = CreateStandardConfig();

            using (WifiReconnectManager reconnectManager = new WifiReconnectManager(wifiManager, logger, clock))
            using (WifiMonitorService service = new WifiMonitorService(
                config, wifiManager, checker, reconnectManager, powerNotifier, logger, clock))
            {
                int nextDelay = await service.RunSingleCycleAsync(CancellationToken.None);

                Assert.Equal(5, nextDelay);
                Assert.Equal(MonitorState.Monitoring, service.CurrentState);
                Assert.Equal(0, wifiManager.ConnectCallCount);
                Assert.Equal(1, checker.CheckCallCount);
            }
        }

        [Fact]
        public async Task RunSingleCycleAsync_TransientDisconnectRecoversDuringConfirmation_CancelsReconnect()
        {
            // AT-04 防误判：短暂波动在二次确认期间恢复连接时，不执行重连。
            FakeSystemClock clock = new FakeSystemClock();
            FakeWatchdogLogger logger = new FakeWatchdogLogger();
            FakeWifiManager wifiManager = new FakeWifiManager();
            FakeConnectivityChecker checker = new FakeConnectivityChecker();
            FakePowerNotifier powerNotifier = new FakePowerNotifier();
            WatchdogConfig config = CreateStandardConfig();

            wifiManager.EnqueueStatus(
                new WifiSnapshot { State = WifiConnectionState.Disconnected, InterfaceName = "WLAN" },
                new WifiSnapshot { State = WifiConnectionState.Connected, InterfaceName = "WLAN", CurrentSsid = "OfficeWiFi" });

            using (WifiReconnectManager reconnectManager = new WifiReconnectManager(wifiManager, logger, clock))
            using (WifiMonitorService service = new WifiMonitorService(
                config, wifiManager, checker, reconnectManager, powerNotifier, logger, clock))
            {
                int nextDelay = await service.RunSingleCycleAsync(CancellationToken.None);

                Assert.Equal(5, nextDelay);
                Assert.Equal(0, wifiManager.ConnectCallCount);
                Assert.Equal(MonitorState.Monitoring, service.CurrentState);
                Assert.Contains(logger.Entries, e => e.Message.Contains("取消本次重连"));
            }
        }

        [Fact]
        public async Task RunSingleCycleAsync_ConfirmedDisconnect_TriggersReconnectAndRecovers()
        {
            // AT-04 & AT-05：确认断开后自动连接目标 Wi-Fi 并验证成功。
            FakeSystemClock clock = new FakeSystemClock();
            FakeWatchdogLogger logger = new FakeWatchdogLogger();
            FakeWifiManager wifiManager = new FakeWifiManager();
            FakeConnectivityChecker checker = new FakeConnectivityChecker();
            FakePowerNotifier powerNotifier = new FakePowerNotifier();
            WatchdogConfig config = CreateStandardConfig();

            wifiManager.EnqueueStatus(
                new WifiSnapshot { State = WifiConnectionState.Disconnected, InterfaceName = "WLAN" },
                new WifiSnapshot { State = WifiConnectionState.Disconnected, InterfaceName = "WLAN" },
                new WifiSnapshot { State = WifiConnectionState.Connected, InterfaceName = "WLAN", CurrentSsid = "OfficeWiFi", SignalQuality = 88 });

            using (WifiReconnectManager reconnectManager = new WifiReconnectManager(wifiManager, logger, clock))
            using (WifiMonitorService service = new WifiMonitorService(
                config, wifiManager, checker, reconnectManager, powerNotifier, logger, clock))
            {
                int nextDelay = await service.RunSingleCycleAsync(CancellationToken.None);

                Assert.Equal(5, nextDelay);
                Assert.Equal(1, wifiManager.ConnectCallCount);
                Assert.Equal(0, service.ConsecutiveReconnectFailures);
                Assert.Equal(MonitorState.Monitoring, service.CurrentState);
                Assert.Contains(logger.Entries, e => e.EventType == WatchdogEventType.ReconnectSuccess);
            }
        }

        [Fact]
        public async Task RunSingleCycleAsync_TargetUnavailable_BacksOffAndLogsCriticalAlertAtThreshold()
        {
            // AT-06：目标 Wi-Fi 暂时不可用时按退避策略重试，达到连续失败阈值记录 Critical 告警。
            FakeSystemClock clock = new FakeSystemClock();
            FakeWatchdogLogger logger = new FakeWatchdogLogger();
            FakeWifiManager wifiManager = new FakeWifiManager();
            FakeConnectivityChecker checker = new FakeConnectivityChecker();
            FakePowerNotifier powerNotifier = new FakePowerNotifier();
            WatchdogConfig config = CreateStandardConfig();

            wifiManager.DefaultStatus = new WifiSnapshot
            {
                State = WifiConnectionState.Disconnected,
                InterfaceName = "WLAN",
                StatusReason = "未连接"
            };
            wifiManager.ConnectHandler = (iface, ssid, any, netsh) =>
                Task.FromResult(new WifiConnectResult(false, 1168, string.Empty, ssid, "未找到信号或配置"));

            using (WifiReconnectManager reconnectManager = new WifiReconnectManager(wifiManager, logger, clock))
            using (WifiMonitorService service = new WifiMonitorService(
                config, wifiManager, checker, reconnectManager, powerNotifier, logger, clock))
            {
                int delay1 = await service.RunSingleCycleAsync(CancellationToken.None);
                int delay2 = await service.RunSingleCycleAsync(CancellationToken.None);
                int delay3 = await service.RunSingleCycleAsync(CancellationToken.None);
                int delay4 = await service.RunSingleCycleAsync(CancellationToken.None);

                Assert.Equal(5, delay1);
                Assert.Equal(10, delay2);
                Assert.Equal(20, delay3);
                Assert.Equal(30, delay4);
                Assert.Equal(4, service.ConsecutiveReconnectFailures);
                Assert.Contains(logger.Entries, e => e.Level == LogLevel.Critical && e.EventType == WatchdogEventType.ReconnectFailed);
            }
        }

        [Fact]
        public async Task RunSingleCycleAsync_GatewayUnreachable_LogsAnomalyAndDoesNotReconnectWifi()
        {
            // AT-07：Wi-Fi 已连接但网关不可达 -> 识别为网络异常，严禁误判为无线断开或触发重连。
            FakeSystemClock clock = new FakeSystemClock();
            FakeWatchdogLogger logger = new FakeWatchdogLogger();
            FakeWifiManager wifiManager = new FakeWifiManager();
            FakeConnectivityChecker checker = new FakeConnectivityChecker();
            FakePowerNotifier powerNotifier = new FakePowerNotifier();
            WatchdogConfig config = CreateStandardConfig();

            checker.NextResult = new ConnectivityCheckResult
            {
                HealthStatus = ConnectivityHealthStatus.GatewayUnreachable,
                HasValidIpv4 = true,
                Ipv4Address = "192.168.1.50",
                GatewayChecked = true,
                GatewayReachable = false,
                Summary = "L3 异常：默认网关不可达"
            };

            using (WifiReconnectManager reconnectManager = new WifiReconnectManager(wifiManager, logger, clock))
            using (WifiMonitorService service = new WifiMonitorService(
                config, wifiManager, checker, reconnectManager, powerNotifier, logger, clock))
            {
                int nextDelay = await service.RunSingleCycleAsync(CancellationToken.None);

                Assert.Equal(5, nextDelay);
                Assert.Equal(0, wifiManager.ConnectCallCount);
                Assert.Equal(ConnectivityHealthStatus.GatewayUnreachable, service.LastHealthStatus);
                Assert.Contains(logger.Entries, e => e.EventType == WatchdogEventType.NetworkAnomaly && e.Message.Contains("不触发 Wi-Fi 重连"));
            }
        }

        [Fact]
        public async Task RunSingleCycleAsync_ConnectedToOtherSsid_RespectsSwitchPolicy()
        {
            // 需求 4.3 第 9 条：连着其他 Wi-Fi 时默认不强行切换。
            FakeSystemClock clock = new FakeSystemClock();
            FakeWatchdogLogger logger = new FakeWatchdogLogger();
            FakeWifiManager wifiManager = new FakeWifiManager();
            FakeConnectivityChecker checker = new FakeConnectivityChecker();
            FakePowerNotifier powerNotifier = new FakePowerNotifier();
            WatchdogConfig config = CreateStandardConfig();
            config.SwitchToTargetIfConnectedOther = false;

            wifiManager.DefaultStatus = new WifiSnapshot
            {
                State = WifiConnectionState.Connected,
                InterfaceName = "WLAN",
                CurrentSsid = "BackupHotspot"
            };

            using (WifiReconnectManager reconnectManager = new WifiReconnectManager(wifiManager, logger, clock))
            using (WifiMonitorService service = new WifiMonitorService(
                config, wifiManager, checker, reconnectManager, powerNotifier, logger, clock))
            {
                await service.RunSingleCycleAsync(CancellationToken.None);
                Assert.Equal(0, wifiManager.ConnectCallCount);
            }
        }

        [Fact]
        public async Task RunSingleCycleAsync_AdapterDisabled_DoesNotEnableWithoutAuthorization()
        {
            // AT-08：网卡被禁用时，未经授权绝不自动启用，仅记录异常并退避复查。
            FakeSystemClock clock = new FakeSystemClock();
            FakeWatchdogLogger logger = new FakeWatchdogLogger();
            FakeWifiManager wifiManager = new FakeWifiManager { IsAdmin = true };
            FakeConnectivityChecker checker = new FakeConnectivityChecker();
            FakePowerNotifier powerNotifier = new FakePowerNotifier();
            WatchdogConfig config = CreateStandardConfig();
            config.EnableDisabledAdapter = false;

            wifiManager.DefaultStatus = new WifiSnapshot
            {
                State = WifiConnectionState.AdapterDisabled,
                InterfaceName = "WLAN",
                StatusReason = "无线网卡已被系统禁用"
            };

            using (WifiReconnectManager reconnectManager = new WifiReconnectManager(wifiManager, logger, clock))
            using (WifiMonitorService service = new WifiMonitorService(
                config, wifiManager, checker, reconnectManager, powerNotifier, logger, clock))
            {
                int delay = await service.RunSingleCycleAsync(CancellationToken.None);

                Assert.Equal(5, delay);
                Assert.Equal(MonitorState.AdapterFaulted, service.CurrentState);
                Assert.Equal(0, wifiManager.EnableAdapterCallCount);
                Assert.Contains(logger.Entries, e => e.EventType == WatchdogEventType.SystemAnomaly);
            }
        }

        [Fact]
        public async Task RunSingleCycleAsync_AdapterDisabledWithAuthAndAdmin_AttemptsEnable()
        {
            FakeSystemClock clock = new FakeSystemClock();
            FakeWatchdogLogger logger = new FakeWatchdogLogger();
            FakeWifiManager wifiManager = new FakeWifiManager { IsAdmin = true };
            FakeConnectivityChecker checker = new FakeConnectivityChecker();
            FakePowerNotifier powerNotifier = new FakePowerNotifier();
            WatchdogConfig config = CreateStandardConfig();
            config.EnableDisabledAdapter = true;

            wifiManager.DefaultStatus = new WifiSnapshot
            {
                State = WifiConnectionState.AdapterDisabled,
                InterfaceName = "WLAN",
                StatusReason = "无线网卡已被系统禁用"
            };

            using (WifiReconnectManager reconnectManager = new WifiReconnectManager(wifiManager, logger, clock))
            using (WifiMonitorService service = new WifiMonitorService(
                config, wifiManager, checker, reconnectManager, powerNotifier, logger, clock))
            {
                int delay = await service.RunSingleCycleAsync(CancellationToken.None);

                Assert.Equal(5, delay);
                Assert.Equal(1, wifiManager.EnableAdapterCallCount);
            }
        }

        [Fact]
        public async Task RunAsync_SingleCycleThrowsException_RecoversAndContinuesWithoutCrashing()
        {
            // AT-10：单次检查抛出异常不导致监控进程退出，后续周期可恢复正常。
            FakeSystemClock clock = new FakeSystemClock();
            FakeWatchdogLogger logger = new FakeWatchdogLogger();
            FakeWifiManager wifiManager = new FakeWifiManager();
            FakeConnectivityChecker checker = new FakeConnectivityChecker();
            FakePowerNotifier powerNotifier = new FakePowerNotifier();
            WatchdogConfig config = CreateStandardConfig();

            using (CancellationTokenSource cts = new CancellationTokenSource())
            {
                int callCount = 0;
                wifiManager.StatusFactory = () =>
                {
                    callCount++;
                    if (callCount == 1)
                    {
                        throw new InvalidOperationException("模拟临时 WLAN 驱动接口异常");
                    }

                    // 第 2 次巡检恢复正常后结束循环验证。
                    cts.Cancel();
                    return new WifiSnapshot
                    {
                        State = WifiConnectionState.Connected,
                        InterfaceName = "WLAN",
                        CurrentSsid = "OfficeWiFi"
                    };
                };

                using (WifiReconnectManager reconnectManager = new WifiReconnectManager(wifiManager, logger, clock))
                using (WifiMonitorService service = new WifiMonitorService(
                    config, wifiManager, checker, reconnectManager, powerNotifier, logger, clock))
                {
                    await service.RunAsync(cts.Token);

                    Assert.True(callCount >= 2);
                    Assert.Contains(logger.Entries, e => e.Level == LogLevel.Error && e.EventType == WatchdogEventType.SystemAnomaly);
                }
            }
        }

        [Fact]
        public async Task RunAsync_PowerResumeAndSessionLock_LogsAndTriggersRecheck()
        {
            // AT-03 & AT-09：锁屏持续运行，睡眠恢复后唤醒复检。
            FakeSystemClock clock = new FakeSystemClock();
            FakeWatchdogLogger logger = new FakeWatchdogLogger();
            FakeWifiManager wifiManager = new FakeWifiManager();
            FakeConnectivityChecker checker = new FakeConnectivityChecker();
            FakePowerNotifier powerNotifier = new FakePowerNotifier();
            WatchdogConfig config = CreateStandardConfig();

            using (CancellationTokenSource cts = new CancellationTokenSource())
            {
                int cycle = 0;
                clock.OnDelayHook = ms =>
                {
                    if (cycle == 1)
                    {
                        powerNotifier.PublishExternalEvent(SystemPowerEventKind.SessionLocked, "Win+L 锁屏");
                        powerNotifier.PublishExternalEvent(SystemPowerEventKind.Resumed, "系统睡眠唤醒");
                    }
                    else if (cycle >= 2)
                    {
                        cts.Cancel();
                    }
                };

                wifiManager.StatusFactory = () =>
                {
                    cycle++;
                    return new WifiSnapshot
                    {
                        State = WifiConnectionState.Connected,
                        InterfaceName = "WLAN",
                        CurrentSsid = "OfficeWiFi"
                    };
                };

                using (WifiReconnectManager reconnectManager = new WifiReconnectManager(wifiManager, logger, clock))
                using (WifiMonitorService service = new WifiMonitorService(
                    config, wifiManager, checker, reconnectManager, powerNotifier, logger, clock))
                {
                    await service.RunAsync(cts.Token);

                    Assert.True(powerNotifier.Started);
                    Assert.True(cycle >= 2);
                    Assert.Contains(logger.Entries, e => e.EventType == WatchdogEventType.PowerEvent && e.Message.Contains("SessionLocked"));
                    Assert.Contains(logger.Entries, e => e.EventType == WatchdogEventType.PowerEvent && e.Message.Contains("Resumed"));
                }
            }
        }

        [Fact]
        public async Task SingleInstanceGuard_PreventsDuplicateAcquireUntilDisposed()
        {
            // AT-11：防重复启动多个实例。注意 Win32 Mutex 对同一线程可重入，因此需在另一线程模拟第二实例。
            string uniqueName = "WiFiWatchdog_TestMutex_" + Guid.NewGuid().ToString("N");
            using (SingleInstanceGuard guard1 = new SingleInstanceGuard(uniqueName))
            using (SingleInstanceGuard guard2 = new SingleInstanceGuard(uniqueName))
            {
                Assert.True(guard1.TryAcquire());

                bool secondAcquireWhileHeld = await Task.Run(() => guard2.TryAcquire());
                Assert.False(secondAcquireWhileHeld);

                guard1.Dispose();

                bool secondAcquireAfterRelease = await Task.Run(() => guard2.TryAcquire());
                Assert.True(secondAcquireAfterRelease);
            }
        }
    }
}
