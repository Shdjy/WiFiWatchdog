param(
    [Parameter(Mandatory = $false)]
    [string]$ExePath = "",

    [Parameter(Mandatory = $false)]
    [string]$ConfigPath = "",

    [Parameter(Mandatory = $false)]
    [string]$ServiceName = "WiFiWatchdogService"
)

$ErrorActionPreference = "Stop"

$isAdmin = ([Security.Principal.WindowsPrincipal] [Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    throw "安装 Windows 服务需要管理员权限，请以管理员身份启动 PowerShell。"
}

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
        throw "未找到 WiFiWatchdog.exe，请先编译项目或通过 -ExePath 显式指定路径。"
    }
}

$ExePath = (Resolve-Path $ExePath).Path
$binArgs = "`"$ExePath`" --service"
if (-not [string]::IsNullOrWhiteSpace($ConfigPath)) {
    $resolvedConfig = (Resolve-Path $ConfigPath).Path
    $binArgs = "$binArgs --config `"$resolvedConfig`""
}

$existing = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($null -ne $existing) {
    if ($existing.Status -ne "Stopped") {
        Stop-Service -Name $ServiceName -Force
        $existing.WaitForStatus("Stopped", [TimeSpan]::FromSeconds(15))
    }
    & sc.exe delete $ServiceName | Out-Null
    Start-Sleep -Seconds 2
}

& sc.exe create $ServiceName binPath= $binArgs start= auto DisplayName= "WiFiWatchdog 无线网络守护服务"
if ($LASTEXITCODE -ne 0) {
    throw "sc.exe create 服务失败，退出码: $LASTEXITCODE"
}

& sc.exe description $ServiceName "持续监控 Windows Wi-Fi 连接状态与网络连通性并在断线后自动恢复。" | Out-Null
& sc.exe failure $ServiceName reset= 86400 actions= restart/60000/restart/60000/restart/120000 | Out-Null
& sc.exe start $ServiceName

Write-Host "Windows 服务 [$ServiceName] 安装并启动完成（已配置异常退出自动重启恢复）。" -ForegroundColor Green
