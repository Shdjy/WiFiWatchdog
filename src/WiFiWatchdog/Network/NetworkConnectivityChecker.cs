using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using wifiwatchdog.common;
using wifiwatchdog.configuration;

namespace wifiwatchdog.network
{
    /// <summary>
    /// 负责执行 L1-L4 分层网络连通性检测的默认实现，严格区分无线连接断开与上层网络故障。
    /// </summary>
    public sealed class NetworkConnectivityChecker : INetworkConnectivityChecker
    {
        private const int kCommandTimeoutMs = 15000;

        private readonly ICommandRunner m_commandRunner;
        private readonly Func<Guid, string, InterfaceIpSnapshot> m_ipSnapshotProvider;
        private readonly Func<string, int, CancellationToken, Task<PingOutcome>> m_pingExecutor;

        /// <summary>
        /// 网卡 IP 与网关信息快照，用于分离系统网卡读取与纯逻辑判定。
        /// </summary>
        public sealed class InterfaceIpSnapshot
        {
            private bool m_found;
            private string m_ipv4Address;
            private List<string> m_gatewayAddresses;

            /// <summary>
            /// 初始化 <see cref="InterfaceIpSnapshot"/> 实例。
            /// </summary>
            public InterfaceIpSnapshot()
            {
                m_ipv4Address = string.Empty;
                m_gatewayAddresses = new List<string>();
            }

            /// <summary>获取或设置是否查找到匹配网卡。</summary>
            public bool Found
            {
                get
                {
                    return m_found;
                }
                set
                {
                    m_found = value;
                }
            }

            /// <summary>获取或设置提取到的有效 IPv4 地址。</summary>
            public string Ipv4Address
            {
                get
                {
                    return m_ipv4Address ?? string.Empty;
                }
                set
                {
                    m_ipv4Address = value ?? string.Empty;
                }
            }

            /// <summary>获取或设置默认网关 IPv4 地址列表。</summary>
            public List<string> GatewayAddresses
            {
                get
                {
                    return m_gatewayAddresses;
                }
                set
                {
                    m_gatewayAddresses = value ?? new List<string>();
                }
            }
        }

        /// <summary>
        /// 单次 Ping 探测结果。
        /// </summary>
        public sealed class PingOutcome
        {
            private readonly bool m_success;
            private readonly long m_roundtripMs;

            /// <summary>
            /// 初始化 <see cref="PingOutcome"/> 实例。
            /// </summary>
            /// <param name="success">是否成功收到回复。</param>
            /// <param name="roundtripMs">往返延迟毫秒数。</param>
            public PingOutcome(bool success, long roundtripMs)
            {
                m_success = success;
                m_roundtripMs = roundtripMs;
            }

            /// <summary>获取探测是否成功。</summary>
            public bool Success
            {
                get
                {
                    return m_success;
                }
            }

            /// <summary>获取往返延迟毫秒数。</summary>
            public long RoundtripMs
            {
                get
                {
                    return m_roundtripMs;
                }
            }
        }

        /// <summary>
        /// 初始化生产环境默认 <see cref="NetworkConnectivityChecker"/> 实例。
        /// </summary>
        /// <param name="commandRunner">受控命令执行器。</param>
        public NetworkConnectivityChecker(ICommandRunner commandRunner = null)
            : this(commandRunner, ReadSystemInterfaceIpSnapshot, SendPingAsync)
        {
        }

        /// <summary>
        /// 初始化可注入系统探测委托的 <see cref="NetworkConnectivityChecker"/> 实例（便于单元测试）。
        /// </summary>
        /// <param name="commandRunner">命令执行器。</param>
        /// <param name="ipSnapshotProvider">IP 与网关信息读取委托。</param>
        /// <param name="pingExecutor">Ping 探测执行委托。</param>
        public NetworkConnectivityChecker(
            ICommandRunner commandRunner,
            Func<Guid, string, InterfaceIpSnapshot> ipSnapshotProvider,
            Func<string, int, CancellationToken, Task<PingOutcome>> pingExecutor)
        {
            m_commandRunner = commandRunner ?? new ProcessCommandRunner();
            m_ipSnapshotProvider = ipSnapshotProvider ?? ReadSystemInterfaceIpSnapshot;
            m_pingExecutor = pingExecutor ?? SendPingAsync;
        }

        /// <summary>
        /// 执行 L1-L4 分层网络连通性检查。
        /// </summary>
        /// <param name="snapshot">当前无线状态快照。</param>
        /// <param name="config">配置对象。</param>
        /// <param name="checkGatewayNow">本次是否探测默认网关。</param>
        /// <param name="checkExternalNow">本次是否探测外部目标。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>分层检测结果。</returns>
        public async Task<ConnectivityCheckResult> CheckAsync(
            WifiSnapshot snapshot,
            WatchdogConfig config,
            bool checkGatewayNow,
            bool checkExternalNow,
            CancellationToken cancellationToken)
        {
            ConnectivityCheckResult result = new ConnectivityCheckResult();

            if (snapshot == null || snapshot.State != WifiConnectionState.Connected)
            {
                result.HealthStatus = ConnectivityHealthStatus.WifiNotConnected;
                result.Summary = "L1 未连接至无线网络，跳过上层网络检测。";
                return result;
            }

            // L2：检查有效 IPv4 地址（排除 APIPA 169.254.x.x）及默认网关。
            InterfaceIpSnapshot ipInfo = m_ipSnapshotProvider(snapshot.InterfaceGuid, snapshot.InterfaceName);
            bool hasValidIp = ipInfo != null && ipInfo.Found && IsValidNonApipaIpv4(ipInfo.Ipv4Address);
            bool hasGateway = ipInfo != null && ipInfo.GatewayAddresses != null && ipInfo.GatewayAddresses.Count > 0;

            result.HasValidIpv4 = hasValidIp;
            result.Ipv4Address = ipInfo != null ? ipInfo.Ipv4Address : string.Empty;
            if (ipInfo != null && ipInfo.GatewayAddresses != null)
            {
                result.GatewayAddresses.AddRange(ipInfo.GatewayAddresses);
            }

            if (!hasValidIp || !hasGateway)
            {
                result.HealthStatus = ConnectivityHealthStatus.MissingValidIpOrGateway;
                result.Summary = "L2 异常：Wi-Fi 已连接 (" + snapshot.CurrentSsid + ")，但缺少有效 IPv4 地址或默认网关（IP=" +
                                 (string.IsNullOrEmpty(result.Ipv4Address) ? "<无>" : result.Ipv4Address) +
                                 "，网关数=" + result.GatewayAddresses.Count + "）。";
                return result;
            }

            // L3：按策略检测默认网关可达性。
            if (config != null && config.GatewayCheckEnabled && checkGatewayNow)
            {
                result.GatewayChecked = true;
                bool gatewayReachable = false;
                long bestRtt = 0;

                foreach (string gateway in result.GatewayAddresses)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    PingOutcome outcome = await m_pingExecutor(gateway, config.PingTimeoutMs, cancellationToken).ConfigureAwait(false);
                    if (outcome != null && outcome.Success)
                    {
                        gatewayReachable = true;
                        bestRtt = outcome.RoundtripMs;
                        break;
                    }
                }

                result.GatewayReachable = gatewayReachable;
                result.GatewayRoundtripMs = bestRtt;

                if (!gatewayReachable)
                {
                    result.HealthStatus = ConnectivityHealthStatus.GatewayUnreachable;
                    result.Summary = "L3 异常：Wi-Fi 已连接且具备有效 IP (" + result.Ipv4Address + ")，但默认网关 (" +
                                     string.Join(", ", result.GatewayAddresses) + ") 不可达。";
                    return result;
                }
            }

            // L4：仅在配置开启外网检测、网关有效且本次达到周期时检测外网。
            if (config != null && config.ExternalCheckEnabled && checkExternalNow && config.ExternalCheckTargets.Count > 0)
            {
                result.ExternalChecked = true;
                bool externalReachable = false;
                string reachedTarget = string.Empty;

                foreach (string target in config.ExternalCheckTargets)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (string.IsNullOrWhiteSpace(target))
                    {
                        continue;
                    }

                    PingOutcome outcome = await m_pingExecutor(target.Trim(), config.ExternalCheckTimeoutMs, cancellationToken).ConfigureAwait(false);
                    if (outcome != null && outcome.Success)
                    {
                        externalReachable = true;
                        reachedTarget = target.Trim();
                        break;
                    }
                }

                result.ExternalReachable = externalReachable;
                result.ReachedExternalTarget = reachedTarget;

                if (!externalReachable)
                {
                    result.HealthStatus = ConnectivityHealthStatus.ExternalUnreachable;
                    result.Summary = "L4 异常：网关正常，但配置的外部检测目标均不可达。";
                    return result;
                }
            }

            result.HealthStatus = ConnectivityHealthStatus.Healthy;
            result.Summary = "网络连通性正常（IP=" + result.Ipv4Address +
                             (result.GatewayChecked ? "，网关可达 " + result.GatewayRoundtripMs + "ms" : string.Empty) +
                             (result.ExternalChecked ? "，外网可达 " + result.ReachedExternalTarget : string.Empty) + "）。";
            return result;
        }

        /// <summary>
        /// 尝试执行受控 DHCP IP 续租操作。
        /// </summary>
        /// <param name="interfaceName">网卡接口名称。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>是否成功返回退出码 0。</returns>
        public async Task<bool> TryRenewIpAsync(string interfaceName, CancellationToken cancellationToken)
        {
            string arguments = string.IsNullOrWhiteSpace(interfaceName)
                ? "/renew"
                : "/renew \"" + interfaceName.Replace("\"", "\\\"") + "\"";

            CommandExecutionResult cmdResult = await m_commandRunner
                .RunAsync("ipconfig.exe", arguments, kCommandTimeoutMs, cancellationToken)
                .ConfigureAwait(false);

            return !cmdResult.TimedOut && cmdResult.ExitCode == 0;
        }

        /// <summary>
        /// 判断 IPv4 字符串是否为有效可用单播地址（排除 0.0.0.0、回环和 169.254.x.x APIPA 地址）。
        /// </summary>
        /// <param name="ipString">IPv4 字符串。</param>
        /// <returns>有效返回 true。</returns>
        public static bool IsValidNonApipaIpv4(string ipString)
        {
            if (string.IsNullOrWhiteSpace(ipString))
            {
                return false;
            }

            if (!IPAddress.TryParse(ipString, out IPAddress address))
            {
                return false;
            }

            if (address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(address))
            {
                return false;
            }

            byte[] bytes = address.GetAddressBytes();
            if (bytes[0] == 0)
            {
                return false;
            }

            // 排除链路本地自动配置地址 169.254.0.0/16。
            if (bytes[0] == 169 && bytes[1] == 254)
            {
                return false;
            }

            return true;
        }

        private static InterfaceIpSnapshot ReadSystemInterfaceIpSnapshot(Guid interfaceGuid, string interfaceName)
        {
            InterfaceIpSnapshot snapshot = new InterfaceIpSnapshot();

            try
            {
                NetworkInterface[] interfaces = NetworkInterface.GetAllNetworkInterfaces();
                foreach (NetworkInterface nic in interfaces)
                {
                    bool matched = false;
                    if (interfaceGuid != Guid.Empty && Guid.TryParse(nic.Id, out Guid nicGuid) && nicGuid == interfaceGuid)
                    {
                        matched = true;
                    }
                    else if (!string.IsNullOrWhiteSpace(interfaceName) &&
                             (string.Equals(nic.Name, interfaceName, StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(nic.Description, interfaceName, StringComparison.OrdinalIgnoreCase)))
                    {
                        matched = true;
                    }

                    if (!matched)
                    {
                        continue;
                    }

                    snapshot.Found = true;
                    IPInterfaceProperties ipProps = nic.GetIPProperties();

                    foreach (UnicastIPAddressInformation unicast in ipProps.UnicastAddresses)
                    {
                        if (unicast.Address.AddressFamily == AddressFamily.InterNetwork)
                        {
                            string candidate = unicast.Address.ToString();
                            if (IsValidNonApipaIpv4(candidate))
                            {
                                snapshot.Ipv4Address = candidate;
                                break;
                            }

                            if (string.IsNullOrEmpty(snapshot.Ipv4Address))
                            {
                                snapshot.Ipv4Address = candidate;
                            }
                        }
                    }

                    foreach (GatewayIPAddressInformation gw in ipProps.GatewayAddresses)
                    {
                        if (gw.Address != null &&
                            gw.Address.AddressFamily == AddressFamily.InterNetwork &&
                            !IPAddress.Any.Equals(gw.Address))
                        {
                            snapshot.GatewayAddresses.Add(gw.Address.ToString());
                        }
                    }

                    break;
                }
            }
            catch (Exception)
            {
            }

            return snapshot;
        }

        private static async Task<PingOutcome> SendPingAsync(string hostOrIp, int timeoutMs, CancellationToken cancellationToken)
        {
            try
            {
                using (Ping ping = new Ping())
                using (cancellationToken.Register(() =>
                {
                    try
                    {
                        ping.SendAsyncCancel();
                    }
                    catch (Exception)
                    {
                    }
                }))
                {
                    PingReply reply = await ping.SendPingAsync(hostOrIp, Math.Max(200, timeoutMs)).ConfigureAwait(false);
                    bool ok = reply != null && reply.Status == IPStatus.Success;
                    return new PingOutcome(ok, reply != null ? reply.RoundtripTime : 0);
                }
            }
            catch (Exception)
            {
                return new PingOutcome(false, 0);
            }
        }
    }
}
