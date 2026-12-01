using System;
using System.Runtime.InteropServices;

namespace wifiwatchdog.network
{
    /// <summary>
    /// Windows Native WLAN API (wlanapi.dll) 与电源状态通知 (powrprof.dll) 非托管 P/Invoke 封装。
    /// </summary>
    internal static class NativeWlanInterop
    {
        public const uint kWlanApiVersion2 = 2;
        public const int kErrorSuccess = 0;
        public const int kErrorInvalidHandle = 6;
        public const int kErrorServiceNotActive = 1062;
        public const int kErrorNotFound = 1168;
        public const int kRpcServerUnavailable = 1722;

        public const uint kWlanNotificationSourceNone = 0x00000000;
        public const uint kWlanNotificationSourceAcm = 0x00000008;
        public const uint kWlanNotificationSourceMsm = 0x00000010;
        public const uint kWlanNotificationSourceAcmAndMsm = kWlanNotificationSourceAcm | kWlanNotificationSourceMsm;

        public const uint kWlanIntfOpcodeRadioState = 4;
        public const uint kWlanIntfOpcodeInterfaceState = 6;
        public const uint kWlanIntfOpcodeCurrentConnection = 7;

        public const uint kWlanAcmConnectionStart = 9;
        public const uint kWlanAcmConnectionComplete = 10;
        public const uint kWlanAcmConnectionAttemptFail = 11;
        public const uint kWlanAcmInterfaceArrival = 13;
        public const uint kWlanAcmInterfaceRemoval = 14;
        public const uint kWlanAcmDisconnecting = 20;
        public const uint kWlanAcmDisconnected = 21;

        public const uint kDot11RadioStateOn = 1;
        public const uint kDot11RadioStateOff = 2;

        public const uint kWlanAvailableNetworkConnected = 0x00000001;
        public const uint kWlanAvailableNetworkHasProfile = 0x00000002;

        public const uint kDeviceNotifyCallback = 2;
        public const uint kPbtApmSuspend = 4;
        public const uint kPbtApmResumeSuspend = 7;
        public const uint kPbtApmResumeAutomatic = 18;

        /// <summary>
        /// WLAN 原生接口状态枚举（对应 Win32 WLAN_INTERFACE_STATE）。
        /// </summary>
        public enum WlanInterfaceState : uint
        {
            NotReady = 0,
            Connected = 1,
            AdHocNetworkFormed = 2,
            Disconnecting = 3,
            Disconnected = 4,
            Associating = 5,
            Discovering = 6,
            Authenticating = 7
        }

        /// <summary>
        /// WLAN 连接模式（对应 Win32 WLAN_CONNECTION_MODE）。
        /// </summary>
        public enum WlanConnectionMode : uint
        {
            Profile = 0,
            TemporaryProfile = 1,
            DiscoverySecure = 2,
            DiscoveryUnsecure = 3,
            Auto = 4,
            Invalid = 5
        }

        /// <summary>
        /// 802.11 BSS 网络类型（对应 Win32 DOT11_BSS_TYPE）。
        /// </summary>
        public enum Dot11BssType : uint
        {
            Infrastructure = 1,
            Independent = 2,
            Any = 3
        }

        /// <summary>
        /// WLAN 接口基本信息结构体（对应 Win32 WLAN_INTERFACE_INFO）。
        /// </summary>
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct WlanInterfaceInfoRaw
        {
            public Guid InterfaceGuid;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string InterfaceDescription;

            public WlanInterfaceState State;
        }

        /// <summary>
        /// 802.11 SSID 字节结构（对应 Win32 DOT11_SSID）。
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct Dot11SsidRaw
        {
            public uint SsidLength;

            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
            public byte[] SsidBytes;
        }

        /// <summary>
        /// 无线关联属性（对应 Win32 WLAN_ASSOCIATION_ATTRIBUTES）。
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct WlanAssociationAttributesRaw
        {
            public Dot11SsidRaw Dot11Ssid;
            public uint Dot11BssType;

            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)]
            public byte[] Dot11Bssid;

            public uint Dot11PhyType;
            public uint PhyIndex;
            public uint WlanSignalQuality;
            public uint RxRate;
            public uint TxRate;
        }

        /// <summary>
        /// 无线安全属性（对应 Win32 WLAN_SECURITY_ATTRIBUTES）。
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct WlanSecurityAttributesRaw
        {
            [MarshalAs(UnmanagedType.Bool)]
            public bool SecurityEnabled;

            [MarshalAs(UnmanagedType.Bool)]
            public bool OneXEnabled;

            public uint Dot11AuthAlgorithm;
            public uint Dot11CipherAlgorithm;
        }

        /// <summary>
        /// 当前无线连接属性（对应 Win32 WLAN_CONNECTION_ATTRIBUTES）。
        /// </summary>
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct WlanConnectionAttributesRaw
        {
            public WlanInterfaceState State;
            public WlanConnectionMode ConnectionMode;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string ProfileName;

            public WlanAssociationAttributesRaw AssociationAttributes;
            public WlanSecurityAttributesRaw SecurityAttributes;
        }

        /// <summary>
        /// 单个 PHY 无线电开关状态（对应 Win32 WLAN_PHY_RADIO_STATE）。
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct WlanPhyRadioStateRaw
        {
            public uint PhyIndex;
            public uint SoftwareRadioState;
            public uint HardwareRadioState;
        }

        /// <summary>
        /// 已保存配置文件元数据（对应 Win32 WLAN_PROFILE_INFO）。
        /// </summary>
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct WlanProfileInfoRaw
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string ProfileName;

            public uint Flags;
        }

        /// <summary>
        /// 可用无线网络列表条目（对应 Win32 WLAN_AVAILABLE_NETWORK）。
        /// </summary>
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct WlanAvailableNetworkRaw
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string ProfileName;

            public Dot11SsidRaw Dot11Ssid;
            public uint Dot11BssType;
            public uint NumberOfBssids;

            [MarshalAs(UnmanagedType.Bool)]
            public bool NetworkConnectable;

            public uint NotConnectableReason;
            public uint NumberOfPhyTypes;

            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
            public uint[] Dot11PhyTypes;

            [MarshalAs(UnmanagedType.Bool)]
            public bool MorePhyTypes;

            public uint WlanSignalQuality;

            [MarshalAs(UnmanagedType.Bool)]
            public bool SecurityEnabled;

            public uint DefaultAuthAlgorithm;
            public uint DefaultCipherAlgorithm;
            public uint Flags;
            public uint Reserved;
        }

        /// <summary>
        /// 连接请求参数（对应 Win32 WLAN_CONNECTION_PARAMETERS）。
        /// </summary>
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct WlanConnectionParametersRaw
        {
            public WlanConnectionMode ConnectionMode;

            [MarshalAs(UnmanagedType.LPWStr)]
            public string Profile;

            public IntPtr Dot11SsidPtr;
            public IntPtr DesiredBssidListPtr;
            public Dot11BssType Dot11BssType;
            public uint Flags;
        }

        /// <summary>
        /// WLAN 异步状态通知回调结构（对应 Win32 WLAN_NOTIFICATION_DATA）。
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct WlanNotificationDataRaw
        {
            public uint NotificationSource;
            public uint NotificationCode;
            public Guid InterfaceGuid;
            public uint DataSize;
            public IntPtr DataPtr;
        }

        /// <summary>
        /// WLAN 事件通知非托管回调委托。
        /// </summary>
        /// <param name="notificationData">事件数据结构体指针引用。</param>
        /// <param name="context">注册时传入的上下文指针。</param>
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        public delegate void WlanNotificationCallback(ref WlanNotificationDataRaw notificationData, IntPtr context);

        /// <summary>
        /// 电源挂起/唤醒通知回调函数委托。
        /// </summary>
        /// <param name="context">上下文指针。</param>
        /// <param name="type">电源事件类型（如 PBT_APMSUSPEND、PBT_APMRESUMEAUTOMATIC）。</param>
        /// <param name="setting">附加设置指针。</param>
        /// <returns>Win32 返回码。</returns>
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        public delegate uint DeviceNotifyCallbackRoutine(IntPtr context, uint type, IntPtr setting);

        /// <summary>
        /// 电源回调订阅参数（对应 Win32 DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS）。
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct DeviceNotifySubscribeParametersRaw
        {
            public DeviceNotifyCallbackRoutine Callback;
            public IntPtr Context;
        }

        [DllImport("wlanapi.dll", SetLastError = true)]
        public static extern int WlanOpenHandle(
            uint clientVersion,
            IntPtr reserved,
            out uint negotiatedVersion,
            out IntPtr clientHandle);

        [DllImport("wlanapi.dll", SetLastError = true)]
        public static extern int WlanCloseHandle(
            IntPtr clientHandle,
            IntPtr reserved);

        [DllImport("wlanapi.dll")]
        public static extern void WlanFreeMemory(IntPtr memory);

        [DllImport("wlanapi.dll", SetLastError = true)]
        public static extern int WlanEnumInterfaces(
            IntPtr clientHandle,
            IntPtr reserved,
            out IntPtr interfaceList);

        [DllImport("wlanapi.dll", SetLastError = true)]
        public static extern int WlanQueryInterface(
            IntPtr clientHandle,
            ref Guid interfaceGuid,
            uint opCode,
            IntPtr reserved,
            out uint dataSize,
            out IntPtr data,
            out uint wlanOpcodeValueType);

        [DllImport("wlanapi.dll", SetLastError = true)]
        public static extern int WlanGetProfileList(
            IntPtr clientHandle,
            ref Guid interfaceGuid,
            IntPtr reserved,
            out IntPtr profileList);

        [DllImport("wlanapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern int WlanGetProfile(
            IntPtr clientHandle,
            ref Guid interfaceGuid,
            string profileName,
            IntPtr reserved,
            out IntPtr profileXml,
            ref uint flags,
            out uint grantedAccess);

        [DllImport("wlanapi.dll", SetLastError = true)]
        public static extern int WlanGetAvailableNetworkList(
            IntPtr clientHandle,
            ref Guid interfaceGuid,
            uint flags,
            IntPtr reserved,
            out IntPtr availableNetworkList);

        [DllImport("wlanapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern int WlanConnect(
            IntPtr clientHandle,
            ref Guid interfaceGuid,
            ref WlanConnectionParametersRaw connectionParameters,
            IntPtr reserved);

        [DllImport("wlanapi.dll", SetLastError = true)]
        public static extern int WlanRegisterNotification(
            IntPtr clientHandle,
            uint notifSource,
            [MarshalAs(UnmanagedType.Bool)] bool ignoreDuplicate,
            WlanNotificationCallback funcCallback,
            IntPtr callbackContext,
            IntPtr reserved,
            out uint prevNotifSource);

        [DllImport("powrprof.dll", SetLastError = true)]
        public static extern uint PowerRegisterSuspendResumeNotification(
            uint flags,
            ref DeviceNotifySubscribeParametersRaw recipient,
            out IntPtr registrationHandle);

        [DllImport("powrprof.dll", SetLastError = true)]
        public static extern uint PowerUnregisterSuspendResumeNotification(IntPtr registrationHandle);
    }
}
