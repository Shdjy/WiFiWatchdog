# WiFiWatchdog

WiFiWatchdog 是一个运行于 Windows 10 / Windows 11 后台的无线网络监控与自动恢复守护程序，基于 C# 与 .NET Framework 4.8 开发，零第三方依赖。程序在锁屏、长时间无人值守及系统睡眠唤醒等场景下持续监测指定无线网卡与 Wi-Fi 状态，在确认连接意外中断后按阶梯退避策略自动重连并验证稳定恢复，同时将无线状态与上层网络连通性分离判断。

## 核心特性

- **双模式运行**：同时支持控制台/Windows 任务计划程序后台模式与标准 Windows Service 服务模式。
- **Native WLAN API 监控**：通过 `wlanapi.dll` 获取网卡接口与关联属性并订阅 ACM 状态事件，结合定时巡检兜底，不依赖本地化 `netsh` 文本解析。
- **防误判与防并发重连**：
  - 断线二次确认（`ConfirmDisconnectSeconds`）过滤短时信号抖动。
  - 基于信号量的单并发控制，严禁重叠执行重连。
  - 阶梯退避重试（默认 `5, 10, 20, 30` 秒）与连续失败告警阈值（`ConsecutiveFailureAlertThreshold`）。
  - 恢复稳定确认窗口（`RecoveryStabilizationSeconds`），确保虚连不会误判成功。
- **L1-L4 分层网络连通性检测**：
  - `L1`：无线接口连接状态与目标 SSID 匹配。
  - `L2`：有效单播 IPv4（排除 `169.254.x.x` APIPA）与默认网关配置检测。
  - `L3`：默认网关可达性探测（网关不可达时仅记为网络异常，不误断重连 Wi-Fi）。
  - `L4`：可选外部网络目标探测。
- **电源及锁屏感知**：支持 Win32 电源挂起/恢复回调、服务广播及系统时间跳变兜底检测，从睡眠恢复后立即复检接口。
- **安全与审计日志**：不在配置或日志中保存明文密码；按本地日期滚动写入 `WiFiWatchdog-yyyy-MM-dd.log`（毫秒级时间戳），自动按保留天数清理过期日志。
- **单实例保护**：基于系统命名 `Mutex` 防止多实例重复启动。

## 目录结构

```text
WiFiWatchdog/
├── WiFiWatchdog.sln                  # 解决方案文件
├── WiFiWatchdog.md                   # 软件需求文档
├── README.md                         # 项目使用与部署说明
├── CHANGENOTE.md                     # 变更记录
├── scripts/                          # 自动化部署脚本
│   ├── Install-WatchdogTask.ps1      # 注册开机/登录自启计划任务
│   ├── Uninstall-WatchdogTask.ps1    # 卸载计划任务
│   ├── Install-WatchdogService.ps1   # 安装并启动 Windows Service
│   └── Uninstall-WatchdogService.ps1 # 停止并卸载 Windows Service
├── src/WiFiWatchdog/                 # 主程序工程 (.NET Framework 4.8)
│   ├── Common/                       # 时钟、单实例互斥、受控进程执行器
│   ├── Configuration/                # 配置模型、加载器与边界校验
│   ├── Logging/                      # 异步非阻塞按日滚动日志器
│   ├── Network/                      # Native WLAN P/Invoke 与 L1-L4 连通性检测
│   ├── Recovery/                     # 自动重连状态机与退避管理
│   ├── Monitoring/                   # 核心监控协调与电源唤醒感知
│   ├── Hosting/                      # 控制台宿主机、Windows Service 宿主机与部署工具
│   └── Config/appsettings.json       # 默认配置文件
└── tests/WiFiWatchdog.Tests/         # xUnit 自动化单元测试与集成测试
```

## 编译与测试

环境要求：Windows 10 / 11、.NET Framework 4.8、.NET SDK 或 Visual Studio MSBuild。

```powershell
# 编译主程序 (Release)
dotnet build src\WiFiWatchdog\WiFiWatchdog.csproj -c Release

# 运行自动化测试
dotnet test WiFiWatchdog.sln -c Release
```

## 配置说明 (`Config/appsettings.json`)

| 配置项 | 默认值 | 说明 |
| :--- | :--- | :--- |
| `InterfaceName` | `""` | 无线网卡接口名（如 `WLAN`、`Wi-Fi`）、描述或 GUID；为空时自动选择首个无线网卡 |
| `TargetSSID` | `""` | 期望守护的目标 Wi-Fi SSID（需先在 Windows 中保存对应连接配置） |
| `AllowAnySavedProfile` | `false` | 未配置 `TargetSSID` 或目标不可用时，是否允许连接系统已保存的其他可用 Wi-Fi |
| `SwitchToTargetIfConnectedOther` | `false` | 已连接至其他 Wi-Fi 时，是否主动切换回 `TargetSSID` |
| `CheckIntervalSeconds` | `5` | 正常状态检查周期（秒） |
| `ConfirmDisconnectSeconds` | `3` | 检测到断开后的二次确认延迟时间（秒） |
| `ConnectTimeoutSeconds` | `15` | 单次发起连接后的结果等待超时（秒） |
| `RetryIntervalsSeconds` | `[5, 10, 20, 30]` | 重连失败阶梯重试间隔（秒） |
| `ConsecutiveFailureAlertThreshold` | `5` | 连续重连失败触发严重告警日志的阈值 |
| `RecoveryStabilizationSeconds` | `10` | 连接成功后的稳定期观察时间（秒） |
| `AutoConnectEnabled` | `true` | 是否启用自动重连 |
| `AllowNetshFallback` | `true` | Native WLAN API 失败时是否允许 `netsh` 辅助连接 |
| `GatewayCheckEnabled` | `true` | 是否启用 L3 默认网关可达性探测 |
| `GatewayCheckIntervalSeconds` | `15` | 网关探测间隔（秒） |
| `PingTimeoutMs` | `2000` | 网关探测 Ping 超时（毫秒） |
| `ExternalCheckEnabled` | `false` | 是否启用 L4 外部网络连通性探测 |
| `ExternalCheckIntervalSeconds` | `30` | 外网探测间隔（秒） |
| `ExternalCheckTimeoutMs` | `3000` | 外网探测超时（毫秒） |
| `ExternalCheckTargets` | `["223.5.5.5", "8.8.8.8"]` | 外网探测目标列表 |
| `EnableDisabledAdapter` | `false` | 无线网卡被禁用时是否自动尝试启用（需管理员权限） |
| `RenewIpOnMissingIp` | `false` | Wi-Fi 已连接但无有效 IP 时是否执行 DHCP 续租 |
| `LogDirectory` | `"logs"` | 日志目录路径（相对路径基于程序所在目录解析） |
| `LogRetentionDays` | `7` | 历史日志文件保留天数 |

## 快速上手与部署

1. **查看本机无线网卡及已保存配置名**：
   ```powershell
   .\src\WiFiWatchdog\bin\Release\net48\WiFiWatchdog.exe --list-interfaces
   ```
2. **编辑配置文件**：修改输出目录 `Config\appsettings.json` 中的 `TargetSSID` 与可选 `InterfaceName`。
3. **执行一次性只读配置与网络自检**：
   ```powershell
   .\src\WiFiWatchdog\bin\Release\net48\WiFiWatchdog.exe --check
   ```
4. **前台测试运行**：
   ```powershell
   .\src\WiFiWatchdog\bin\Release\net48\WiFiWatchdog.exe --console
   ```
5. **部署开机自启（任选其一）**：
   - **方式 A：Windows 任务计划程序**（推荐首期使用，支持异常退出 1 分钟自动重启）：
     ```powershell
     .\scripts\Install-WatchdogTask.ps1
     ```
   - **方式 B：Windows Service 服务**（需以管理员身份运行 PowerShell，完全脱离用户登录会话常驻）：
     ```powershell
     .\scripts\Install-WatchdogService.ps1
     ```
