# 变更记录 (CHANGENOTE)

## [1.0.0] - 2026-12-01

### 新增功能与模块
依据 [WiFiWatchdog.md](WiFiWatchdog.md) 完成 WiFiWatchdog 全量工程实现：

1. **解决方案与工程配置**
   - 创建 [WiFiWatchdog.sln](WiFiWatchdog.sln)、主工程 [WiFiWatchdog.csproj](src/WiFiWatchdog/WiFiWatchdog.csproj)（.NET Framework 4.8，零第三方包依赖）与应用清单 [app.manifest](src/WiFiWatchdog/app.manifest)。
   - 创建默认配置文件 [appsettings.json](src/WiFiWatchdog/Config/appsettings.json)。
2. **公共基础与配置日志层**
   - 实现时钟与异步延迟抽象 `ISystemClock` / `SystemClock`、基于命名互斥锁的单实例守护 `ISingleInstanceGuard` / `SingleInstanceGuard`、带超时中止保护的受控命令执行器 `ICommandRunner` / `ProcessCommandRunner`。
   - 实现 `WatchdogConfig`、`ConfigValidationResult` 与 `WatchdogConfigLoader`，支持 JSON 解析、字段范围校验及损坏配置安全回退。
   - 实现 `IWatchdogLogger` / `WatchdogLogger`，支持本地毫秒级时间戳、异步队列写盘、按日滚动切分、过期日志清理及 IO 容错。
3. **无线网络与连通性检测层**
   - 封装 Windows Native WLAN API (`wlanapi.dll`) 与电源通知 (`powrprof.dll`) P/Invoke 互操作层 `NativeWlanInterop`。
   - 实现 `IWifiManager` / `NativeWifiManager`，支持网卡枚举、状态快照采集、射频开关/系统禁用识别、WlanSvc 状态判定、无密钥配置文件匹配与 ACM 事件订阅。
   - 实现 `INetworkConnectivityChecker` / `NetworkConnectivityChecker`，提供 L1-L4 分层网络检测并有效区分无线断开、APIPA/无 IP、网关不可达与外网不可达。
4. **自动重连与监控调度层**
   - 实现 `IWifiReconnectManager` / `WifiReconnectManager`，提供互斥并发锁、连接后持续验证、稳定期确认及阶梯退避间隔计算。
   - 实现 `ISystemPowerNotifier` / `WindowsPowerNotifier` 与核心协调器 `WifiMonitorService`，支持事件唤醒与轮询结合、断线二次确认、连续失败告警、睡眠恢复/锁屏事件响应与单次异常自愈。
5. **双模式宿主与部署脚本**
   - 实现控制台宿主机 `ConsoleHost`、Windows Service 宿主机 `WindowsServiceHost`、`DeploymentManager` 及程序入口 `Program.cs`。
   - 提供任务计划程序及 Windows Service 一键安装/卸载脚本（`scripts/*.ps1`）。
6. **自动化测试**
   - 创建 `WiFiWatchdog.Tests` 测试工程，编写涵盖配置校验、日志滚动与清理、L1-L4 网络判定、重连状态机、监控调度、电源/异常恢复、单实例保护及本机 Native WLAN 只读集成测试的 40 项测试用例并全部通过。

### 验证说明
- 在 Windows 10 (10.0.19045) 环境下通过 `dotnet build -c Release`（0 警告 0 错误）。
- 执行 `WiFiWatchdog.exe --list-interfaces` 与 `--check` 成功识别本机 Intel Dual Band Wireless-AC 3165 (`WLAN`) 接口与 L1-L4 状态。
- 执行 `dotnet test WiFiWatchdog.sln -c Release` 全部 40 个测试用例通过。
