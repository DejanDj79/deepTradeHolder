# Install a per-user, non-elevated daily calendar refresh.
param(
    [ValidatePattern('^(USD|EUR|GBP|JPY|AUD|NZD|CAD|CHF|CNY)(,(USD|EUR|GBP|JPY|AUD|NZD|CAD|CHF|CNY))*$')]
    [string]$Currencies = 'USD',
    [ValidatePattern('^([01][0-9]|2[0-3]):[0-5][0-9]$')]
    [string]$RefreshTime = '12:00'
)
$ErrorActionPreference = 'Stop'
$sync = Join-Path $PSScriptRoot 'Sync-NewsCalendar.ps1'
$docs = Join-Path $env:USERPROFILE 'Documents'
if ($env:OneDrive -and (Test-Path (Join-Path $env:OneDrive 'Documents'))) {
    $docs = Join-Path $env:OneDrive 'Documents'
}
$output = Join-Path $docs 'Deepchart\tradehold-news.txt'
$exe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$arguments = '-NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy RemoteSigned -File "{0}" -Currencies "{1}" -OutputPath "{2}" -OncePerDay' -f $sync,$Currencies,$output
$action = New-ScheduledTaskAction -Execute $exe -Argument $arguments
$dailyTime = [DateTime]::Today.Add([TimeSpan]::ParseExact($RefreshTime, 'hh\:mm', [Globalization.CultureInfo]::InvariantCulture))
$trigger = New-ScheduledTaskTrigger -Daily -At $dailyTime
$user = [Security.Principal.WindowsIdentity]::GetCurrent().Name
$logonTrigger = New-ScheduledTaskTrigger -AtLogOn -User $user
$principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited
$settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -MultipleInstances IgnoreNew -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Minutes 2) -RestartCount 2 -RestartInterval (New-TimeSpan -Hours 1)
Register-ScheduledTask -TaskName 'deepTradeHolder-NewsCalendar' -Action $action -Trigger @($trigger, $logonTrigger) -Principal $principal -Settings $settings -Description 'Refresh the high-impact economic calendar once per local day.' -Force | Out-Null
Write-Host "Daily calendar refresh installed: $RefreshTime local time, plus logon catch-up. No download started by the installer."
Write-Host 'A successful daily snapshot suppresses further automatic downloads that day; failed runs may retry twice at hourly intervals.'
Write-Host 'Keep this repository at its current location.'
Write-Host 'Automatic calendar path (leave Calendar file override blank in indicator settings):'
Write-Host $output
