using System;
using System.Threading;
using System.Threading.Tasks;
using wifiwatchdog.common;

namespace wifiwatchdog.tests.fakes
{
    /// <summary>
    /// 确定性可控虚拟时钟：推进时间时不阻塞线程，便于验证超时、退避、跨日日志与睡眠时间跳变。
    /// </summary>
    internal sealed class FakeSystemClock : ISystemClock
    {
        private DateTime m_nowLocal;
        private DateTime m_utcNow;
        private long m_elapsedMs;
        private int m_delayCallCount;
        private long m_totalDelayedMs;
        private Action<int> m_onDelayHook;

        public FakeSystemClock(DateTime? initialLocalTime = null)
        {
            DateTime init = initialLocalTime ?? new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Local);
            m_nowLocal = init;
            m_utcNow = init.ToUniversalTime();
            m_elapsedMs = 1000;
        }

        public DateTime NowLocal
        {
            get
            {
                return m_nowLocal;
            }
        }

        public DateTime UtcNow
        {
            get
            {
                return m_utcNow;
            }
        }

        public int DelayCallCount
        {
            get
            {
                return m_delayCallCount;
            }
        }

        public long TotalDelayedMs
        {
            get
            {
                return m_totalDelayedMs;
            }
        }

        public Action<int> OnDelayHook
        {
            get
            {
                return m_onDelayHook;
            }
            set
            {
                m_onDelayHook = value;
            }
        }

        public void AdvanceMilliseconds(long milliseconds)
        {
            m_elapsedMs += milliseconds;
            m_nowLocal = m_nowLocal.AddMilliseconds(milliseconds);
            m_utcNow = m_utcNow.AddMilliseconds(milliseconds);
        }

        public void AdvanceUtcOnly(long milliseconds)
        {
            m_utcNow = m_utcNow.AddMilliseconds(milliseconds);
            m_nowLocal = m_nowLocal.AddMilliseconds(milliseconds);
        }

        public long GetElapsedMilliseconds()
        {
            return m_elapsedMs;
        }

        public Task DelayAsync(int milliseconds, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            m_delayCallCount++;

            if (milliseconds > 0)
            {
                m_totalDelayedMs += milliseconds;
                AdvanceMilliseconds(milliseconds);
            }

            if (m_onDelayHook != null)
            {
                m_onDelayHook(milliseconds);
            }

            return Task.CompletedTask;
        }
    }
}
