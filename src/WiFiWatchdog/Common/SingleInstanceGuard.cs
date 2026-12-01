using System;
using System.Threading;

namespace wifiwatchdog.common
{
    /// <summary>
    /// 基于 Windows 命名互斥体（Mutex）的单实例守护实现。
    /// </summary>
    public sealed class SingleInstanceGuard : ISingleInstanceGuard
    {
        private const string kDefaultBaseName = "WiFiWatchdog_SingleInstance_Mutex";

        private readonly string m_baseName;
        private Mutex m_mutex;
        private bool m_hasHandle;
        private string m_mutexName;
        private bool m_disposed;

        /// <summary>
        /// 初始化 <see cref="SingleInstanceGuard"/> 实例。
        /// </summary>
        /// <param name="baseName">互斥锁基础名称；为空时使用默认名称。</param>
        public SingleInstanceGuard(string baseName = kDefaultBaseName)
        {
            if (string.IsNullOrWhiteSpace(baseName))
            {
                m_baseName = kDefaultBaseName;
            }
            else
            {
                m_baseName = baseName.Trim();
            }

            m_mutexName = string.Empty;
        }

        /// <summary>
        /// 获取当前进程是否持有互斥锁。
        /// </summary>
        public bool HasHandle
        {
            get
            {
                return m_hasHandle;
            }
        }

        /// <summary>
        /// 获取最终使用的互斥锁名称。
        /// </summary>
        public string MutexName
        {
            get
            {
                return m_mutexName;
            }
        }

        /// <summary>
        /// 尝试获取全局或本地命名空间下的单实例互斥锁。
        /// </summary>
        /// <returns>若成功获取锁则返回 true；若已有实例正在运行则返回 false。</returns>
        public bool TryAcquire()
        {
            if (m_disposed)
            {
                throw new ObjectDisposedException(nameof(SingleInstanceGuard));
            }

            if (m_hasHandle)
            {
                return true;
            }

            // 优先在 Global 命名空间申请，以覆盖多用户会话和系统服务场景；
            // 若权限受限无法访问 Global 命名空间，则回退至当前会话 Local 命名空间。
            string globalName = "Global\\" + m_baseName;
            if (TryAcquireWithName(globalName, out bool isAccessDenied))
            {
                return true;
            }

            if (isAccessDenied)
            {
                string localName = "Local\\" + m_baseName;
                return TryAcquireWithName(localName, out _);
            }

            return false;
        }

        /// <summary>
        /// 释放持有的系统互斥锁资源。
        /// </summary>
        public void Dispose()
        {
            if (m_disposed)
            {
                return;
            }

            m_disposed = true;
            if (m_mutex != null)
            {
                try
                {
                    if (m_hasHandle)
                    {
                        m_mutex.ReleaseMutex();
                    }
                }
                catch (ApplicationException)
                {
                    // 若互斥锁并非由当前线程拥有，忽略释放异常以避免退出崩溃。
                }
                finally
                {
                    m_mutex.Dispose();
                    m_mutex = null;
                    m_hasHandle = false;
                }
            }
        }

        private bool TryAcquireWithName(string candidateName, out bool isAccessDenied)
        {
            isAccessDenied = false;
            Mutex candidateMutex = null;

            try
            {
                bool createdNew;
                candidateMutex = new Mutex(false, candidateName, out createdNew);

                bool acquired;
                try
                {
                    acquired = candidateMutex.WaitOne(0, false);
                }
                catch (AbandonedMutexException)
                {
                    // 上一次实例异常崩溃导致锁被遗弃，当前实例可安全接管该锁。
                    acquired = true;
                }

                if (acquired)
                {
                    m_mutex = candidateMutex;
                    m_hasHandle = true;
                    m_mutexName = candidateName;
                    return true;
                }

                candidateMutex.Dispose();
                m_mutexName = candidateName;
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                isAccessDenied = true;
                if (candidateMutex != null)
                {
                    candidateMutex.Dispose();
                }

                return false;
            }
        }
    }
}
