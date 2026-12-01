using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using wifiwatchdog.common;
using wifiwatchdog.configuration;
using wifiwatchdog.network;
using Xunit;

namespace wifiwatchdog.tests
{
    public sealed class NetworkConnectivityCheckerTests
    {
        [Theory]
        [InlineData("192.168.1.50", true)]
        [InlineData("10.0.0.15", true)]
        [InlineData("172.16.5.20", true)]
        [InlineData("169.254.10.20", false)]
        [InlineData("127.0.0.1", false)]
        [InlineData("0.0.0.0", false)]
        [InlineData("", false)]
        [InlineData("not-an-ip", false)]
        public void IsValidNonApipaIpv4_FiltersInvalidAndApipaAddresses(string ip, bool expected)
        {
            Assert.Equal(expected, NetworkConnectivityChecker.IsValidNonApipaIpv4(ip));
        }

        [Fact]
        public async Task CheckAsync_DisconnectedWifi_ReturnsWifiNotConnected()
        {
            NetworkConnectivityChecker checker = new NetworkConnectivityChecker(
                new ProcessCommandRunner(),
                (guid, name) => new NetworkConnectivityChecker.InterfaceIpSnapshot(),
                (host, timeout, ct) => Task.FromResult(new NetworkConnectivityChecker.PingOutcome(true, 1)));

            WifiSnapshot snapshot = new WifiSnapshot { State = WifiConnectionState.Disconnected };
            ConnectivityCheckResult result = await checker.CheckAsync(snapshot, new WatchdogConfig(), true, false, CancellationToken.None);

            Assert.Equal(ConnectivityHealthStatus.WifiNotConnected, result.HealthStatus);
        }

        [Fact]
        public async Task CheckAsync_ApipaIpAddress_ReturnsMissingValidIpOrGateway()
        {
            NetworkConnectivityChecker checker = new NetworkConnectivityChecker(
                new ProcessCommandRunner(),
                (guid, name) => new NetworkConnectivityChecker.InterfaceIpSnapshot
                {
                    Found = true,
                    Ipv4Address = "169.254.12.34",
                    GatewayAddresses = new List<string> { "192.168.1.1" }
                },
                (host, timeout, ct) => Task.FromResult(new NetworkConnectivityChecker.PingOutcome(true, 2)));

            WifiSnapshot snapshot = new WifiSnapshot
            {
                State = WifiConnectionState.Connected,
                CurrentSsid = "OfficeWiFi"
            };

            ConnectivityCheckResult result = await checker.CheckAsync(snapshot, new WatchdogConfig(), true, false, CancellationToken.None);

            Assert.Equal(ConnectivityHealthStatus.MissingValidIpOrGateway, result.HealthStatus);
            Assert.False(result.HasValidIpv4);
        }

        [Fact]
        public async Task CheckAsync_GatewayUnreachable_ReturnsGatewayUnreachable()
        {
            NetworkConnectivityChecker checker = new NetworkConnectivityChecker(
                new ProcessCommandRunner(),
                (guid, name) => new NetworkConnectivityChecker.InterfaceIpSnapshot
                {
                    Found = true,
                    Ipv4Address = "192.168.1.100",
                    GatewayAddresses = new List<string> { "192.168.1.1" }
                },
                (host, timeout, ct) => Task.FromResult(new NetworkConnectivityChecker.PingOutcome(false, 0)));

            WifiSnapshot snapshot = new WifiSnapshot
            {
                State = WifiConnectionState.Connected,
                CurrentSsid = "OfficeWiFi"
            };

            WatchdogConfig config = new WatchdogConfig { GatewayCheckEnabled = true };
            ConnectivityCheckResult result = await checker.CheckAsync(snapshot, config, true, false, CancellationToken.None);

            Assert.Equal(ConnectivityHealthStatus.GatewayUnreachable, result.HealthStatus);
            Assert.True(result.GatewayChecked);
            Assert.False(result.GatewayReachable);
        }

        [Fact]
        public async Task CheckAsync_GatewayReachableButExternalUnreachable_ReturnsExternalUnreachable()
        {
            NetworkConnectivityChecker checker = new NetworkConnectivityChecker(
                new ProcessCommandRunner(),
                (guid, name) => new NetworkConnectivityChecker.InterfaceIpSnapshot
                {
                    Found = true,
                    Ipv4Address = "192.168.1.100",
                    GatewayAddresses = new List<string> { "192.168.1.1" }
                },
                (host, timeout, ct) =>
                {
                    bool ok = string.Equals(host, "192.168.1.1", StringComparison.Ordinal);
                    return Task.FromResult(new NetworkConnectivityChecker.PingOutcome(ok, ok ? 3 : 0));
                });

            WifiSnapshot snapshot = new WifiSnapshot
            {
                State = WifiConnectionState.Connected,
                CurrentSsid = "OfficeWiFi"
            };

            WatchdogConfig config = new WatchdogConfig
            {
                GatewayCheckEnabled = true,
                ExternalCheckEnabled = true,
                ExternalCheckTargets = new List<string> { "223.5.5.5", "8.8.8.8" }
            };

            ConnectivityCheckResult result = await checker.CheckAsync(snapshot, config, true, true, CancellationToken.None);

            Assert.Equal(ConnectivityHealthStatus.ExternalUnreachable, result.HealthStatus);
            Assert.True(result.GatewayReachable);
            Assert.True(result.ExternalChecked);
            Assert.False(result.ExternalReachable);
        }

        [Fact]
        public async Task CheckAsync_SecondExternalTargetReachable_ReturnsHealthy()
        {
            NetworkConnectivityChecker checker = new NetworkConnectivityChecker(
                new ProcessCommandRunner(),
                (guid, name) => new NetworkConnectivityChecker.InterfaceIpSnapshot
                {
                    Found = true,
                    Ipv4Address = "192.168.1.100",
                    GatewayAddresses = new List<string> { "192.168.1.1" }
                },
                (host, timeout, ct) =>
                {
                    bool ok = host == "192.168.1.1" || host == "8.8.8.8";
                    return Task.FromResult(new NetworkConnectivityChecker.PingOutcome(ok, ok ? 15 : 0));
                });

            WifiSnapshot snapshot = new WifiSnapshot
            {
                State = WifiConnectionState.Connected,
                CurrentSsid = "OfficeWiFi"
            };

            WatchdogConfig config = new WatchdogConfig
            {
                GatewayCheckEnabled = true,
                ExternalCheckEnabled = true,
                ExternalCheckTargets = new List<string> { "223.5.5.5", "8.8.8.8" }
            };

            ConnectivityCheckResult result = await checker.CheckAsync(snapshot, config, true, true, CancellationToken.None);

            Assert.Equal(ConnectivityHealthStatus.Healthy, result.HealthStatus);
            Assert.Equal("8.8.8.8", result.ReachedExternalTarget);
        }
    }
}
