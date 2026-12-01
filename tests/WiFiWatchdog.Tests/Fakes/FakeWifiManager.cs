using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using wifiwatchdog.network;

namespace wifiwatchdog.tests.fakes
{
    /// <summary>
    /// 无线网卡管理器替身，支持注入状态序列、异常模拟、连接结果控制与事件发射。
    /// </summary>
    internal sealed class FakeWifiManager : IWifiManager
    {
        private readonly Queue<WifiSnapshot> m_statusQueue = new Queue<WifiSnapshot>();
        private readonly List<string> m_savedProfiles = new List<string>();

        private WifiSnapshot m_defaultStatus;
        private Func<WifiSnapshot> m_statusFactory;
        private Func<string, string, bool, bool, Task<WifiConnectResult>> m_connectHandler;
        private bool m_isAdmin;
        private int m_connectCallCount;
        private int m_enableAdapterCallCount;
        private WifiConnectResult m_enableAdapterResult;

        public FakeWifiManager()
        {
            m_defaultStatus = new WifiSnapshot
            {
                State = WifiConnectionState.Connected,
                InterfaceName = "WLAN",
                InterfaceGuid = Guid.NewGuid(),
                CurrentSsid = "OfficeWiFi",
                SignalQuality = 90
            };
            m_enableAdapterResult = new WifiConnectResult(true, 0, string.Empty, string.Empty, "Enabled");
        }

        public event EventHandler<WifiStateChangedEventArgs> WifiStateChanged;

        public WifiSnapshot DefaultStatus
        {
            get { return m_defaultStatus; }
            set { m_defaultStatus = value; }
        }

        public Func<WifiSnapshot> StatusFactory
        {
            get { return m_statusFactory; }
            set { m_statusFactory = value; }
        }

        public Func<string, string, bool, bool, Task<WifiConnectResult>> ConnectHandler
        {
            get { return m_connectHandler; }
            set { m_connectHandler = value; }
        }

        public bool IsAdmin
        {
            get { return m_isAdmin; }
            set { m_isAdmin = value; }
        }

        public int ConnectCallCount
        {
            get { return m_connectCallCount; }
        }

        public int EnableAdapterCallCount
        {
            get { return m_enableAdapterCallCount; }
        }

        public WifiConnectResult EnableAdapterResult
        {
            get { return m_enableAdapterResult; }
            set { m_enableAdapterResult = value; }
        }

        public void EnqueueStatus(params WifiSnapshot[] snapshots)
        {
            foreach (WifiSnapshot snapshot in snapshots)
            {
                m_statusQueue.Enqueue(snapshot);
            }
        }

        public void RaiseWifiStateChanged(WifiStateChangedEventArgs args)
        {
            EventHandler<WifiStateChangedEventArgs> handler = WifiStateChanged;
            if (handler != null)
            {
                handler(this, args);
            }
        }

        public IReadOnlyList<WifiInterfaceInfo> ListInterfaces()
        {
            return new List<WifiInterfaceInfo>();
        }

        public WifiSnapshot GetStatus(string interfaceName)
        {
            if (m_statusQueue.Count > 0)
            {
                return m_statusQueue.Dequeue();
            }

            if (m_statusFactory != null)
            {
                return m_statusFactory();
            }

            return m_defaultStatus;
        }

        public IReadOnlyList<string> GetSavedProfiles(string interfaceName)
        {
            return m_savedProfiles.AsReadOnly();
        }

        public Task<WifiConnectResult> ConnectAsync(
            string interfaceName,
            string targetSsid,
            bool allowAnySavedProfile,
            bool allowNetshFallback,
            CancellationToken cancellationToken)
        {
            m_connectCallCount++;
            if (m_connectHandler != null)
            {
                return m_connectHandler(interfaceName, targetSsid, allowAnySavedProfile, allowNetshFallback);
            }

            return Task.FromResult(new WifiConnectResult(true, 0, targetSsid, targetSsid, "Accepted"));
        }

        public Task<WifiConnectResult> TryEnableAdapterAsync(string interfaceName, CancellationToken cancellationToken)
        {
            m_enableAdapterCallCount++;
            return Task.FromResult(m_enableAdapterResult);
        }

        public bool IsRunningAsAdministrator()
        {
            return m_isAdmin;
        }
    }
}
