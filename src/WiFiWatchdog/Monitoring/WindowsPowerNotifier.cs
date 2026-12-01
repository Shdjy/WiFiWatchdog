using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using wifiwatchdog.network;

namespace wifiwatchdog.monitoring
{
    /// <summary>
    /// 基于 Win32 PowerRegisterSuspendResumeNotification 与 SystemEvents 的电源及会话状态监听实现。
    /// 无需依赖 GUI 窗体即可在控制台及后台服务进程中可靠捕获系统睡眠与恢复通知。
    /// </summary>
    public sealed class WindowsPowerNotifier : ISystemPowerNotifier
    {
        private readonly object m_lock;
        private readonly NativeWlanInterop.DeviceNotifyCallbackRoutine m_powerCallbackDelegate;

        private IntPtr m_registrationHandle;
        private bool m_started;
        private bool m_sessionEventsSubscribed;
        private bool m_disposed;

        /// <summary>
        /// 当发生系统挂起、恢复或锁屏状态变更时触发。
        /// </summary>
        public event EventHandler<SystemPowerEventArgs> PowerEventOccurred;

        /// <summary>
        /// 初始化 <see cref="WindowsPowerNotifier"/> 实例。
        /// </summary>
        public WindowsPowerNotifier()
        {
            m_lock = new object();
            // 保持委托引用防止 GC 回收引发崩溃。
            m_powerCallbackDelegate = OnNativePowerCallback;
            m_registrationHandle = IntPtr.Zero;
        }

        /// <summary>
        /// 注册 Windows 电源挂起/恢复回调与用户会话切换事件。
        /// </summary>
        public void Start()
        {
            lock (m_lock)
            {
                if (m_disposed || m_started)
                {
                    return;
                }

                m_started = true;

                try
                {
                    NativeWlanInterop.DeviceNotifySubscribeParametersRaw parameters = new NativeWlanInterop.DeviceNotifySubscribeParametersRaw
                    {
                        Callback = m_powerCallbackDelegate,
                        Context = IntPtr.Zero
                    };

                    uint status = NativeWlanInterop.PowerRegisterSuspendResumeNotification(
                        NativeWlanInterop.kDeviceNotifyCallback,
                        ref parameters,
                        out IntPtr handle);

                    if (status == 0)
                    {
                        m_registrationHandle = handle;
                    }
                }
                catch (Exception)
                {
                    // 极少数受限环境若不支持该 API，由时间漂移检测与外部宿主机通知兜底。
                    m_registrationHandle = IntPtr.Zero;
                }

                try
                {
                    if (Environment.UserInteractive)
                    {
                        SystemEvents.SessionSwitch += OnSystemSessionSwitch;
                        m_sessionEventsSubscribed = true;
                    }
                }
                catch (Exception)
                {
                    m_sessionEventsSubscribed = false;
                }
            }
        }

        /// <summary>
        /// 允许 Windows Service 等宿主机主动将收到的电源广播转发至监控层。
        /// </summary>
        /// <param name="eventKind">电源事件类型。</param>
        /// <param name="detail">详细说明。</param>
        public void PublishExternalEvent(SystemPowerEventKind eventKind, string detail)
        {
            RaisePowerEvent(eventKind, detail);
        }

        /// <summary>
        /// 注销电源与会话通知句柄。
        /// </summary>
        public void Dispose()
        {
            lock (m_lock)
            {
                if (m_disposed)
                {
                    return;
                }

                m_disposed = true;

                if (m_registrationHandle != IntPtr.Zero)
                {
                    try
                    {
                        NativeWlanInterop.PowerUnregisterSuspendResumeNotification(m_registrationHandle);
                    }
                    catch (Exception)
                    {
                    }
                    finally
                    {
                        m_registrationHandle = IntPtr.Zero;
                    }
                }

                if (m_sessionEventsSubscribed)
                {
                    try
                    {
                        SystemEvents.SessionSwitch -= OnSystemSessionSwitch;
                    }
                    catch (Exception)
                    {
                    }
                    finally
                    {
                        m_sessionEventsSubscribed = false;
                    }
                }
            }
        }

        private uint OnNativePowerCallback(IntPtr context, uint type, IntPtr setting)
        {
            try
            {
                switch (type)
                {
                    case NativeWlanInterop.kPbtApmSuspend:
                        RaisePowerEvent(SystemPowerEventKind.Suspending, "系统即将进入睡眠或休眠状态 (PBT_APMSUSPEND)");
                        break;

                    case NativeWlanInterop.kPbtApmResumeSuspend:
                        RaisePowerEvent(SystemPowerEventKind.Resumed, "系统已从睡眠或休眠恢复运行 (PBT_APMRESUMESUSPEND)");
                        break;

                    case NativeWlanInterop.kPbtApmResumeAutomatic:
                        RaisePowerEvent(SystemPowerEventKind.Resumed, "系统已自动从低功耗状态唤醒 (PBT_APMRESUMEAUTOMATIC)");
                        break;
                }
            }
            catch (Exception)
            {
            }

            return 0;
        }

        private void OnSystemSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            try
            {
                if (e.Reason == SessionSwitchReason.SessionLock)
                {
                    RaisePowerEvent(SystemPowerEventKind.SessionLocked, "用户已锁定屏幕 (Win+L)，后台监控保持运行");
                }
                else if (e.Reason == SessionSwitchReason.SessionUnlock)
                {
                    RaisePowerEvent(SystemPowerEventKind.SessionUnlocked, "用户已解锁屏幕，触发即时网络巡检");
                }
            }
            catch (Exception)
            {
            }
        }

        private void RaisePowerEvent(SystemPowerEventKind kind, string detail)
        {
            EventHandler<SystemPowerEventArgs> handler = PowerEventOccurred;
            if (handler != null)
            {
                handler(this, new SystemPowerEventArgs(kind, detail));
            }
        }
    }
}
