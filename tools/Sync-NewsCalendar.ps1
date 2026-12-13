# Sync the public ShowMyTrades economic calendar to a small local file for DeepCharts.
# Run every 15 minutes. No credentials and no broker/position information is sent.
param(
    [string]$OutputPath = (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Deepchart\tradehold-news.txt'),
    [ValidatePattern('^(USD|EUR|GBP|JPY|AUD|NZD|CAD|CHF|CNY)(,(USD|EUR|GBP|JPY|AUD|NZD|CAD|CHF|CNY))*$')]
    [string]$Currencies = 'USD'
)
$ErrorActionPreference = 'Stop'
$uri = "https://showmytrades.com/api/public/calendar/v1?currency=$Currencies&impact=high&days=7"
$data = Invoke-RestMethod -Uri $uri -TimeoutSec 20
if ($null -eq $data -or $null -eq $data.events -or $null -eq $data.server_time -or
    -not $data.generated_at -or -not $data.to -or -not $data.from -or $null -eq $data.count) {
    throw 'Calendar response is incomplete; retaining the previous file.'
}
$now = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
$server = [long]$data.server_time
$generated = ([DateTimeOffset]::Parse([string]$data.generated_at)).ToUnixTimeSeconds()
$from = ([DateTimeOffset]::Parse([string]$data.from)).ToUnixTimeSeconds()
$to = ([DateTimeOffset]::Parse([string]$data.to)).ToUnixTimeSeconds()
if ([Math]::Abs($server - $now) -gt 120 -or $generated -gt ($now + 120) -or
    $generated -lt ($now - 5400) -or $from -gt $now -or $to -lt ($now + 3600)) {
    throw 'Calendar clock, freshness or coverage is invalid; check Windows time and provider.'
}
$events = @($data.events)
if ($events.Count -ne [int]$data.count -or $events.Count -gt 1000) {
    throw 'Calendar event count is invalid.'
}
$lines = New-Object 'System.Collections.Generic.List[string]'
$lines.Add("DTHNEWS1|$now|$generated|$from|$to|$Currencies")
foreach ($e in $events) {
    if ($e.impact -ne 'high' -or ($Currencies -split ',') -notcontains $e.currency) { continue }
    if (-not $e.title -or -not $e.ts -or $e.status -notin @('scheduled','moved','tentative')) {
        throw 'Invalid high-impact event; retaining the previous file.'
    }
    $ts = [long]$e.ts
    if ($ts -lt $from -or $ts -gt $to) { throw 'Event outside coverage.' }
    $title = ([string]$e.title -replace '[\r\n|]', ' ').Trim()
    if ($title.Length -gt 160) { $title = $title.Substring(0,160) }
    $lines.Add("$ts|$($e.currency)|$($e.status)|$title")
}
$directory = Split-Path -Parent $OutputPath
if (-not $directory) { throw 'Use an absolute OutputPath.' }
[IO.Directory]::CreateDirectory($directory) | Out-Null
$temp = "$OutputPath.$([Guid]::NewGuid().ToString('N')).tmp"
try {
    [IO.File]::WriteAllLines($temp, $lines, [Text.UTF8Encoding]::new($false))
    if ([IO.File]::Exists($OutputPath)) { [IO.File]::Replace($temp, $OutputPath, $null) }
    else { [IO.File]::Move($temp, $OutputPath) }
} finally {
    if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) }
}
Write-Host "Updated $($lines.Count - 1) high-impact events: $OutputPath"
