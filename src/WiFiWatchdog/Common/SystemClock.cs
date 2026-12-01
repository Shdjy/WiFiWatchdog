using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace wifiwatchdog.common
{
    /// <summary>
    /// 基于系统时钟与高分辨率计时器的默认时钟实现。
    /// </summary>
    public sealed class SystemClock : ISystemClock
    {
        private readonly Stopwatch m_stopwatch;

        /// <summary>
        /// 初始化 <see cref="SystemClock"/> 实例并启动内部单调计时器。
        /// </summary>
        public SystemClock()
        {
            m_stopwatch = Stopwatch.StartNew();
        }

        /// <summary>
        /// 获取当前本地时间。
        /// </summary>
        public DateTime NowLocal
        {
            get
            {
                return DateTime.Now;
            }
        }

        /// <summary>
        /// 获取当前 UTC 时间。
        /// </summary>
        public DateTime UtcNow
        {
            get
            {
                return DateTime.UtcNow;
            }
        }

        /// <summary>
        /// 获取自实例创建以来的单调递增毫秒数。
        /// </summary>
        /// <returns>单调递增毫秒数。</returns>
        public long GetElapsedMilliseconds()
        {
            return m_stopwatch.ElapsedMilliseconds;
        }

        /// <summary>
        /// 异步等待指定毫秒数。
        /// </summary>
        /// <param name="milliseconds">等待时长（毫秒）。小于或等于 0 时立即返回已完成的任务。</param>
        /// <param name="cancellationToken">用于中止等待的取消令牌。</param>
        /// <returns>异步等待任务。</returns>
        public Task DelayAsync(int milliseconds, CancellationToken cancellationToken)
        {
            if (milliseconds <= 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            }

            return Task.Delay(milliseconds, cancellationToken);
        }
    }
}
