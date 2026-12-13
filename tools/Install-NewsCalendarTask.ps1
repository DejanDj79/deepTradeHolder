# Install a per-user, non-elevated calendar refresh task.
# Run once from PowerShell; the task refreshes the file every 15 minutes while logged in.
param(
    [ValidatePattern('^(USD|EUR|GBP|JPY|AUD|NZD|CAD|CHF|CNY)(,(USD|EUR|GBP|JPY|AUD|NZD|CAD|CHF|CNY))*$')]
    [string]$Currencies = 'USD'
)
$ErrorActionPreference = 'Stop'
$sync = Join-Path $PSScriptRoot 'Sync-NewsCalendar.ps1'
$docs = Join-Path $env:USERPROFILE 'Documents'
if ($env:OneDrive -and (Test-Path (Join-Path $env:OneDrive 'Documents'))) {
    $docs = Join-Path $env:OneDrive 'Documents'
}
$output = Join-Path $docs 'Deepchart\tradehold-news.txt'
# Install recurring refresh even if the provider is temporarily unavailable.
try { & $sync -Currencies $Currencies -OutputPath $output }
catch { Write-Warning "Initial calendar refresh failed: $($_.Exception.Message)" }
$exe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$arguments = '-NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy RemoteSigned -File "{0}" -Currencies "{1}" -OutputPath "{2}"' -f $sync,$Currencies,$output
$action = New-ScheduledTaskAction -Execute $exe -Argument $arguments
$trigger = New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(1) -RepetitionInterval (New-TimeSpan -Minutes 15)
$logonTrigger = New-ScheduledTaskTrigger -AtLogOn -User ([Security.Principal.WindowsIdentity]::GetCurrent().Name)
$user = [Security.Principal.WindowsIdentity]::GetCurrent().Name
$principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited
$settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -MultipleInstances IgnoreNew -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Minutes 2)
Register-ScheduledTask -TaskName 'deepTradeHolder-NewsCalendar' -Action $action -Trigger @($trigger, $logonTrigger) -Principal $principal -Settings $settings -Description 'Refresh scheduled high-impact economic releases for the local Trade Hold Timer indicator.' -Force | Out-Null
Write-Host 'Calendar refresh task installed. Keep this repository at its current location.'
Write-Host "Automatic calendar path (leave Calendar file override blank in indicator settings):"
Write-Host $output
