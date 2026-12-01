using System.Collections.Generic;
using wifiwatchdog.network;
using wifiwatchdog.tests.fakes;
using Xunit;

namespace wifiwatchdog.tests
{
    public sealed class NativeWifiIntegrationTests
    {
        [Fact]
        public void NativeWifiManager_ReadOnlyStatusAndInterfaceQuery_DoesNotThrow()
        {
            // 本机只读集成验证：确认 Native WLAN API P/Invoke 结构体偏移与本机无线接口读取无崩溃。
            FakeWatchdogLogger logger = new FakeWatchdogLogger();

            using (NativeWifiManager manager = new NativeWifiManager(logger))
            {
                IReadOnlyList<WifiInterfaceInfo> interfaces = manager.ListInterfaces();
                Assert.NotNull(interfaces);

                WifiSnapshot snapshot = manager.GetStatus(string.Empty);
                Assert.NotNull(snapshot);
                Assert.NotEqual(WifiConnectionState.Unknown, snapshot.State);

                if (interfaces.Count > 0)
                {
                    IReadOnlyList<string> profiles = manager.GetSavedProfiles(interfaces[0].InterfaceName);
                    Assert.NotNull(profiles);
                }
            }
        }
    }
}
