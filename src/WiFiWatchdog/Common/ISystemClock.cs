using System;
using System.Threading;
using System.Threading.Tasks;

namespace wifiwatchdog.common
{
    /// <summary>
    /// 系统时钟与异步延迟抽象接口，用于解耦时间获取与等待逻辑以支持高精度单元测试。
    /// </summary>
    public interface ISystemClock
    {
        /// <summary>
        /// 获取当前本地时间。
        /// </summary>
        DateTime NowLocal { get; }

        /// <summary>
        /// 获取当前 UTC 时间。
        /// </summary>
        DateTime UtcNow { get; }

        /// <summary>
        /// 获取单调递增的运行毫秒计数，用于测量耗时。
        /// </summary>
        /// <returns>单调毫秒时间戳。</returns>
        long GetElapsedMilliseconds();

        /// <summary>
        /// 异步等待指定毫秒数，并支持通过取消令牌提前终止等待。
        /// </summary>
        /// <param name="milliseconds">等待毫秒数，必须大于或等于 0。</param>
        /// <param name="cancellationToken">用于取消等待的令牌。</param>
        /// <returns>表示异步等待操作的任务。</returns>
        Task DelayAsync(int milliseconds, CancellationToken cancellationToken);
    }
}
