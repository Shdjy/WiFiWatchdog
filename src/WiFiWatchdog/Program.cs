using System;
using System.Reflection;
using System.ServiceProcess;
using System.Threading.Tasks;
using wifiwatchdog.common;
using wifiwatchdog.configuration;
using wifiwatchdog.hosting;
using wifiwatchdog.logging;
using wifiwatchdog.monitoring;
using wifiwatchdog.network;
using wifiwatchdog.recovery;

namespace wifiwatchdog
{
    /// <summary>
    /// WiFiWatchdog 程序主入口，负责参数解析、配置加载、单实例保护及宿主机启动。
    /// </summary>
    public static class Program
    {
        private const string kModuleName = "Program";

        /// <summary>
        /// 命令行启动解析选项。
        /// </summary>
        private sealed class StartupOptions
        {
            private bool m_showHelp;
            private bool m_forceService;
            private bool m_forceConsole;
            private bool m_quietConsole;
            private bool m_listInterfaces;
            private bool m_runCheck;
            private bool m_installTask;
            private bool m_uninstallTask;
            private bool m_installService;
            private bool m_uninstallService;
            private string m_configPath;

            public bool ShowHelp
            {
                get { return m_showHelp; }
                set { m_showHelp = value; }
            }

            public bool ForceService
            {
                get { return m_forceService; }
                set { m_forceService = value; }
            }

            public bool ForceConsole
            {
                get { return m_forceConsole; }
                set { m_forceConsole = value; }
            }

            public bool QuietConsole
            {
                get { return m_quietConsole; }
                set { m_quietConsole = value; }
            }

            public bool ListInterfaces
            {
                get { return m_listInterfaces; }
                set { m_listInterfaces = value; }
            }

            public bool RunCheck
            {
                get { return m_runCheck; }
                set { m_runCheck = value; }
            }

            public bool InstallTask
            {
                get { return m_installTask; }
                set { m_installTask = value; }
            }

            public bool UninstallTask
            {
                get { return m_uninstallTask; }
                set { m_uninstallTask = value; }
            }

            public bool InstallService
            {
                get { return m_installService; }
                set { m_installService = value; }
            }

            public bool UninstallService
            {
                get { return m_uninstallService; }
                set { m_uninstallService = value; }
            }

            public string ConfigPath
            {
                get { return m_configPath; }
                set { m_configPath = value; }
            }
        }

        /// <summary>
        /// 应用程序入口点。
        /// </summary>
        /// <param name="args">命令行参数。</param>
        /// <returns>进程退出码。</returns>
        public static int Main(string[] args)
        {
            StartupOptions options = ParseArguments(args);

            if (options.ShowHelp)
            {
                PrintUsage();
                return 0;
            }

            if (options.InstallTask)
            {
                return new DeploymentManager().InstallScheduledTaskAsync(options.ConfigPath).GetAwaiter().GetResult();
            }

            if (options.UninstallTask)
            {
                return new DeploymentManager().UninstallScheduledTaskAsync().GetAwaiter().GetResult();
            }

            if (options.InstallService)
            {
                return new DeploymentManager().InstallWindowsServiceAsync(options.ConfigPath).GetAwaiter().GetResult();
            }

            if (options.UninstallService)
            {
                return new DeploymentManager().UninstallWindowsServiceAsync().GetAwaiter().GetResult();
            }

            if (options.RunCheck)
            {
                return DeploymentManager.RunDiagnosticsAsync(options.ConfigPath).GetAwaiter().GetResult();
            }

            if (options.ListInterfaces)
            {
                using (NativeWifiManager wifiManager = new NativeWifiManager(null))
                {
                    DeploymentManager.PrintInterfacesAndProfiles(wifiManager);
                }

                return 0;
            }

            bool runAsService = options.ForceService || (!options.ForceConsole && !Environment.UserInteractive);
            return RunWatchdogHost(options, runAsService);
        }

        private static int RunWatchdogHost(StartupOptions options, bool runAsService)
        {
            SystemClock clock = new SystemClock();
            WatchdogConfigLoader configLoader = new WatchdogConfigLoader();
            ConfigValidationResult configResult = configLoader.Load(options.ConfigPath);
            WatchdogConfig config = configResult.Config;

            string resolvedLogDir = WatchdogConfigLoader.ResolvePathFromBase(config.LogDirectory);
            bool writeConsole = !runAsService && !options.QuietConsole;

            using (SingleInstanceGuard instanceGuard = new SingleInstanceGuard())
            using (WatchdogLogger logger = new WatchdogLogger(resolvedLogDir, config.LogRetentionDays, writeConsole, clock))
            {
                string versionText = GetApplicationVersion();
                string runMode = runAsService ? "WindowsService" : "Console";

                if (!instanceGuard.TryAcquire())
                {
                    string dupMsg = "检测到已有 WiFiWatchdog 实例正在运行（Mutex=" + instanceGuard.MutexName + "），本次启动已安全退出。";
                    logger.Warning(kModuleName, WatchdogEventType.AppStart, dupMsg);
                    logger.Flush(1500);

                    if (!runAsService)
                    {
                        Console.Error.WriteLine(dupMsg);
                    }

                    return 2;
                }

                logger.Info(
                    kModuleName,
                    WatchdogEventType.AppStart,
                    "WiFiWatchdog 启动成功 | 版本=" + versionText +
                    " | 模式=" + runMode +
                    " | 启动时间=" + clock.NowLocal.ToString("yyyy-MM-dd HH:mm:ss.fff") +
                    " | 日志目录=" + resolvedLogDir);

                LogConfigValidationSummary(logger, configResult);

                ICommandRunner commandRunner = new ProcessCommandRunner();
                NativeWifiManager wifiManager = new NativeWifiManager(logger, commandRunner);
                NetworkConnectivityChecker connectivityChecker = new NetworkConnectivityChecker(commandRunner);
                WifiReconnectManager reconnectManager = new WifiReconnectManager(wifiManager, logger, clock);
                WindowsPowerNotifier powerNotifier = new WindowsPowerNotifier();
                WifiMonitorService monitorService = new WifiMonitorService(
                    config,
                    wifiManager,
                    connectivityChecker,
                    reconnectManager,
                    powerNotifier,
                    logger,
                    clock);

                Action releaseAction = () =>
                {
                    monitorService.Dispose();
                    powerNotifier.Dispose();
                    reconnectManager.Dispose();
                    wifiManager.Dispose();
                };

                try
                {
                    if (runAsService)
                    {
                        using (WindowsServiceHost serviceHost = new WindowsServiceHost(
                            monitorService,
                            powerNotifier,
                            logger,
                            clock,
                            releaseAction))
                        {
                            ServiceBase.Run(serviceHost);
                        }

                        return 0;
                    }
                    else
                    {
                        ConsoleHost consoleHost = new ConsoleHost(monitorService, logger, clock, options.QuietConsole);
                        return consoleHost.RunAsync().GetAwaiter().GetResult();
                    }
                }
                finally
                {
                    releaseAction();
                }
            }
        }

        private static void LogConfigValidationSummary(IWatchdogLogger logger, ConfigValidationResult result)
        {
            logger.Info(
                kModuleName,
                WatchdogEventType.ConfigLoad,
                "配置加载完成，文件=" + result.ConfigFilePath +
                "，来源=" + (result.LoadedFromFile ? "磁盘配置文件" : "安全默认值") +
                "，接口=" + (string.IsNullOrWhiteSpace(result.Config.InterfaceName) ? "<自动>" : result.Config.InterfaceName) +
                "，TargetSSID=" + (string.IsNullOrWhiteSpace(result.Config.TargetSSID) ? "<未指定>" : result.Config.TargetSSID) +
                "，保留日志天数=" + result.Config.LogRetentionDays);

            foreach (string warning in result.Warnings)
            {
                logger.Warning(kModuleName, WatchdogEventType.ConfigLoad, warning);
            }

            foreach (string error in result.Errors)
            {
                logger.Error(kModuleName, WatchdogEventType.ConfigLoad, error);
            }
        }

        private static StartupOptions ParseArguments(string[] args)
        {
            StartupOptions options = new StartupOptions();
            if (args == null)
            {
                return options;
            }

            for (int i = 0; i < args.Length; i++)
            {
                string arg = (args[i] ?? string.Empty).Trim();
                switch (arg.ToLowerInvariant())
                {
                    case "-h":
                    case "--help":
                    case "/?":
                        options.ShowHelp = true;
                        break;

                    case "--service":
                        options.ForceService = true;
                        break;

                    case "--console":
                        options.ForceConsole = true;
                        break;

                    case "--quiet":
                        options.QuietConsole = true;
                        break;

                    case "--list-interfaces":
                        options.ListInterfaces = true;
                        break;

                    case "--check":
                        options.RunCheck = true;
                        break;

                    case "--install-task":
                        options.InstallTask = true;
                        break;

                    case "--uninstall-task":
                        options.UninstallTask = true;
                        break;

                    case "--install-service":
                        options.InstallService = true;
                        break;

                    case "--uninstall-service":
                        options.UninstallService = true;
                        break;

                    case "--config":
                    case "-c":
                        if (i + 1 < args.Length)
                        {
                            options.ConfigPath = args[++i];
                        }
                        break;
                }
            }

            return options;
        }

        private static string GetApplicationVersion()
        {
            Version version = Assembly.GetExecutingAssembly().GetName().Version;
            return version != null ? version.ToString() : "1.0.0.0";
        }

        private static void PrintUsage()
        {
            Console.WriteLine("WiFiWatchdog - Windows 无线网络状态监控与自动恢复守护程序");
            Console.WriteLine();
            Console.WriteLine("用法:");
            Console.WriteLine("  WiFiWatchdog.exe [选项]");
            Console.WriteLine();
            Console.WriteLine("选项:");
            Console.WriteLine("  --console             以控制台交互/任务计划后台模式启动");
            Console.WriteLine("  --quiet               安静模式（不打印标准控制台输出，仅写日志）");
            Console.WriteLine("  --service             以 Windows Service 模式启动（由 SCM 调用）");
            Console.WriteLine("  --config, -c <path>   指定 JSON 配置文件路径");
            Console.WriteLine("  --list-interfaces     列出当前系统无线网卡及已保存配置文件");
            Console.WriteLine("  --check               执行一次性配置校验与 L1-L4 网络诊断");
            Console.WriteLine("  --install-task        注册开机自启计划任务");
            Console.WriteLine("  --uninstall-task      卸载开机自启计划任务");
            Console.WriteLine("  --install-service     安装并启动 Windows 服务（需管理员权限）");
            Console.WriteLine("  --uninstall-service   停止并卸载 Windows 服务（需管理员权限）");
            Console.WriteLine("  --help, -h, /?        显示本帮助信息");
        }
    }
}
