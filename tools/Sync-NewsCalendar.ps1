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
# Windows PowerShell 5.1 emits the entire decoded array as one pipeline
# object. Assign it first, then enumerate its elements as a collection.
$decoded = ConvertFrom-Json -InputObject $response.Content
$events = @($decoded)
if ($events.Count -eq 1 -and $events[0] -is [array]) {
    $events = @($events[0])
}
Write-Host "Received $($events.Count) calendar rows (PowerShell $($PSVersionTable.PSVersion))."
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
# Parse only timezone-qualified instants, independently of the Windows locale.
# PowerShell versions differ in whether JSON date values remain strings.
function Convert-CalendarInstant($value) {
    if ($value -is [DateTimeOffset]) { return $value.ToUnixTimeSeconds() }
    if ($value -is [DateTime]) {
        if ($value.Kind -eq [DateTimeKind]::Unspecified) { throw 'Date has no timezone.' }
        return ([DateTimeOffset]$value).ToUnixTimeSeconds()
    }
    $raw = ([string]$value).Trim()
    if ($raw -notmatch '(Z|[+-]\d{2}:\d{2})$') { throw "Date has no timezone offset: '$raw'" }
    $parsed = [DateTimeOffset]::MinValue
    if (-not [DateTimeOffset]::TryParse($raw, [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::None, [ref]$parsed)) {
        throw "Invalid date: '$raw'"
    }
    return $parsed.ToUnixTimeSeconds()
}

$seen = @{}
$currentWeekRows = 0
$datedRows = 0
$firstDate = [long]::MaxValue
$lastDate = [long]::MinValue
$invalidDates = 0
foreach ($e in $events) {
    if ($e -is [array]) { throw 'Unexpected nested event array after JSON decoding.' }
    if (-not $e.title -or -not $e.country -or -not $e.impact) {
        throw 'Incomplete Forex Factory event metadata.'
    }
    $isTarget = $e.impact -eq 'High' -and $selected -contains $e.country
    try {
        $ts = Convert-CalendarInstant $e.date
    } catch {
        if ($isTarget) {
            throw "Cannot parse HIGH impact event '$($e.title)' ($($e.country)): $($_.Exception.Message)"
        }
        # Non-target events (holidays, low impact, etc.) must not prevent
        # valid USD high-impact releases from being written.
        $invalidDates++
        if ($invalidDates -eq 1) { Write-Warning "Example invalid non-target date: '$($e.date)' ($($e.title))" }
        continue
    }
    $datedRows++
    $firstDate = [Math]::Min($firstDate, $ts)
    $lastDate = [Math]::Max($lastDate, $ts)
    if ($ts -ge $from -and $ts -le $to) { $currentWeekRows++ }
    if (-not $isTarget) { continue }
    if ($ts -lt $from -or $ts -gt $to) {
        throw "High-impact event '$($e.title)' has date '$($e.date)' outside the expected US/Eastern week."
    }
    $title = ([string]$e.title -replace '[\r\n|]', ' ').Trim()
    if (-not $title) { throw 'Empty high-impact title.' }
    if ($title.Length -gt 160) { $title = $title.Substring(0,160) }
    $line = "$ts|$($e.country)|scheduled|$title"
    if (-not $seen.ContainsKey($line)) { $seen[$line] = $true; $lines.Add($line) }
}
if ($currentWeekRows -eq 0) {
    $expected = "$([DateTimeOffset]::FromUnixTimeSeconds($from).ToString('u')) .. $([DateTimeOffset]::FromUnixTimeSeconds($to).ToString('u'))"
    $actual = if ($datedRows -gt 0) { "$([DateTimeOffset]::FromUnixTimeSeconds($firstDate).ToString('u')) .. $([DateTimeOffset]::FromUnixTimeSeconds($lastDate).ToString('u'))" } else { 'none' }
    throw "No dates in expected week. Expected UTC: $expected. Feed UTC: $actual. Parsed: $datedRows/$($events.Count). Invalid: $invalidDates. Retaining previous file."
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
