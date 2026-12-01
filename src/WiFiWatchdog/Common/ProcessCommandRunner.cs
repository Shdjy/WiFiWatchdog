using System;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace wifiwatchdog.common
{
    /// <summary>
    /// 基于 <see cref="Process"/> 的安全外部命令执行器，防止子进程无响应导致调用线程阻塞。
    /// </summary>
    public sealed class ProcessCommandRunner : ICommandRunner
    {
        private const int kMinTimeoutMs = 500;

        /// <summary>
        /// 异步执行指定命令并在超时或取消时强制终止子进程。
        /// </summary>
        /// <param name="fileName">可执行文件名。</param>
        /// <param name="arguments">命令行参数。</param>
        /// <param name="timeoutMilliseconds">超时毫秒数，最小值为 500 毫秒。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>命令执行结果。</returns>
        public async Task<CommandExecutionResult> RunAsync(
            string fileName,
            string arguments,
            int timeoutMilliseconds,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(fileName))
            {
                throw new ArgumentException("可执行文件名不能为空。", nameof(fileName));
            }

            int effectiveTimeoutMs = timeoutMilliseconds < kMinTimeoutMs ? kMinTimeoutMs : timeoutMilliseconds;

            ProcessStartInfo startInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments ?? string.Empty,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            using (Process process = new Process())
            {
                process.StartInfo = startInfo;
                process.EnableRaisingEvents = true;

                StringBuilder outputBuilder = new StringBuilder();
                StringBuilder errorBuilder = new StringBuilder();
                TaskCompletionSource<int> exitTcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);

                process.OutputDataReceived += (sender, eventArgs) =>
                {
                    if (eventArgs.Data != null)
                    {
                        outputBuilder.AppendLine(eventArgs.Data);
                    }
                };

                process.ErrorDataReceived += (sender, eventArgs) =>
                {
                    if (eventArgs.Data != null)
                    {
                        errorBuilder.AppendLine(eventArgs.Data);
                    }
                };

                process.Exited += (sender, eventArgs) =>
                {
                    try
                    {
                        exitTcs.TrySetResult(process.ExitCode);
                    }
                    catch (Exception)
                    {
                        exitTcs.TrySetResult(-1);
                    }
                };

                if (!process.Start())
                {
                    return new CommandExecutionResult(false, -1, string.Empty, "无法启动外部进程: " + fileName);
                }

                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                using (CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    timeoutCts.CancelAfter(effectiveTimeoutMs);

                    Task delayTask = Task.Delay(Timeout.Infinite, timeoutCts.Token);
                    Task completedTask = await Task.WhenAny(exitTcs.Task, delayTask).ConfigureAwait(false);

                    if (completedTask == exitTcs.Task)
                    {
                        int exitCode = await exitTcs.Task.ConfigureAwait(false);
                        // 等待异步输出缓冲区完成刷写。
                        process.WaitForExit(500);
                        return new CommandExecutionResult(false, exitCode, outputBuilder.ToString().Trim(), errorBuilder.ToString().Trim());
                    }

                    TryTerminateProcess(process);

                    if (cancellationToken.IsCancellationRequested)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                    }

                    return new CommandExecutionResult(
                        true,
                        -1,
                        outputBuilder.ToString().Trim(),
                        "命令执行超时（" + effectiveTimeoutMs + " ms）: " + errorBuilder.ToString().Trim());
                }
            }
        }

        private static void TryTerminateProcess(Process process)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill();
                }
            }
            catch (Exception)
            {
                // 进程可能已在终止瞬间退出，忽略清理异常。
            }
        }
    }
}
