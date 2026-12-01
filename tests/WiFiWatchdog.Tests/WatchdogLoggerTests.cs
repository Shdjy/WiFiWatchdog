using System;
using System.IO;
using wifiwatchdog.logging;
using wifiwatchdog.tests.fakes;
using Xunit;

namespace wifiwatchdog.tests
{
    public sealed class WatchdogLoggerTests : IDisposable
    {
        private readonly string m_tempDir;

        public WatchdogLoggerTests()
        {
            m_tempDir = Path.Combine(Path.GetTempPath(), "WiFiWatchdogLoggerTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(m_tempDir);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(m_tempDir))
                {
                    Directory.Delete(m_tempDir, true);
                }
            }
            catch (Exception)
            {
            }
        }

        [Fact]
        public void Log_WritesMillisecondsTimestampAndAppendsWithoutOverwriting()
        {
            DateTime fixedTime = new DateTime(2026, 12, 1, 14, 5, 9, 123, DateTimeKind.Local);
            FakeSystemClock clock = new FakeSystemClock(fixedTime);

            using (WatchdogLogger logger = new WatchdogLogger(m_tempDir, 7, false, clock))
            {
                logger.Info("TestModule", WatchdogEventType.AppStart, "First message");
                logger.Flush();
            }

            using (WatchdogLogger logger2 = new WatchdogLogger(m_tempDir, 7, false, clock))
            {
                logger2.Warning("TestModule", WatchdogEventType.WifiDisconnected, "Second message");
                logger2.Flush();
            }

            string logFile = Path.Combine(m_tempDir, "WiFiWatchdog-2026-12-01.log");
            Assert.True(File.Exists(logFile));

            string[] lines = File.ReadAllLines(logFile);
            Assert.Equal(2, lines.Length);
            Assert.Contains("[2026-12-01 14:05:09.123]", lines[0]);
            Assert.Contains("[INFO] [TestModule] [AppStart] First message", lines[0]);
            Assert.Contains("[WARNING] [TestModule] [WifiDisconnected] Second message", lines[1]);
        }

        [Fact]
        public void CleanupExpiredLogs_DeletesOlderThanRetentionDaysAndKeepsRecentFiles()
        {
            // 测试 AT-12：日志保留策略。当前为 2026-12-10，保留 7 天应保留 12-04 ~ 12-10，清理 12-03 及更早文件。
            DateTime today = new DateTime(2026, 12, 10, 9, 0, 0, DateTimeKind.Local);
            FakeSystemClock clock = new FakeSystemClock(today);

            string expiredFile1 = Path.Combine(m_tempDir, "WiFiWatchdog-2026-12-01.log");
            string expiredFile2 = Path.Combine(m_tempDir, "WiFiWatchdog-2026-12-03.log");
            string boundaryKeepFile = Path.Combine(m_tempDir, "WiFiWatchdog-2026-12-04.log");
            string recentFile = Path.Combine(m_tempDir, "WiFiWatchdog-2026-12-09.log");

            File.WriteAllText(expiredFile1, "old1");
            File.WriteAllText(expiredFile2, "old2");
            File.WriteAllText(boundaryKeepFile, "keep1");
            File.WriteAllText(recentFile, "keep2");

            using (WatchdogLogger logger = new WatchdogLogger(m_tempDir, 7, false, clock))
            {
                logger.Info("TestModule", WatchdogEventType.MonitorInfo, "Trigger daily rotation cleanup");
                logger.Flush();
            }

            Assert.False(File.Exists(expiredFile1));
            Assert.False(File.Exists(expiredFile2));
            Assert.True(File.Exists(boundaryKeepFile));
            Assert.True(File.Exists(recentFile));
            Assert.True(File.Exists(Path.Combine(m_tempDir, "WiFiWatchdog-2026-12-10.log")));
        }

        [Fact]
        public void Log_UnwritableDirectory_DoesNotThrowExceptionToCaller()
        {
            // 用已存在普通文件路径充当日志目录，以及含非法字符路径，验证日志模块不抛出异常。
            string blockingFile = Path.Combine(m_tempDir, "blocking_file.txt");
            File.WriteAllText(blockingFile, "lock");

            using (WatchdogLogger logger1 = new WatchdogLogger(blockingFile, 7, false))
            {
                logger1.Error("TestModule", WatchdogEventType.SystemAnomaly, "Should not throw on blocked dir");
                logger1.Flush(300);
            }

            string invalidDir = m_tempDir + "\\bad<>path|dir";
            using (WatchdogLogger logger2 = new WatchdogLogger(invalidDir, 7, false))
            {
                logger2.Error("TestModule", WatchdogEventType.SystemAnomaly, "Should not throw on invalid chars");
                logger2.Flush(300);
            }
        }
    }
}
