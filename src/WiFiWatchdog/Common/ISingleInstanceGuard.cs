using System;

namespace wifiwatchdog.common
{
    /// <summary>
    /// 单实例运行互斥保护接口，防止程序在后台启动多个重复监控实例。
    /// </summary>
    public interface ISingleInstanceGuard : IDisposable
    {
        /// <summary>
        /// 获取当前进程是否已成功持有单实例互斥锁。
        /// </summary>
        bool HasHandle { get; }

        /// <summary>
        /// 获取实际使用的互斥锁名称。
        /// </summary>
        string MutexName { get; }

        /// <summary>
        /// 尝试获取单实例互斥锁。
        /// </summary>
        /// <returns>若当前进程成功获得锁且未有其他实例运行则返回 true；否则返回 false。</returns>
        bool TryAcquire();
    }
}
