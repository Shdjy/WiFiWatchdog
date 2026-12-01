using System.Collections.Generic;
using System.IO;
using wifiwatchdog.configuration;
using Xunit;

namespace wifiwatchdog.tests
{
    public sealed class WatchdogConfigLoaderTests
    {
        [Fact]
        public void LoadFromJson_ValidConfig_ParsesAllPropertiesCorrectly()
        {
            const string kJson = @"{
  ""InterfaceName"": ""Wi-Fi"",
  ""TargetSSID"": ""OfficeWiFi"",
  ""AllowAnySavedProfile"": true,
  ""SwitchToTargetIfConnectedOther"": true,
  ""CheckIntervalSeconds"": 8,
  ""ConfirmDisconnectSeconds"": 4,
  ""ConnectTimeoutSeconds"": 20,
  ""RetryIntervalsSeconds"": [3, 6, 12],
  ""ConsecutiveFailureAlertThreshold"": 3,
  ""RecoveryStabilizationSeconds"": 12,
  ""AutoConnectEnabled"": true,
  ""AllowNetshFallback"": false,
  ""GatewayCheckEnabled"": true,
  ""GatewayCheckIntervalSeconds"": 25,
  ""PingTimeoutMs"": 1500,
  ""ExternalCheckEnabled"": true,
  ""ExternalCheckIntervalSeconds"": 60,
  ""ExternalCheckTimeoutMs"": 2500,
  ""ExternalCheckTargets"": [""1.1.1.1""],
  ""EnableDisabledAdapter"": true,
  ""RenewIpOnMissingIp"": true,
  ""LogDirectory"": ""custom_logs"",
  ""LogRetentionDays"": 14
}";

            WatchdogConfigLoader loader = new WatchdogConfigLoader();
            ConfigValidationResult result = loader.LoadFromJson(kJson, "memory.json");

            Assert.True(result.IsValid);
            Assert.True(result.LoadedFromFile);
            Assert.Equal("Wi-Fi", result.Config.InterfaceName);
            Assert.Equal("OfficeWiFi", result.Config.TargetSSID);
            Assert.True(result.Config.AllowAnySavedProfile);
            Assert.True(result.Config.SwitchToTargetIfConnectedOther);
            Assert.Equal(8, result.Config.CheckIntervalSeconds);
            Assert.Equal(4, result.Config.ConfirmDisconnectSeconds);
            Assert.Equal(20, result.Config.ConnectTimeoutSeconds);
            Assert.Equal(new List<int> { 3, 6, 12 }, result.Config.RetryIntervalsSeconds);
            Assert.Equal(3, result.Config.ConsecutiveFailureAlertThreshold);
            Assert.Equal(12, result.Config.RecoveryStabilizationSeconds);
            Assert.False(result.Config.AllowNetshFallback);
            Assert.Equal(25, result.Config.GatewayCheckIntervalSeconds);
            Assert.Equal(1500, result.Config.PingTimeoutMs);
            Assert.True(result.Config.ExternalCheckEnabled);
            Assert.Equal(new List<string> { "1.1.1.1" }, result.Config.ExternalCheckTargets);
            Assert.True(result.Config.EnableDisabledAdapter);
            Assert.True(result.Config.RenewIpOnMissingIp);
            Assert.Equal("custom_logs", result.Config.LogDirectory);
            Assert.Equal(14, result.Config.LogRetentionDays);
        }

        [Fact]
        public void LoadFromJson_OutOfRangeValues_FallbacksToSafeDefaultsAndRecordsErrors()
        {
            const string kJson = @"{
  ""TargetSSID"": ""TestNet"",
  ""CheckIntervalSeconds"": 0,
  ""ConfirmDisconnectSeconds"": -5,
  ""ConnectTimeoutSeconds"": 1,
  ""RetryIntervalsSeconds"": [-2, 0],
  ""LogRetentionDays"": 0,
  ""LogDirectory"": """"
}";

            WatchdogConfigLoader loader = new WatchdogConfigLoader();
            ConfigValidationResult result = loader.LoadFromJson(kJson);

            Assert.False(result.IsValid);
            Assert.NotEmpty(result.Errors);
            Assert.Equal(WatchdogConfig.kDefaultCheckIntervalSeconds, result.Config.CheckIntervalSeconds);
            Assert.Equal(WatchdogConfig.kDefaultConfirmDisconnectSeconds, result.Config.ConfirmDisconnectSeconds);
            Assert.Equal(WatchdogConfig.kDefaultConnectTimeoutSeconds, result.Config.ConnectTimeoutSeconds);
            Assert.Equal(new List<int> { 5, 10, 20, 30 }, result.Config.RetryIntervalsSeconds);
            Assert.Equal(WatchdogConfig.kDefaultLogRetentionDays, result.Config.LogRetentionDays);
            Assert.Equal(WatchdogConfig.kDefaultLogDirectory, result.Config.LogDirectory);
        }

        [Fact]
        public void LoadFromJson_CorruptedJson_DisablesAutoConnectSafely()
        {
            WatchdogConfigLoader loader = new WatchdogConfigLoader();
            ConfigValidationResult result = loader.LoadFromJson("{ invalid json content !!");

            Assert.False(result.IsValid);
            Assert.False(result.LoadedFromFile);
            Assert.False(result.Config.AutoConnectEnabled);
            Assert.NotEmpty(result.Errors);
        }

        [Fact]
        public void LoadFromJson_CsvRetryIntervalsString_SupportedWithWarning()
        {
            const string kJson = @"{
  ""TargetSSID"": ""OfficeWiFi"",
  ""RetryIntervalsSeconds"": ""5,10,20,30""
}";

            WatchdogConfigLoader loader = new WatchdogConfigLoader();
            ConfigValidationResult result = loader.LoadFromJson(kJson);

            Assert.True(result.IsValid);
            Assert.Equal(new List<int> { 5, 10, 20, 30 }, result.Config.RetryIntervalsSeconds);
            Assert.NotEmpty(result.Warnings);
        }

        [Fact]
        public void SerializeToFormattedJson_RoundTrip_PreservesAllFields()
        {
            WatchdogConfig original = new WatchdogConfig
            {
                InterfaceName = "WLAN",
                TargetSSID = "CorpNet",
                ExternalCheckEnabled = true,
                LogRetentionDays = 10
            };

            string json = WatchdogConfigLoader.SerializeToFormattedJson(original);
            WatchdogConfigLoader loader = new WatchdogConfigLoader();
            ConfigValidationResult reloaded = loader.LoadFromJson(json);

            Assert.True(reloaded.IsValid);
            Assert.Equal("WLAN", reloaded.Config.InterfaceName);
            Assert.Equal("CorpNet", reloaded.Config.TargetSSID);
            Assert.True(reloaded.Config.ExternalCheckEnabled);
            Assert.Equal(10, reloaded.Config.LogRetentionDays);
        }

        [Fact]
        public void Load_MissingExplicitPath_ReturnsValidationErrorWithoutThrowing()
        {
            string tempMissing = Path.Combine(Path.GetTempPath(), "nonexistent_watchdog_cfg_12345.json");
            WatchdogConfigLoader loader = new WatchdogConfigLoader();
            ConfigValidationResult result = loader.Load(tempMissing);

            Assert.False(result.IsValid);
            Assert.False(result.LoadedFromFile);
            Assert.NotEmpty(result.Errors);
        }
    }
}
