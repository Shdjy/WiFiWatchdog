param(
    [Parameter(Mandatory = $false)]
    [string]$ExePath = "",

    [Parameter(Mandatory = $false)]
    [string]$ConfigPath = "",

    [Parameter(Mandatory = $false)]
    [string]$TaskName = "WiFiWatchdog"
)

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($ExePath)) {
    $scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
    $rootDir = Split-Path -Parent $scriptDir
    $candidateRelease = Join-Path $rootDir "src\WiFiWatchdog\bin\Release\net48\WiFiWatchdog.exe"
    $candidateDebug = Join-Path $rootDir "src\WiFiWatchdog\bin\Debug\net48\WiFiWatchdog.exe"
    $candidateLocal = Join-Path $rootDir "WiFiWatchdog.exe"

    if (Test-Path $candidateRelease) {
        $ExePath = $candidateRelease
    } elseif (Test-Path $candidateDebug) {
        $ExePath = $candidateDebug
    } elseif (Test-Path $candidateLocal) {
        $ExePath = $candidateLocal
    } else {
        throw "未找到 WiFiWatchdog.exe，请先编译项目或通过 -ExePath 显式指定可执行文件路径。"
    }
}

$ExePath = (Resolve-Path $ExePath).Path
$workingDir = Split-Path -Parent $ExePath

$arguments = "--console --quiet"
if (-not [string]::IsNullOrWhiteSpace($ConfigPath)) {
    $resolvedConfig = (Resolve-Path $ConfigPath).Path
    $arguments = "$arguments --config `"$resolvedConfig`""
}

$isAdmin = ([Security.Principal.WindowsPrincipal] [Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

$action = New-ScheduledTaskAction -Execute $ExePath -Argument $arguments -WorkingDirectory $workingDir
$settings = New-ScheduledTaskSettingsSet `
    -AllowStartIfOnBatteries `
    -DontStopIfGoingOnBatteries `
    -StartWhenAvailable `
    -ExecutionTimeLimit ([TimeSpan]::Zero) `
    -RestartCount 999 `
    -RestartInterval (New-TimeSpan -Minutes 1) `
    -MultipleInstances IgnoreNew

if ($isAdmin) {
    $trigger = New-ScheduledTaskTrigger -AtStartup
    $principal = New-ScheduledTaskPrincipal -UserId "SYSTEM" -LogonType ServiceAccount -RunLevel Highest
    Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Settings $settings -Principal $principal -Description "WiFiWatchdog 无线网络守护程序（开机自启，异常自动恢复）" -Force | Out-Null
    Write-Host "已注册系统级开机自启计划任务 [$TaskName] (SYSTEM 账户，无界面后台运行，失败自动重启)。" -ForegroundColor Green
} else {
    $trigger = New-ScheduledTaskTrigger -AtLogOn
    $principal = New-ScheduledTaskPrincipal -UserId ([System.Security.Principal.WindowsIdentity]::GetCurrent().Name) -LogonType Interactive -RunLevel Limited
    Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Settings $settings -Principal $principal -Description "WiFiWatchdog 无线网络守护程序（登录自启，异常自动恢复）" -Force | Out-Null
    Write-Host "已注册当前用户登录自启计划任务 [$TaskName] (如需未登录前开机自启，请以管理员身份重新运行本脚本)。" -ForegroundColor Yellow
}
