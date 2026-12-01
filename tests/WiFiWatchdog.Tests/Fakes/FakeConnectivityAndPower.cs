using System;
using System.Threading;
using System.Threading.Tasks;
using wifiwatchdog.configuration;
using wifiwatchdog.monitoring;
using wifiwatchdog.network;

namespace wifiwatchdog.tests.fakes
{
    /// <summary>
    /// 分层连通性检测器替身。
    /// </summary>
    internal sealed class FakeConnectivityChecker : INetworkConnectivityChecker
    {
        private ConnectivityCheckResult m_nextResult;
        private int m_checkCallCount;
        private int m_renewIpCallCount;
        private bool m_renewIpSucceeded = true;

        public FakeConnectivityChecker()
        {
            m_nextResult = new ConnectivityCheckResult
            {
                HealthStatus = ConnectivityHealthStatus.Healthy,
                HasValidIpv4 = true,
                Ipv4Address = "192.168.1.100",
                Summary = "Healthy"
            };
        }

        public ConnectivityCheckResult NextResult
        {
            get { return m_nextResult; }
            set { m_nextResult = value; }
        }

        public int CheckCallCount
        {
            get { return m_checkCallCount; }
        }

        public int RenewIpCallCount
        {
            get { return m_renewIpCallCount; }
        }

        public bool RenewIpSucceeded
        {
            get { return m_renewIpSucceeded; }
            set { m_renewIpSucceeded = value; }
        }

        public Task<ConnectivityCheckResult> CheckAsync(
            WifiSnapshot snapshot,
            WatchdogConfig config,
            bool checkGatewayNow,
            bool checkExternalNow,
            CancellationToken cancellationToken)
        {
            m_checkCallCount++;
            return Task.FromResult(m_nextResult);
        }

        public Task<bool> TryRenewIpAsync(string interfaceName, CancellationToken cancellationToken)
        {
            m_renewIpCallCount++;
            return Task.FromResult(m_renewIpSucceeded);
        }
    }

    /// <summary>
    /// 电源与会话事件通知器替身。
    /// </summary>
    internal sealed class FakePowerNotifier : ISystemPowerNotifier
    {
        private bool m_started;

        public event EventHandler<SystemPowerEventArgs> PowerEventOccurred;

        public bool Started
        {
            get { return m_started; }
        }

        public void Start()
        {
            m_started = true;
        }

        public void PublishExternalEvent(SystemPowerEventKind eventKind, string detail)
        {
            EventHandler<SystemPowerEventArgs> handler = PowerEventOccurred;
            if (handler != null)
            {
                handler(this, new SystemPowerEventArgs(eventKind, detail));
            }
        }

        public void Dispose()
        {
        }
    }
}
