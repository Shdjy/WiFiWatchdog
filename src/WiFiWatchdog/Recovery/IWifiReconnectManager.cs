using System.Threading;
using System.Threading.Tasks;
using wifiwatchdog.configuration;

namespace wifiwatchdog.recovery
{
    /// <summary>
    /// Wi-Fi 自动重连管理抽象接口，提供并发保护、连接验证、稳定期确认与退避间隔计算。
    /// </summary>
    public interface IWifiReconnectManager
    {
        /// <summary>
        /// 获取当前是否正在执行重连任务。
        /// </summary>
        bool IsReconnecting { get; }

        /// <summary>
        /// 执行单次完整的自动重连尝试：提交连接 -> 规定时间内持续验证结果 -> 恢复稳定期确认。
        /// 保证同一时间只有一个恢复流程在执行。
        /// </summary>
        /// <param name="config">当前生效配置。</param>
        /// <param name="attemptNumber">当前连续尝试序号（从 1 开始）。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>单次重连执行结果。</returns>
        Task<ReconnectOutcome> ExecuteReconnectAttemptAsync(
            WatchdogConfig config,
            int attemptNumber,
            CancellationToken cancellationToken);

        /// <summary>
        /// 根据连续失败次数与重试间隔列表计算下一次等待重试的秒数。
        /// </summary>
        /// <param name="config">当前生效配置。</param>
        /// <param name="consecutiveFailures">累计连续失败次数（>= 1）。</param>
        /// <returns>等待秒数。</returns>
        int GetRetryDelaySeconds(WatchdogConfig config, int consecutiveFailures);
    }
}
