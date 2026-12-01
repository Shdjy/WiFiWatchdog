using System.Threading;
using System.Threading.Tasks;

namespace wifiwatchdog.common
{
    /// <summary>
    /// 外部命令执行结果。
    /// </summary>
    public sealed class CommandExecutionResult
    {
        private readonly bool m_timedOut;
        private readonly int m_exitCode;
        private readonly string m_standardOutput;
        private readonly string m_standardError;

        /// <summary>
        /// 初始化 <see cref="CommandExecutionResult"/> 实例。
        /// </summary>
        /// <param name="timedOut">是否发生超时。</param>
        /// <param name="exitCode">进程退出码。</param>
        /// <param name="standardOutput">标准输出内容。</param>
        /// <param name="standardError">标准错误内容。</param>
        public CommandExecutionResult(bool timedOut, int exitCode, string standardOutput, string standardError)
        {
            m_timedOut = timedOut;
            m_exitCode = exitCode;
            m_standardOutput = standardOutput ?? string.Empty;
            m_standardError = standardError ?? string.Empty;
        }

        /// <summary>
        /// 获取命令是否因超时被强行中止。
        /// </summary>
        public bool TimedOut
        {
            get
            {
                return m_timedOut;
            }
        }

        /// <summary>
        /// 获取进程退出码。
        /// </summary>
        public int ExitCode
        {
            get
            {
                return m_exitCode;
            }
        }

        /// <summary>
        /// 获取标准输出文本。
        /// </summary>
        public string StandardOutput
        {
            get
            {
                return m_standardOutput;
            }
        }

        /// <summary>
        /// 获取标准错误文本。
        /// </summary>
        public string StandardError
        {
            get
            {
                return m_standardError;
            }
        }
    }

    /// <summary>
    /// 受控外部进程命令执行抽象接口，确保所有外部调用均具备超时与取消保护。
    /// </summary>
    public interface ICommandRunner
    {
        /// <summary>
        /// 异步执行外部命令并限制最大执行时间。
        /// </summary>
        /// <param name="fileName">可执行文件路径或系统命令名。</param>
        /// <param name="arguments">命令行参数字符串。</param>
        /// <param name="timeoutMilliseconds">最大允许等待时间（毫秒）。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>包含退出码、超时状态及输出的执行结果。</returns>
        Task<CommandExecutionResult> RunAsync(
            string fileName,
            string arguments,
            int timeoutMilliseconds,
            CancellationToken cancellationToken);
    }
}
