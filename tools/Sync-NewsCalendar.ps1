# Refresh the same Forex Factory weekly JSON feed used by FFZ.
# No account data or credentials are sent. Keep the previous file on errors.
param(
    [string]$OutputPath = '',
    [ValidatePattern('^(USD|EUR|GBP|JPY|AUD|NZD|CAD|CHF|CNY)(,(USD|EUR|GBP|JPY|AUD|NZD|CAD|CHF|CNY))*$')]
    [string]$Currencies = 'USD'
)
$ErrorActionPreference = 'Stop'
if (-not $OutputPath) {
    $docs = Join-Path $env:USERPROFILE 'Documents'
    if ($env:OneDrive -and (Test-Path (Join-Path $env:OneDrive 'Documents'))) {
        $docs = Join-Path $env:OneDrive 'Documents'
    }
    $OutputPath = Join-Path $docs 'Deepchart\tradehold-news.txt'
}
$uri = 'https://nfs.faireconomy.media/ff_calendar_thisweek.json'
$response = Invoke-WebRequest -Uri $uri -UseBasicParsing -TimeoutSec 20 -Headers @{ Accept = 'application/json' } -UserAgent 'deepTradeHolder/1.4 EconomicCalendar'
if ($response.Content.TrimStart() -notmatch '^\[') { throw 'Unexpected calendar response.' }
$events = @($response.Content | ConvertFrom-Json)
if ($events.Count -eq 0 -or $events.Count -gt 1000) { throw 'Empty or oversized calendar response.' }
$now = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
# Weekly export follows the US/Eastern calendar. Reject a previous week's feed
# rather than treating missing dates as an empty schedule.
$zone = [TimeZoneInfo]::FindSystemTimeZoneById('Eastern Standard Time')
$localToday = [TimeZoneInfo]::ConvertTimeFromUtc([DateTime]::UtcNow, $zone).Date
$sunday = $localToday.AddDays(-[int]$localToday.DayOfWeek)
$from = ([DateTimeOffset]([TimeZoneInfo]::ConvertTimeToUtc($sunday, $zone))).ToUnixTimeSeconds()
$to = ([DateTimeOffset]([TimeZoneInfo]::ConvertTimeToUtc($sunday.AddDays(7), $zone))).ToUnixTimeSeconds() - 1
$selected = $Currencies -split ','
$lines = New-Object 'System.Collections.Generic.List[string]'
# Both timestamp fields record successful retrieval, not provider publication.
$lines.Add("DTHNEWS2|$now|$now|$from|$to|$Currencies")
$seen = @{}
foreach ($e in $events) {
    if (-not $e.title -or -not $e.country -or -not $e.impact -or -not $e.date) {
        throw 'Incomplete Forex Factory event.'
    }
    $rawDate = [string]$e.date
    if ($rawDate -notmatch '(Z|[+-]\d{2}:\d{2})$') { throw 'Event date has no timezone offset.' }
    $ts = ([DateTimeOffset]::Parse($rawDate, [Globalization.CultureInfo]::InvariantCulture)).ToUnixTimeSeconds()
    if ($ts -lt $from -or $ts -gt $to) { throw 'Calendar week does not match the current US/Eastern week.' }
    if ($e.impact -ne 'High' -or $selected -notcontains $e.country) { continue }
    $title = ([string]$e.title -replace '[\r\n|]', ' ').Trim()
    if (-not $title) { throw 'Empty high-impact title.' }
    if ($title.Length -gt 160) { $title = $title.Substring(0,160) }
    $line = "$ts|$($e.country)|scheduled|$title"
    if (-not $seen.ContainsKey($line)) { $seen[$line] = $true; $lines.Add($line) }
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
Write-Host "Updated $($lines.Count - 1) high-impact Forex Factory events: $OutputPath"
