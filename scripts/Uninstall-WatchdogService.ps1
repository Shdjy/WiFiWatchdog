param(
    [Parameter(Mandatory = $false)]
    [string]$ServiceName = "WiFiWatchdogService"
)

$ErrorActionPreference = "Stop"

$isAdmin = ([Security.Principal.WindowsPrincipal] [Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    throw "卸载 Windows 服务需要管理员权限，请以管理员身份启动 PowerShell。"
}

$existing = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($null -eq $existing) {
    Write-Host "Windows 服务 [$ServiceName] 不存在，无需卸载。" -ForegroundColor Yellow
    exit 0
}

if ($existing.Status -ne "Stopped") {
    Stop-Service -Name $ServiceName -Force
    $existing.WaitForStatus("Stopped", [TimeSpan]::FromSeconds(15))
}

& sc.exe delete $ServiceName
if ($LASTEXITCODE -ne 0) {
    throw "删除服务失败，退出码: $LASTEXITCODE"
}

Write-Host "Windows 服务 [$ServiceName] 已成功停止并卸载。" -ForegroundColor Green
