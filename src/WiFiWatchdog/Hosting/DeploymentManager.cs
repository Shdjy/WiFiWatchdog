using System;
using System.Collections.Generic;
using System.Reflection;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using wifiwatchdog.common;
using wifiwatchdog.configuration;
using wifiwatchdog.logging;
using wifiwatchdog.network;

namespace wifiwatchdog.hosting
{
    /// <summary>
    /// 负责安装/卸载 Windows 任务计划程序与 Windows 服务，以及执行只读自检与网卡枚举命令行工具。
    /// </summary>
    public sealed class DeploymentManager
    {
        private const string kTaskName = "WiFiWatchdog";
        private const int kCommandTimeoutMs = 15000;

        private readonly ICommandRunner m_commandRunner;

        /// <summary>
        /// 初始化 <see cref="DeploymentManager"/> 实例。
        /// </summary>
        /// <param name="commandRunner">受控命令执行器。</param>
        public DeploymentManager(ICommandRunner commandRunner = null)
        {
            m_commandRunner = commandRunner ?? new ProcessCommandRunner();
        }

        /// <summary>
        /// 枚举当前系统的无线网卡及已保存配置文件（不暴露敏感密钥），用于部署前确认参数。
        /// </summary>
        /// <param name="wifiManager">无线管理器。</param>
        public static void PrintInterfacesAndProfiles(IWifiManager wifiManager)
        {
            Console.WriteLine("=== 系统无线网卡接口列表 ===");
            IReadOnlyList<WifiInterfaceInfo> interfaces = wifiManager.ListInterfaces();
            if (interfaces.Count == 0)
            {
                Console.WriteLine("未检测到可用的活动无线网卡接口（或 WlanSvc 未运行）。");
                return;
            }

            foreach (WifiInterfaceInfo iface in interfaces)
            {
                Console.WriteLine("接口名称 : " + iface.InterfaceName);
                Console.WriteLine("硬件描述 : " + iface.Description);
                Console.WriteLine("接口 GUID: " + iface.InterfaceGuid);
                Console.WriteLine("当前状态 : " + (iface.IsConnected ? "已连接 (" + iface.CurrentSsid + ", 信号 " + iface.SignalQuality + "%)" : "未连接"));

                IReadOnlyList<string> profiles = wifiManager.GetSavedProfiles(iface.InterfaceGuid.ToString());
                Console.WriteLine("已保存配置: " + (profiles.Count > 0 ? string.Join(", ", profiles) : "<无>"));
                Console.WriteLine(new string('-', 50));
            }
        }

        /// <summary>
        /// 执行一次性只读环境与配置自检。
        /// </summary>
        /// <param name="configPath">配置文件路径。</param>
        /// <returns>退出码（0 表示通过）。</returns>
        public static async Task<int> RunDiagnosticsAsync(string configPath)
        {
            WatchdogConfigLoader loader = new WatchdogConfigLoader();
            ConfigValidationResult validation = loader.Load(configPath);
            WatchdogConfig config = validation.Config;

            Console.WriteLine("=== WiFiWatchdog 配置与网络诊断 ===");
            Console.WriteLine("配置文件路径 : " + validation.ConfigFilePath + (validation.LoadedFromFile ? " (已加载)" : " (使用默认)"));
            Console.WriteLine("目标无线网卡 : " + (string.IsNullOrWhiteSpace(config.InterfaceName) ? "<自动选择>" : config.InterfaceName));
            Console.WriteLine("目标 Wi-Fi   : " + (string.IsNullOrWhiteSpace(config.TargetSSID) ? "<未指定>" : config.TargetSSID));
            Console.WriteLine("自动重连开关 : " + config.AutoConnectEnabled);
            Console.WriteLine("管理员权限   : " + IsAdministrator());

            foreach (string warning in validation.Warnings)
            {
                Console.WriteLine("[警告] " + warning);
            }

            foreach (string error in validation.Errors)
            {
                Console.WriteLine("[错误] " + error);
            }

            using (WatchdogLogger logger = new WatchdogLogger(
                WatchdogConfigLoader.ResolvePathFromBase(config.LogDirectory),
                config.LogRetentionDays,
                false))
            using (NativeWifiManager wifiManager = new NativeWifiManager(logger))
            {
                WifiSnapshot snapshot = wifiManager.GetStatus(config.InterfaceName);
                Console.WriteLine("L1 无线状态  : " + snapshot.State + " | " + snapshot.StatusReason);

                NetworkConnectivityChecker checker = new NetworkConnectivityChecker();
                ConnectivityCheckResult conn = await checker.CheckAsync(
                    snapshot,
                    config,
                    config.GatewayCheckEnabled,
                    config.ExternalCheckEnabled,
                    CancellationToken.None).ConfigureAwait(false);

                Console.WriteLine("L2-L4 检测   : " + conn.HealthStatus + " | " + conn.Summary);
            }

            return validation.IsValid ? 0 : 1;
        }

        /// <summary>
        /// 安装开机自动启动及异常重启的任务计划程序条目。
        /// </summary>
        /// <param name="configPath">可选附加配置文件路径参数。</param>
        /// <returns>操作退出码。</returns>
        public async Task<int> InstallScheduledTaskAsync(string configPath)
        {
            string exePath = GetCurrentExecutablePath();
            string taskArguments = BuildTaskCommandLine(exePath, configPath, true);
            bool isAdmin = IsAdministrator();

            // 管理员权限下配置系统启动与最高权限运行；非管理员权限下创建当前用户登录触发任务。
            string triggerPart = isAdmin
                ? "/SC ONSTART /RU SYSTEM /RL HIGHEST"
                : "/SC ONLOGON";

            string args = "/Create /TN \"" + kTaskName + "\" " + triggerPart + " /TR \"" + taskArguments.Replace("\"", "\\\"") + "\" /F";
            CommandExecutionResult result = await m_commandRunner
                .RunAsync("schtasks.exe", args, kCommandTimeoutMs, CancellationToken.None)
                .ConfigureAwait(false);

            if (!result.TimedOut && result.ExitCode == 0)
            {
                Console.WriteLine("已成功安装任务计划程序 [" + kTaskName + "]（触发策略: " + (isAdmin ? "系统开机 SYSTEM" : "当前用户登录") + "）。");
                Console.WriteLine("提示：可使用 scripts\\Install-WatchdogTask.ps1 获得更完整的失败重启与电池容忍策略配置。");
                return 0;
            }

            Console.Error.WriteLine("安装任务计划失败: " + result.StandardError + " " + result.StandardOutput);
            return 1;
        }

        /// <summary>
        /// 卸载计划任务。
        /// </summary>
        /// <returns>操作退出码。</returns>
        public async Task<int> UninstallScheduledTaskAsync()
        {
            string args = "/Delete /TN \"" + kTaskName + "\" /F";
            CommandExecutionResult result = await m_commandRunner
                .RunAsync("schtasks.exe", args, kCommandTimeoutMs, CancellationToken.None)
                .ConfigureAwait(false);

            if (!result.TimedOut && result.ExitCode == 0)
            {
                Console.WriteLine("已成功卸载任务计划 [" + kTaskName + "]。");
                return 0;
            }

            Console.Error.WriteLine("卸载任务计划失败: " + result.StandardError + " " + result.StandardOutput);
            return 1;
        }

        /// <summary>
        /// 安装并启动 Windows Service，且配置异常退出自动重启策略（需要管理员权限）。
        /// </summary>
        /// <param name="configPath">可选配置文件路径。</param>
        /// <returns>操作退出码。</returns>
        public async Task<int> InstallWindowsServiceAsync(string configPath)
        {
            if (!IsAdministrator())
            {
                Console.Error.WriteLine("安装 Windows 服务需要管理员权限，请以管理员身份运行 PowerShell 或终端。");
                return 5;
            }

            string exePath = GetCurrentExecutablePath();
            string binPath = BuildTaskCommandLine(exePath, configPath, false) + " --service";
            string serviceName = WindowsServiceHost.kDefaultServiceName;

            string createArgs = "create \"" + serviceName + "\" binPath= \"" + binPath.Replace("\"", "\\\"") +
                                "\" start= auto DisplayName= \"WiFiWatchdog 无线网络守护服务\"";
            CommandExecutionResult createResult = await m_commandRunner
                .RunAsync("sc.exe", createArgs, kCommandTimeoutMs, CancellationToken.None)
                .ConfigureAwait(false);

            if (createResult.TimedOut || createResult.ExitCode != 0)
            {
                Console.Error.WriteLine("创建服务失败: " + createResult.StandardOutput + " " + createResult.StandardError);
                return 1;
            }

            await m_commandRunner.RunAsync(
                "sc.exe",
                "description \"" + serviceName + "\" \"持续监控 Windows Wi-Fi 连接与网络连通性并在断线后自动恢复。\"",
                kCommandTimeoutMs,
                CancellationToken.None).ConfigureAwait(false);

            // 配置服务失败后自动重启策略（第 1、2 次 60s 后重启，后续 120s 后重启）。
            await m_commandRunner.RunAsync(
                "sc.exe",
                "failure \"" + serviceName + "\" reset= 86400 actions= restart/60000/restart/60000/restart/120000",
                kCommandTimeoutMs,
                CancellationToken.None).ConfigureAwait(false);

            CommandExecutionResult startResult = await m_commandRunner
                .RunAsync("sc.exe", "start \"" + serviceName + "\"", kCommandTimeoutMs, CancellationToken.None)
                .ConfigureAwait(false);

            if (!startResult.TimedOut && startResult.ExitCode == 0)
            {
                Console.WriteLine("Windows 服务 [" + serviceName + "] 已成功安装、配置异常自动重启并启动。");
                return 0;
            }

            Console.WriteLine("Windows 服务 [" + serviceName + "] 已安装，但启动返回: " + startResult.StandardOutput + " " + startResult.StandardError);
            return 0;
        }

        /// <summary>
        /// 停止并卸载 Windows Service（需要管理员权限）。
        /// </summary>
        /// <returns>操作退出码。</returns>
        public async Task<int> UninstallWindowsServiceAsync()
        {
            if (!IsAdministrator())
            {
                Console.Error.WriteLine("卸载 Windows 服务需要管理员权限，请以管理员身份运行 PowerShell 或终端。");
                return 5;
            }

            string serviceName = WindowsServiceHost.kDefaultServiceName;
            await m_commandRunner
                .RunAsync("sc.exe", "stop \"" + serviceName + "\"", kCommandTimeoutMs, CancellationToken.None)
                .ConfigureAwait(false);

            CommandExecutionResult deleteResult = await m_commandRunner
                .RunAsync("sc.exe", "delete \"" + serviceName + "\"", kCommandTimeoutMs, CancellationToken.None)
                .ConfigureAwait(false);

            if (!deleteResult.TimedOut && deleteResult.ExitCode == 0)
            {
                Console.WriteLine("Windows 服务 [" + serviceName + "] 已停止并卸载。");
                return 0;
            }

            Console.Error.WriteLine("卸载 Windows 服务失败: " + deleteResult.StandardOutput + " " + deleteResult.StandardError);
            return 1;
        }

        private static string GetCurrentExecutablePath()
        {
            return Assembly.GetEntryAssembly()?.Location ?? AppDomain.CurrentDomain.BaseDirectory;
        }

        private static string BuildTaskCommandLine(string exePath, string configPath, bool consoleMode)
        {
            string cmd = "\"" + exePath + "\"";
            if (consoleMode)
            {
                cmd += " --console --quiet";
            }

            if (!string.IsNullOrWhiteSpace(configPath))
            {
                cmd += " --config \"" + configPath + "\"";
            }

            return cmd;
        }

        private static bool IsAdministrator()
        {
            try
            {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                {
                    if (identity == null)
                    {
                        return false;
                    }

                    WindowsPrincipal principal = new WindowsPrincipal(identity);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
