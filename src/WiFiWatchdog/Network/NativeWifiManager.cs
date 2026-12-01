using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using wifiwatchdog.common;
using wifiwatchdog.logging;

namespace wifiwatchdog.network
{
    /// <summary>
    /// 基于 Windows Native WLAN API 与 System.Net.NetworkInformation 的无线网卡管理实现。
    /// 负责接口枚举、状态识别、WLAN 事件订阅与不依赖本地化文本解析的自动连接。
    /// </summary>
    public sealed class NativeWifiManager : IWifiManager, IDisposable
    {
        private const string kModuleName = "NativeWifiManager";
        private const string kWlanServiceName = "WlanSvc";
        private const int kCommandTimeoutMs = 10000;

        private readonly IWatchdogLogger m_logger;
        private readonly ICommandRunner m_commandRunner;
        private readonly object m_handleLock;
        private readonly NativeWlanInterop.WlanNotificationCallback m_notificationCallback;

        private IntPtr m_wlanHandle;
        private bool m_notificationsRegistered;
        private bool m_disposed;

        /// <summary>
        /// 当底层 WLAN 接口或连接状态发生变更时触发。
        /// </summary>
        public event EventHandler<WifiStateChangedEventArgs> WifiStateChanged;

        /// <summary>
        /// 初始化 <see cref="NativeWifiManager"/> 实例。
        /// </summary>
        /// <param name="logger">日志记录器。</param>
        /// <param name="commandRunner">受控外部命令执行器（用于可选辅助操作）。</param>
        public NativeWifiManager(IWatchdogLogger logger, ICommandRunner commandRunner = null)
        {
            m_logger = logger;
            m_commandRunner = commandRunner ?? new ProcessCommandRunner();
            m_handleLock = new object();
            // 持有回调委托强引用，防止 GC 回收引发非托管回调访问冲突。
            m_notificationCallback = OnNativeWlanNotification;
            m_wlanHandle = IntPtr.Zero;
        }

        /// <summary>
        /// 获取当前系统中所有可用的无线网卡接口列表。
        /// </summary>
        /// <returns>无线接口信息列表。</returns>
        public IReadOnlyList<WifiInterfaceInfo> ListInterfaces()
        {
            List<WifiInterfaceInfo> result = new List<WifiInterfaceInfo>();

            if (!EnsureHandleInitialized(out _))
            {
                return result.AsReadOnly();
            }

            Dictionary<Guid, NetworkInterface> nicMap = BuildNetworkInterfaceGuidMap();

            lock (m_handleLock)
            {
                if (m_wlanHandle == IntPtr.Zero)
                {
                    return result.AsReadOnly();
                }

                IntPtr listPtr = IntPtr.Zero;
                try
                {
                    int errCode = NativeWlanInterop.WlanEnumInterfaces(m_wlanHandle, IntPtr.Zero, out listPtr);
                    if (errCode != NativeWlanInterop.kErrorSuccess || listPtr == IntPtr.Zero)
                    {
                        HandleApiErrorCode(errCode);
                        return result.AsReadOnly();
                    }

                    int itemCount = Marshal.ReadInt32(listPtr, 0);
                    IntPtr itemPtr = IntPtr.Add(listPtr, 8);
                    int itemSize = Marshal.SizeOf(typeof(NativeWlanInterop.WlanInterfaceInfoRaw));

                    for (int i = 0; i < itemCount; i++)
                    {
                        NativeWlanInterop.WlanInterfaceInfoRaw raw = (NativeWlanInterop.WlanInterfaceInfoRaw)Marshal.PtrToStructure(
                            itemPtr,
                            typeof(NativeWlanInterop.WlanInterfaceInfoRaw));
                        itemPtr = IntPtr.Add(itemPtr, itemSize);

                        WifiInterfaceInfo info = new WifiInterfaceInfo
                        {
                            InterfaceGuid = raw.InterfaceGuid,
                            Description = raw.InterfaceDescription,
                            IsConnected = raw.State == NativeWlanInterop.WlanInterfaceState.Connected
                        };

                        if (nicMap.TryGetValue(raw.InterfaceGuid, out NetworkInterface nic))
                        {
                            info.InterfaceName = nic.Name;
                        }
                        else
                        {
                            info.InterfaceName = raw.InterfaceDescription;
                        }

                        if (TryQueryCurrentConnection(m_wlanHandle, raw.InterfaceGuid, out NativeWlanInterop.WlanConnectionAttributesRaw connAttrs, out _))
                        {
                            info.CurrentSsid = DecodeSsid(connAttrs.AssociationAttributes.Dot11Ssid);
                            info.ProfileName = connAttrs.ProfileName;
                            info.SignalQuality = connAttrs.AssociationAttributes.WlanSignalQuality;
                        }

                        result.Add(info);
                    }
                }
                finally
                {
                    if (listPtr != IntPtr.Zero)
                    {
                        NativeWlanInterop.WlanFreeMemory(listPtr);
                    }
                }
            }

            return result.AsReadOnly();
        }

        /// <summary>
        /// 获取指定无线网卡的当前状态快照；若未指定接口名则选择首个无线网卡。
        /// </summary>
        /// <param name="interfaceName">目标无线网卡名、描述或 GUID。</param>
        /// <returns>状态快照。</returns>
        public WifiSnapshot GetStatus(string interfaceName)
        {
            WifiSnapshot snapshot = new WifiSnapshot
            {
                CapturedAtLocal = DateTime.Now
            };

            if (!EnsureHandleInitialized(out int openError))
            {
                snapshot.NativeErrorCode = openError;
                snapshot.IsWlanServiceAvailable = !IsWlanServiceMissingError(openError) && IsWlanServiceRunning();
                snapshot.State = WifiConnectionState.AdapterUnavailable;
                snapshot.StatusReason = snapshot.IsWlanServiceAvailable
                    ? "无法初始化 WLAN API 句柄，错误码: " + openError + " (" + GetWin32ErrorMessage(openError) + ")"
                    : "WLAN AutoConfig 服务 (WlanSvc) 未运行或不可用。";
                return snapshot;
            }

            Dictionary<Guid, NetworkInterface> nicMap = BuildNetworkInterfaceGuidMap();

            lock (m_handleLock)
            {
                if (m_wlanHandle == IntPtr.Zero)
                {
                    snapshot.State = WifiConnectionState.AdapterUnavailable;
                    snapshot.StatusReason = "WLAN API 句柄未就绪。";
                    return snapshot;
                }

                IntPtr listPtr = IntPtr.Zero;
                try
                {
                    int enumError = NativeWlanInterop.WlanEnumInterfaces(m_wlanHandle, IntPtr.Zero, out listPtr);
                    if (enumError != NativeWlanInterop.kErrorSuccess || listPtr == IntPtr.Zero)
                    {
                        HandleApiErrorCode(enumError);
                        snapshot.NativeErrorCode = enumError;
                        snapshot.IsWlanServiceAvailable = !IsWlanServiceMissingError(enumError) && IsWlanServiceRunning();
                        snapshot.State = WifiConnectionState.AdapterUnavailable;
                        snapshot.StatusReason = "枚举无线网卡接口失败，错误码: " + enumError + " (" + GetWin32ErrorMessage(enumError) + ")";
                        return snapshot;
                    }

                    int itemCount = Marshal.ReadInt32(listPtr, 0);
                    List<NativeWlanInterop.WlanInterfaceInfoRaw> interfaces = new List<NativeWlanInterop.WlanInterfaceInfoRaw>();
                    IntPtr itemPtr = IntPtr.Add(listPtr, 8);
                    int itemSize = Marshal.SizeOf(typeof(NativeWlanInterop.WlanInterfaceInfoRaw));

                    for (int i = 0; i < itemCount; i++)
                    {
                        NativeWlanInterop.WlanInterfaceInfoRaw raw = (NativeWlanInterop.WlanInterfaceInfoRaw)Marshal.PtrToStructure(
                            itemPtr,
                            typeof(NativeWlanInterop.WlanInterfaceInfoRaw));
                        interfaces.Add(raw);
                        itemPtr = IntPtr.Add(itemPtr, itemSize);
                    }

                    if (!TrySelectInterface(interfaces, nicMap, interfaceName, out NativeWlanInterop.WlanInterfaceInfoRaw selected, out string resolvedName))
                    {
                        // 未在活动 WLAN 接口中找到时，核查是否被系统禁用。
                        if (TryDetectDisabledWirelessAdapterViaWmi(interfaceName, out string disabledDesc))
                        {
                            snapshot.State = WifiConnectionState.AdapterDisabled;
                            snapshot.InterfaceName = string.IsNullOrWhiteSpace(interfaceName) ? disabledDesc : interfaceName;
                            snapshot.InterfaceDescription = disabledDesc;
                            snapshot.StatusReason = "无线网卡已被系统禁用: " + disabledDesc;
                        }
                        else
                        {
                            snapshot.State = WifiConnectionState.AdapterUnavailable;
                            snapshot.InterfaceName = interfaceName ?? string.Empty;
                            snapshot.StatusReason = string.IsNullOrWhiteSpace(interfaceName)
                                ? "系统中未检测到任何可用无线网卡接口。"
                                : "未找到匹配的无线网卡接口: " + interfaceName;
                        }

                        return snapshot;
                    }

                    snapshot.InterfaceGuid = selected.InterfaceGuid;
                    snapshot.InterfaceName = resolvedName;
                    snapshot.InterfaceDescription = selected.InterfaceDescription;
                    snapshot.IsWlanServiceAvailable = true;

                    // 检查射频开关（软件或硬件关闭均视作网卡禁用/关闭）。
                    if (IsRadioDisabled(m_wlanHandle, selected.InterfaceGuid))
                    {
                        snapshot.IsRadioOff = true;
                        snapshot.State = WifiConnectionState.AdapterDisabled;
                        snapshot.StatusReason = "无线网卡射频开关已关闭（软件或硬件禁用）。";
                        return snapshot;
                    }

                    // 映射标准接口状态。
                    switch (selected.State)
                    {
                        case NativeWlanInterop.WlanInterfaceState.Connected:
                            snapshot.State = WifiConnectionState.Connected;
                            if (TryQueryCurrentConnection(m_wlanHandle, selected.InterfaceGuid, out NativeWlanInterop.WlanConnectionAttributesRaw connAttrs, out int queryError))
                            {
                                snapshot.CurrentSsid = DecodeSsid(connAttrs.AssociationAttributes.Dot11Ssid);
                                snapshot.ProfileName = connAttrs.ProfileName ?? string.Empty;
                                snapshot.SignalQuality = connAttrs.AssociationAttributes.WlanSignalQuality;
                                snapshot.StatusReason = "已连接至 " + snapshot.CurrentSsid + "（信号 " + snapshot.SignalQuality + "%）。";
                            }
                            else
                            {
                                snapshot.NativeErrorCode = queryError;
                                snapshot.StatusReason = "接口显示已连接，但查询关联属性失败，错误码: " + queryError;
                            }
                            break;

                        case NativeWlanInterop.WlanInterfaceState.Disconnected:
                        case NativeWlanInterop.WlanInterfaceState.Disconnecting:
                            snapshot.State = WifiConnectionState.Disconnected;
                            snapshot.StatusReason = "无线网卡未连接到任何 Wi-Fi 网络。";
                            break;

                        case NativeWlanInterop.WlanInterfaceState.Associating:
                        case NativeWlanInterop.WlanInterfaceState.Authenticating:
                        case NativeWlanInterop.WlanInterfaceState.Discovering:
                            snapshot.State = WifiConnectionState.Disconnected;
                            snapshot.IsConnecting = true;
                            snapshot.StatusReason = "无线网卡正在连接或扫描中 (" + selected.State + ")。";
                            break;

                        case NativeWlanInterop.WlanInterfaceState.AdHocNetworkFormed:
                            snapshot.State = WifiConnectionState.Connected;
                            snapshot.StatusReason = "无线网卡处于临时网络 (Ad-Hoc) 状态。";
                            break;

                        case NativeWlanInterop.WlanInterfaceState.NotReady:
                            snapshot.State = WifiConnectionState.AdapterUnavailable;
                            snapshot.StatusReason = "无线网卡尚未就绪 (NotReady)，可能正在初始化或驱动重置中。";
                            break;

                        default:
                            snapshot.State = WifiConnectionState.Unknown;
                            snapshot.StatusReason = "接口返回未定义状态值: " + selected.State;
                            break;
                    }

                    return snapshot;
                }
                catch (Exception ex)
                {
                    snapshot.State = WifiConnectionState.Unknown;
                    snapshot.StatusReason = "查询无线状态时发生异常: " + ex.Message;
                    return snapshot;
                }
                finally
                {
                    if (listPtr != IntPtr.Zero)
                    {
                        NativeWlanInterop.WlanFreeMemory(listPtr);
                    }
                }
            }
        }

        /// <summary>
        /// 获取指定接口已保存的 WLAN 配置文件名称列表（不包含密钥信息）。
        /// </summary>
        /// <param name="interfaceName">目标无线网卡名、描述或 GUID。</param>
        /// <returns>配置文件名集合。</returns>
        public IReadOnlyList<string> GetSavedProfiles(string interfaceName)
        {
            List<string> profiles = new List<string>();
            if (!EnsureHandleInitialized(out _))
            {
                return profiles.AsReadOnly();
            }

            Dictionary<Guid, NetworkInterface> nicMap = BuildNetworkInterfaceGuidMap();

            lock (m_handleLock)
            {
                if (!TryFindInterfaceGuidUnsafe(m_wlanHandle, nicMap, interfaceName, out Guid interfaceGuid, out _))
                {
                    return profiles.AsReadOnly();
                }

                profiles.AddRange(GetProfileNamesUnsafe(m_wlanHandle, interfaceGuid));
            }

            return profiles.AsReadOnly();
        }

        /// <summary>
        /// 发起无线连接请求，优先通过 Native WLAN API 并使用系统已保存配置进行连接。
        /// </summary>
        /// <param name="interfaceName">目标无线网卡接口名或 GUID。</param>
        /// <param name="targetSsid">期望连接的目标 SSID。</param>
        /// <param name="allowAnySavedProfile">是否允许回退到其他可用已保存配置。</param>
        /// <param name="allowNetshFallback">Native API 异常时是否允许 netsh 辅助。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>连接请求提交结果。</returns>
        public async Task<WifiConnectResult> ConnectAsync(
            string interfaceName,
            string targetSsid,
            bool allowAnySavedProfile,
            bool allowNetshFallback,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!EnsureHandleInitialized(out int openError))
            {
                return new WifiConnectResult(
                    false,
                    openError,
                    string.Empty,
                    targetSsid,
                    "无法打开 WLAN 句柄，错误码: " + openError + " (" + GetWin32ErrorMessage(openError) + ")");
            }

            Guid interfaceGuid = Guid.Empty;
            string resolvedInterfaceName = interfaceName ?? string.Empty;
            string selectedProfileName = string.Empty;
            string effectiveTargetSsid = targetSsid ?? string.Empty;

            lock (m_handleLock)
            {
                Dictionary<Guid, NetworkInterface> nicMap = BuildNetworkInterfaceGuidMap();
                if (!TryFindInterfaceGuidUnsafe(m_wlanHandle, nicMap, interfaceName, out interfaceGuid, out resolvedInterfaceName))
                {
                    return new WifiConnectResult(
                        false,
                        NativeWlanInterop.kErrorNotFound,
                        string.Empty,
                        targetSsid,
                        "未找到目标无线网卡接口: " + (string.IsNullOrWhiteSpace(interfaceName) ? "<默认>" : interfaceName));
                }

                // 优先精确匹配包含目标 SSID 的已保存配置文件。
                if (!string.IsNullOrWhiteSpace(targetSsid))
                {
                    selectedProfileName = FindMatchingProfileForSsidUnsafe(m_wlanHandle, interfaceGuid, targetSsid);
                }

                // 若配置允许且未匹配到指定 SSID，从当前可用网络中选择信号最强且已有配置的网络。
                if (string.IsNullOrEmpty(selectedProfileName) && allowAnySavedProfile)
                {
                    if (TryPickBestAvailableSavedProfileUnsafe(m_wlanHandle, interfaceGuid, out string candidateProfile, out string candidateSsid))
                    {
                        selectedProfileName = candidateProfile;
                        if (string.IsNullOrWhiteSpace(effectiveTargetSsid))
                        {
                            effectiveTargetSsid = candidateSsid;
                        }
                    }
                    else
                    {
                        List<string> savedProfiles = GetProfileNamesUnsafe(m_wlanHandle, interfaceGuid);
                        if (savedProfiles.Count > 0)
                        {
                            selectedProfileName = savedProfiles[0];
                        }
                    }
                }

                if (string.IsNullOrEmpty(selectedProfileName))
                {
                    return new WifiConnectResult(
                        false,
                        NativeWlanInterop.kErrorNotFound,
                        string.Empty,
                        effectiveTargetSsid,
                        string.IsNullOrWhiteSpace(targetSsid)
                            ? "未指定 TargetSSID 且未找到可用的已保存 WLAN 配置文件。"
                            : "系统中未找到目标 SSID \"" + targetSsid + "\" 对应的已保存 WLAN 配置文件。");
                }

                int connectError = InvokeNativeWlanConnectUnsafe(m_wlanHandle, interfaceGuid, selectedProfileName, effectiveTargetSsid);
                if (connectError == NativeWlanInterop.kErrorSuccess)
                {
                    return new WifiConnectResult(
                        true,
                        0,
                        selectedProfileName,
                        effectiveTargetSsid,
                        "已通过 Native WLAN API 提交连接请求，配置文件: " + selectedProfileName);
                }

                HandleApiErrorCode(connectError);

                if (!allowNetshFallback)
                {
                    return new WifiConnectResult(
                        false,
                        connectError,
                        selectedProfileName,
                        effectiveTargetSsid,
                        "WlanConnect 返回错误码: " + connectError + " (" + GetWin32ErrorMessage(connectError) + ")");
                }
            }

            // 仅当 Native API 失败且明确允许 netsh 辅助时，执行带超时的 netsh 命令辅助连接。
            if (allowNetshFallback && !string.IsNullOrEmpty(selectedProfileName))
            {
                return await TryConnectWithNetshAsync(resolvedInterfaceName, selectedProfileName, effectiveTargetSsid, cancellationToken)
                    .ConfigureAwait(false);
            }

            return new WifiConnectResult(false, -1, selectedProfileName, effectiveTargetSsid, "发起无线连接失败。");
        }

        /// <summary>
        /// 尝试重新启用被禁用的无线网卡（需要管理员权限）。
        /// </summary>
        /// <param name="interfaceName">无线网卡名称、描述或 GUID。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>操作执行结果。</returns>
        public async Task<WifiConnectResult> TryEnableAdapterAsync(string interfaceName, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!IsRunningAsAdministrator())
            {
                return new WifiConnectResult(
                    false,
                    5,
                    string.Empty,
                    string.Empty,
                    "当前进程不具备管理员权限，无法自动启用被禁用的无线网卡。");
            }

            if (!string.IsNullOrWhiteSpace(interfaceName))
            {
                string escapedName = EscapeNetshArg(interfaceName);
                string args = "interface set interface name=\"" + escapedName + "\" admin=enabled";
                CommandExecutionResult cmdResult = await m_commandRunner
                    .RunAsync("netsh.exe", args, kCommandTimeoutMs, cancellationToken)
                    .ConfigureAwait(false);

                if (!cmdResult.TimedOut && cmdResult.ExitCode == 0)
                {
                    return new WifiConnectResult(true, 0, string.Empty, string.Empty, "已尝试通过系统命令启用网卡: " + interfaceName);
                }
            }

            // 回退尝试通过 WMI 启用匹配网卡。
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                    "SELECT NetConnectionID, Name, ConfigManagerErrorCode, NetEnabled FROM Win32_NetworkAdapter"))
                {
                    foreach (ManagementObject adapter in searcher.Get())
                    {
                        string netConnId = adapter["NetConnectionID"] as string ?? string.Empty;
                        string name = adapter["Name"] as string ?? string.Empty;
                        bool looksWireless = IsLikelyWirelessName(netConnId) || IsLikelyWirelessName(name);
                        bool matchesTarget = string.IsNullOrWhiteSpace(interfaceName)
                            ? looksWireless
                            : (string.Equals(netConnId, interfaceName, StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(name, interfaceName, StringComparison.OrdinalIgnoreCase));

                        if (!matchesTarget)
                        {
                            continue;
                        }

                        object retVal = adapter.InvokeMethod("Enable", null);
                        uint code = retVal != null ? Convert.ToUInt32(retVal) : 1;
                        if (code == 0)
                        {
                            return new WifiConnectResult(true, 0, string.Empty, string.Empty, "已通过 WMI 启用无线网卡: " + (string.IsNullOrEmpty(netConnId) ? name : netConnId));
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                return new WifiConnectResult(false, -1, string.Empty, string.Empty, "尝试启用无线网卡异常: " + ex.Message);
            }

            return new WifiConnectResult(false, -1, string.Empty, string.Empty, "未能启用无线网卡，请检查设备管理器状态或权限。");
        }

        /// <summary>
        /// 检查当前进程是否以管理员身份运行。
        /// </summary>
        /// <returns>若为管理员权限则返回 true。</returns>
        public bool IsRunningAsAdministrator()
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

        /// <summary>
        /// 释放 Native WLAN 句柄与通知订阅。
        /// </summary>
        public void Dispose()
        {
            lock (m_handleLock)
            {
                if (m_disposed)
                {
                    return;
                }

                m_disposed = true;
                CloseHandleUnsafe();
            }
        }

        private bool EnsureHandleInitialized(out int errorCode)
        {
            errorCode = NativeWlanInterop.kErrorSuccess;

            lock (m_handleLock)
            {
                if (m_disposed)
                {
                    errorCode = NativeWlanInterop.kErrorInvalidHandle;
                    return false;
                }

                if (m_wlanHandle != IntPtr.Zero)
                {
                    return true;
                }

                errorCode = NativeWlanInterop.WlanOpenHandle(
                    NativeWlanInterop.kWlanApiVersion2,
                    IntPtr.Zero,
                    out _,
                    out IntPtr handle);

                if (errorCode != NativeWlanInterop.kErrorSuccess || handle == IntPtr.Zero)
                {
                    m_wlanHandle = IntPtr.Zero;
                    m_notificationsRegistered = false;
                    return false;
                }

                m_wlanHandle = handle;
                TryRegisterNotificationsUnsafe();
                return true;
            }
        }

        private void TryRegisterNotificationsUnsafe()
        {
            if (m_notificationsRegistered || m_wlanHandle == IntPtr.Zero)
            {
                return;
            }

            int result = NativeWlanInterop.WlanRegisterNotification(
                m_wlanHandle,
                NativeWlanInterop.kWlanNotificationSourceAcmAndMsm,
                true,
                m_notificationCallback,
                IntPtr.Zero,
                IntPtr.Zero,
                out _);

            if (result == NativeWlanInterop.kErrorSuccess)
            {
                m_notificationsRegistered = true;
            }
            else if (m_logger != null)
            {
                m_logger.Warning(kModuleName, WatchdogEventType.SystemAnomaly, "注册 WLAN 异步通知失败，将依赖定时轮询监控，错误码: " + result);
            }
        }

        private void HandleApiErrorCode(int errorCode)
        {
            if (errorCode == NativeWlanInterop.kErrorInvalidHandle ||
                errorCode == NativeWlanInterop.kErrorServiceNotActive ||
                errorCode == NativeWlanInterop.kRpcServerUnavailable)
            {
                CloseHandleUnsafe();
            }
        }

        private void CloseHandleUnsafe()
        {
            if (m_wlanHandle != IntPtr.Zero)
            {
                try
                {
                    if (m_notificationsRegistered)
                    {
                        NativeWlanInterop.WlanRegisterNotification(
                            m_wlanHandle,
                            NativeWlanInterop.kWlanNotificationSourceNone,
                            false,
                            null,
                            IntPtr.Zero,
                            IntPtr.Zero,
                            out _);
                    }

                    NativeWlanInterop.WlanCloseHandle(m_wlanHandle, IntPtr.Zero);
                }
                catch (Exception)
                {
                }
                finally
                {
                    m_wlanHandle = IntPtr.Zero;
                    m_notificationsRegistered = false;
                }
            }
        }

        private void OnNativeWlanNotification(ref NativeWlanInterop.WlanNotificationDataRaw data, IntPtr context)
        {
            try
            {
                if (data.NotificationSource != NativeWlanInterop.kWlanNotificationSourceAcm)
                {
                    return;
                }

                WifiEventKind kind;
                string desc;

                switch (data.NotificationCode)
                {
                    case NativeWlanInterop.kWlanAcmConnectionComplete:
                        kind = WifiEventKind.ConnectionComplete;
                        desc = "WLAN ACM 连接完成通知";
                        break;

                    case NativeWlanInterop.kWlanAcmDisconnected:
                        kind = WifiEventKind.Disconnected;
                        desc = "WLAN ACM 连接已断开通知";
                        break;

                    case NativeWlanInterop.kWlanAcmInterfaceArrival:
                        kind = WifiEventKind.InterfaceArrival;
                        desc = "WLAN 无线接口到达通知";
                        break;

                    case NativeWlanInterop.kWlanAcmInterfaceRemoval:
                        kind = WifiEventKind.InterfaceRemoval;
                        desc = "WLAN 无线接口移除通知";
                        break;

                    case NativeWlanInterop.kWlanAcmConnectionAttemptFail:
                        kind = WifiEventKind.ConnectionAttemptFailed;
                        desc = "WLAN 连接尝试失败通知";
                        break;

                    default:
                        return;
                }

                EventHandler<WifiStateChangedEventArgs> handler = WifiStateChanged;
                if (handler != null)
                {
                    handler(this, new WifiStateChangedEventArgs(kind, data.InterfaceGuid, data.NotificationCode, desc));
                }
            }
            catch (Exception)
            {
                // 系统回调线程绝不能抛出未捕获异常。
            }
        }

        private async Task<WifiConnectResult> TryConnectWithNetshAsync(
            string interfaceName,
            string profileName,
            string targetSsid,
            CancellationToken cancellationToken)
        {
            StringBuilder args = new StringBuilder();
            args.Append("wlan connect name=\"");
            args.Append(EscapeNetshArg(profileName));
            args.Append("\"");

            if (!string.IsNullOrWhiteSpace(targetSsid))
            {
                args.Append(" ssid=\"");
                args.Append(EscapeNetshArg(targetSsid));
                args.Append("\"");
            }

            if (!string.IsNullOrWhiteSpace(interfaceName))
            {
                args.Append(" interface=\"");
                args.Append(EscapeNetshArg(interfaceName));
                args.Append("\"");
            }

            CommandExecutionResult result = await m_commandRunner
                .RunAsync("netsh.exe", args.ToString(), kCommandTimeoutMs, cancellationToken)
                .ConfigureAwait(false);

            if (!result.TimedOut && result.ExitCode == 0)
            {
                return new WifiConnectResult(
                    true,
                    0,
                    profileName,
                    targetSsid,
                    "已通过 netsh 辅助命令提交连接请求，配置文件: " + profileName);
            }

            return new WifiConnectResult(
                false,
                result.ExitCode,
                profileName,
                targetSsid,
                "netsh 辅助连接失败（ExitCode=" + result.ExitCode + "）: " + result.StandardError + " " + result.StandardOutput);
        }

        private static int InvokeNativeWlanConnectUnsafe(IntPtr wlanHandle, Guid interfaceGuid, string profileName, string targetSsid)
        {
            IntPtr ssidPtr = IntPtr.Zero;
            try
            {
                if (!string.IsNullOrEmpty(targetSsid))
                {
                    byte[] ssidBytes = Encoding.UTF8.GetBytes(targetSsid);
                    if (ssidBytes.Length > 0 && ssidBytes.Length <= 32)
                    {
                        NativeWlanInterop.Dot11SsidRaw ssidStruct = new NativeWlanInterop.Dot11SsidRaw
                        {
                            SsidLength = (uint)ssidBytes.Length,
                            SsidBytes = new byte[32]
                        };
                        Array.Copy(ssidBytes, ssidStruct.SsidBytes, ssidBytes.Length);
                        ssidPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(NativeWlanInterop.Dot11SsidRaw)));
                        Marshal.StructureToPtr(ssidStruct, ssidPtr, false);
                    }
                }

                NativeWlanInterop.WlanConnectionParametersRaw parameters = new NativeWlanInterop.WlanConnectionParametersRaw
                {
                    ConnectionMode = NativeWlanInterop.WlanConnectionMode.Profile,
                    Profile = profileName,
                    Dot11SsidPtr = ssidPtr,
                    DesiredBssidListPtr = IntPtr.Zero,
                    Dot11BssType = NativeWlanInterop.Dot11BssType.Infrastructure,
                    Flags = 0
                };

                return NativeWlanInterop.WlanConnect(wlanHandle, ref interfaceGuid, ref parameters, IntPtr.Zero);
            }
            finally
            {
                if (ssidPtr != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(ssidPtr);
                }
            }
        }

        private static string FindMatchingProfileForSsidUnsafe(IntPtr wlanHandle, Guid interfaceGuid, string targetSsid)
        {
            List<string> profileNames = GetProfileNamesUnsafe(wlanHandle, interfaceGuid);

            // 首先优先尝试名称完全一致的配置文件（Windows 默认配置名通常等于 SSID）。
            foreach (string name in profileNames)
            {
                if (string.Equals(name, targetSsid, StringComparison.Ordinal))
                {
                    return name;
                }
            }

            // 其次读取无密钥 XML 匹配实际 SSID 节点，以兼容名称与 SSID 不同的配置文件。
            foreach (string name in profileNames)
            {
                string profileSsid = TryExtractSsidFromProfileXmlUnsafe(wlanHandle, interfaceGuid, name);
                if (string.Equals(profileSsid, targetSsid, StringComparison.Ordinal))
                {
                    return name;
                }
            }

            // 大小写不敏感的兜底匹配。
            foreach (string name in profileNames)
            {
                if (string.Equals(name, targetSsid, StringComparison.OrdinalIgnoreCase))
                {
                    return name;
                }
            }

            return string.Empty;
        }

        private static string TryExtractSsidFromProfileXmlUnsafe(IntPtr wlanHandle, Guid interfaceGuid, string profileName)
        {
            IntPtr xmlPtr = IntPtr.Zero;
            try
            {
                // flags 传 0，绝不请求明文密钥字段。
                uint flags = 0;
                int err = NativeWlanInterop.WlanGetProfile(wlanHandle, ref interfaceGuid, profileName, IntPtr.Zero, out xmlPtr, ref flags, out _);
                if (err != NativeWlanInterop.kErrorSuccess || xmlPtr == IntPtr.Zero)
                {
                    return string.Empty;
                }

                string xmlText = Marshal.PtrToStringUni(xmlPtr);
                if (string.IsNullOrWhiteSpace(xmlText))
                {
                    return string.Empty;
                }

                XDocument doc = XDocument.Parse(xmlText);
                XNamespace ns = doc.Root != null ? doc.Root.Name.Namespace : XNamespace.None;
                XElement ssidNameElement = doc.Root?
                    .Element(ns + "SSIDConfig")?
                    .Element(ns + "SSID")?
                    .Element(ns + "name");

                return ssidNameElement != null ? ssidNameElement.Value : string.Empty;
            }
            catch (Exception)
            {
                return string.Empty;
            }
            finally
            {
                if (xmlPtr != IntPtr.Zero)
                {
                    NativeWlanInterop.WlanFreeMemory(xmlPtr);
                }
            }
        }

        private static bool TryPickBestAvailableSavedProfileUnsafe(
            IntPtr wlanHandle,
            Guid interfaceGuid,
            out string profileName,
            out string ssid)
        {
            profileName = string.Empty;
            ssid = string.Empty;
            IntPtr listPtr = IntPtr.Zero;

            try
            {
                int err = NativeWlanInterop.WlanGetAvailableNetworkList(wlanHandle, ref interfaceGuid, 0, IntPtr.Zero, out listPtr);
                if (err != NativeWlanInterop.kErrorSuccess || listPtr == IntPtr.Zero)
                {
                    return false;
                }

                int count = Marshal.ReadInt32(listPtr, 0);
                IntPtr itemPtr = IntPtr.Add(listPtr, 8);
                int itemSize = Marshal.SizeOf(typeof(NativeWlanInterop.WlanAvailableNetworkRaw));

                uint bestSignal = 0;
                bool found = false;

                for (int i = 0; i < count; i++)
                {
                    NativeWlanInterop.WlanAvailableNetworkRaw net = (NativeWlanInterop.WlanAvailableNetworkRaw)Marshal.PtrToStructure(
                        itemPtr,
                        typeof(NativeWlanInterop.WlanAvailableNetworkRaw));
                    itemPtr = IntPtr.Add(itemPtr, itemSize);

                    bool hasProfile = (net.Flags & NativeWlanInterop.kWlanAvailableNetworkHasProfile) != 0;
                    if (!hasProfile || !net.NetworkConnectable || string.IsNullOrWhiteSpace(net.ProfileName))
                    {
                        continue;
                    }

                    if (!found || net.WlanSignalQuality > bestSignal)
                    {
                        bestSignal = net.WlanSignalQuality;
                        profileName = net.ProfileName;
                        ssid = DecodeSsid(net.Dot11Ssid);
                        found = true;
                    }
                }

                return found;
            }
            finally
            {
                if (listPtr != IntPtr.Zero)
                {
                    NativeWlanInterop.WlanFreeMemory(listPtr);
                }
            }
        }

        private static List<string> GetProfileNamesUnsafe(IntPtr wlanHandle, Guid interfaceGuid)
        {
            List<string> profiles = new List<string>();
            IntPtr profileListPtr = IntPtr.Zero;

            try
            {
                int err = NativeWlanInterop.WlanGetProfileList(wlanHandle, ref interfaceGuid, IntPtr.Zero, out profileListPtr);
                if (err != NativeWlanInterop.kErrorSuccess || profileListPtr == IntPtr.Zero)
                {
                    return profiles;
                }

                int count = Marshal.ReadInt32(profileListPtr, 0);
                IntPtr itemPtr = IntPtr.Add(profileListPtr, 8);
                int itemSize = Marshal.SizeOf(typeof(NativeWlanInterop.WlanProfileInfoRaw));

                for (int i = 0; i < count; i++)
                {
                    NativeWlanInterop.WlanProfileInfoRaw info = (NativeWlanInterop.WlanProfileInfoRaw)Marshal.PtrToStructure(
                        itemPtr,
                        typeof(NativeWlanInterop.WlanProfileInfoRaw));
                    itemPtr = IntPtr.Add(itemPtr, itemSize);

                    if (!string.IsNullOrWhiteSpace(info.ProfileName))
                    {
                        profiles.Add(info.ProfileName);
                    }
                }
            }
            finally
            {
                if (profileListPtr != IntPtr.Zero)
                {
                    NativeWlanInterop.WlanFreeMemory(profileListPtr);
                }
            }

            return profiles;
        }

        private static bool TryFindInterfaceGuidUnsafe(
            IntPtr wlanHandle,
            Dictionary<Guid, NetworkInterface> nicMap,
            string interfaceName,
            out Guid interfaceGuid,
            out string resolvedName)
        {
            interfaceGuid = Guid.Empty;
            resolvedName = string.Empty;
            IntPtr listPtr = IntPtr.Zero;

            try
            {
                int err = NativeWlanInterop.WlanEnumInterfaces(wlanHandle, IntPtr.Zero, out listPtr);
                if (err != NativeWlanInterop.kErrorSuccess || listPtr == IntPtr.Zero)
                {
                    return false;
                }

                int count = Marshal.ReadInt32(listPtr, 0);
                List<NativeWlanInterop.WlanInterfaceInfoRaw> interfaces = new List<NativeWlanInterop.WlanInterfaceInfoRaw>();
                IntPtr itemPtr = IntPtr.Add(listPtr, 8);
                int itemSize = Marshal.SizeOf(typeof(NativeWlanInterop.WlanInterfaceInfoRaw));

                for (int i = 0; i < count; i++)
                {
                    interfaces.Add((NativeWlanInterop.WlanInterfaceInfoRaw)Marshal.PtrToStructure(
                        itemPtr,
                        typeof(NativeWlanInterop.WlanInterfaceInfoRaw)));
                    itemPtr = IntPtr.Add(itemPtr, itemSize);
                }

                if (TrySelectInterface(interfaces, nicMap, interfaceName, out NativeWlanInterop.WlanInterfaceInfoRaw selected, out resolvedName))
                {
                    interfaceGuid = selected.InterfaceGuid;
                    return true;
                }

                return false;
            }
            finally
            {
                if (listPtr != IntPtr.Zero)
                {
                    NativeWlanInterop.WlanFreeMemory(listPtr);
                }
            }
        }

        private static bool TrySelectInterface(
            List<NativeWlanInterop.WlanInterfaceInfoRaw> interfaces,
            Dictionary<Guid, NetworkInterface> nicMap,
            string requestedName,
            out NativeWlanInterop.WlanInterfaceInfoRaw selected,
            out string resolvedName)
        {
            selected = default(NativeWlanInterop.WlanInterfaceInfoRaw);
            resolvedName = string.Empty;

            if (interfaces == null || interfaces.Count == 0)
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(requestedName))
            {
                selected = interfaces[0];
                resolvedName = ResolveNicName(nicMap, selected);
                return true;
            }

            string target = requestedName.Trim();
            bool parsedGuidSuccess = Guid.TryParse(target, out Guid targetGuid);

            foreach (NativeWlanInterop.WlanInterfaceInfoRaw item in interfaces)
            {
                string nicName = ResolveNicName(nicMap, item);
                if ((parsedGuidSuccess && item.InterfaceGuid == targetGuid) ||
                    string.Equals(nicName, target, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(item.InterfaceDescription, target, StringComparison.OrdinalIgnoreCase))
                {
                    selected = item;
                    resolvedName = nicName;
                    return true;
                }
            }

            // 兼容模糊匹配描述文本（如仅配置网卡型号关键字）。
            foreach (NativeWlanInterop.WlanInterfaceInfoRaw item in interfaces)
            {
                string nicName = ResolveNicName(nicMap, item);
                if (nicName.IndexOf(target, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (!string.IsNullOrEmpty(item.InterfaceDescription) &&
                     item.InterfaceDescription.IndexOf(target, StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    selected = item;
                    resolvedName = nicName;
                    return true;
                }
            }

            return false;
        }

        private static string ResolveNicName(
            Dictionary<Guid, NetworkInterface> nicMap,
            NativeWlanInterop.WlanInterfaceInfoRaw raw)
        {
            if (nicMap != null && nicMap.TryGetValue(raw.InterfaceGuid, out NetworkInterface nic))
            {
                return nic.Name;
            }

            return raw.InterfaceDescription ?? string.Empty;
        }

        private static bool TryQueryCurrentConnection(
            IntPtr wlanHandle,
            Guid interfaceGuid,
            out NativeWlanInterop.WlanConnectionAttributesRaw attributes,
            out int errorCode)
        {
            attributes = default(NativeWlanInterop.WlanConnectionAttributesRaw);
            IntPtr dataPtr = IntPtr.Zero;

            try
            {
                errorCode = NativeWlanInterop.WlanQueryInterface(
                    wlanHandle,
                    ref interfaceGuid,
                    NativeWlanInterop.kWlanIntfOpcodeCurrentConnection,
                    IntPtr.Zero,
                    out _,
                    out dataPtr,
                    out _);

                if (errorCode != NativeWlanInterop.kErrorSuccess || dataPtr == IntPtr.Zero)
                {
                    return false;
                }

                attributes = (NativeWlanInterop.WlanConnectionAttributesRaw)Marshal.PtrToStructure(
                    dataPtr,
                    typeof(NativeWlanInterop.WlanConnectionAttributesRaw));
                return true;
            }
            finally
            {
                if (dataPtr != IntPtr.Zero)
                {
                    NativeWlanInterop.WlanFreeMemory(dataPtr);
                }
            }
        }

        private static bool IsRadioDisabled(IntPtr wlanHandle, Guid interfaceGuid)
        {
            IntPtr dataPtr = IntPtr.Zero;
            try
            {
                int err = NativeWlanInterop.WlanQueryInterface(
                    wlanHandle,
                    ref interfaceGuid,
                    NativeWlanInterop.kWlanIntfOpcodeRadioState,
                    IntPtr.Zero,
                    out uint dataSize,
                    out dataPtr,
                    out _);

                if (err != NativeWlanInterop.kErrorSuccess || dataPtr == IntPtr.Zero || dataSize < 16)
                {
                    return false;
                }

                int phyCount = Marshal.ReadInt32(dataPtr, 0);
                if (phyCount <= 0)
                {
                    return false;
                }

                int maxCount = Math.Min(phyCount, 64);
                int phySize = Marshal.SizeOf(typeof(NativeWlanInterop.WlanPhyRadioStateRaw));
                IntPtr itemPtr = IntPtr.Add(dataPtr, 4);

                bool anyExplicitlyOff = false;
                for (int i = 0; i < maxCount; i++)
                {
                    NativeWlanInterop.WlanPhyRadioStateRaw phy = (NativeWlanInterop.WlanPhyRadioStateRaw)Marshal.PtrToStructure(
                        itemPtr,
                        typeof(NativeWlanInterop.WlanPhyRadioStateRaw));
                    itemPtr = IntPtr.Add(itemPtr, phySize);

                    // 只要存在任一 PHY 处于开启状态，就不判定为射频关闭。
                    if (phy.SoftwareRadioState == NativeWlanInterop.kDot11RadioStateOn &&
                        phy.HardwareRadioState == NativeWlanInterop.kDot11RadioStateOn)
                    {
                        return false;
                    }

                    if (phy.SoftwareRadioState == NativeWlanInterop.kDot11RadioStateOff ||
                        phy.HardwareRadioState == NativeWlanInterop.kDot11RadioStateOff)
                    {
                        anyExplicitlyOff = true;
                    }
                }

                return anyExplicitlyOff;
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                if (dataPtr != IntPtr.Zero)
                {
                    NativeWlanInterop.WlanFreeMemory(dataPtr);
                }
            }
        }

        private static bool TryDetectDisabledWirelessAdapterViaWmi(string targetInterfaceName, out string adapterDescription)
        {
            adapterDescription = string.Empty;
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                    "SELECT NetConnectionID, Name, GUID, NetEnabled, ConfigManagerErrorCode FROM Win32_NetworkAdapter"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        string netConnId = obj["NetConnectionID"] as string ?? string.Empty;
                        string name = obj["Name"] as string ?? string.Empty;
                        string guid = obj["GUID"] as string ?? string.Empty;

                        uint errorCode = obj["ConfigManagerErrorCode"] != null ? Convert.ToUInt32(obj["ConfigManagerErrorCode"]) : 0;
                        bool isDisabled = errorCode == 22;

                        if (!isDisabled && obj["NetEnabled"] != null && !Convert.ToBoolean(obj["NetEnabled"]))
                        {
                            // 若硬件存在但 NetEnabled=false，也可能是被禁用。
                            if (!string.IsNullOrEmpty(netConnId))
                            {
                                isDisabled = true;
                            }
                        }

                        if (!isDisabled)
                        {
                            continue;
                        }

                        bool isMatch = string.IsNullOrWhiteSpace(targetInterfaceName)
                            ? (IsLikelyWirelessName(netConnId) || IsLikelyWirelessName(name))
                            : (string.Equals(netConnId, targetInterfaceName, StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(name, targetInterfaceName, StringComparison.OrdinalIgnoreCase) ||
                               guid.IndexOf(targetInterfaceName, StringComparison.OrdinalIgnoreCase) >= 0);

                        if (isMatch)
                        {
                            adapterDescription = string.IsNullOrEmpty(netConnId) ? name : netConnId + " (" + name + ")";
                            return true;
                        }
                    }
                }
            }
            catch (Exception)
            {
                // WMI 查询失败不影响主流程容错判断。
            }

            return false;
        }

        private static Dictionary<Guid, NetworkInterface> BuildNetworkInterfaceGuidMap()
        {
            Dictionary<Guid, NetworkInterface> map = new Dictionary<Guid, NetworkInterface>();
            try
            {
                NetworkInterface[] allInterfaces = NetworkInterface.GetAllNetworkInterfaces();
                foreach (NetworkInterface nic in allInterfaces)
                {
                    if (Guid.TryParse(nic.Id, out Guid guid))
                    {
                        map[guid] = nic;
                    }
                }
            }
            catch (Exception)
            {
            }

            return map;
        }

        private static bool IsWlanServiceRunning()
        {
            try
            {
                using (ServiceController controller = new ServiceController(kWlanServiceName))
                {
                    return controller.Status == ServiceControllerStatus.Running;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool IsWlanServiceMissingError(int errorCode)
        {
            return errorCode == NativeWlanInterop.kErrorServiceNotActive ||
                   errorCode == NativeWlanInterop.kRpcServerUnavailable;
        }

        private static bool IsLikelyWirelessName(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            return text.IndexOf("WLAN", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   text.IndexOf("Wi-Fi", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   text.IndexOf("WiFi", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   text.IndexOf("Wireless", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   text.IndexOf("802.11", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string DecodeSsid(NativeWlanInterop.Dot11SsidRaw ssidRaw)
        {
            if (ssidRaw.SsidLength == 0 || ssidRaw.SsidBytes == null)
            {
                return string.Empty;
            }

            int length = (int)Math.Min(ssidRaw.SsidLength, (uint)ssidRaw.SsidBytes.Length);
            return Encoding.UTF8.GetString(ssidRaw.SsidBytes, 0, length).TrimEnd('\0');
        }

        private static string EscapeNetshArg(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            return value.Replace("\"", "\\\"");
        }

        private static string GetWin32ErrorMessage(int errorCode)
        {
            try
            {
                return new Win32Exception(errorCode).Message;
            }
            catch (Exception)
            {
                return "Error " + errorCode;
            }
        }
    }
}
