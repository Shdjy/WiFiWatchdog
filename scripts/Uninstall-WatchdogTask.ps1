param(
    [Parameter(Mandatory = $false)]
    [string]$TaskName = "WiFiWatchdog"
)

$ErrorActionPreference = "Stop"

$existing = Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue
if ($null -eq $existing) {
    Write-Host "任务计划 [$TaskName] 不存在，无需卸载。" -ForegroundColor Yellow
    exit 0
}

Stop-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue
Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false
Write-Host "已成功停止并卸载任务计划 [$TaskName]。" -ForegroundColor Green
