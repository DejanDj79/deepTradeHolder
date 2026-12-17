# Refresh the same Forex Factory weekly JSON feed used by FFZ.
# No account data or credentials are sent. Keep the previous file on errors.
param(
    [string]$OutputPath = '',
    [ValidatePattern('^(USD|EUR|GBP|JPY|AUD|NZD|CAD|CHF|CNY)(,(USD|EUR|GBP|JPY|AUD|NZD|CAD|CHF|CNY))*$')]
    [string]$Currencies = 'USD',
    [ValidateRange(0, 1440)]
    [int]$DeferMinutes = 0,
    [switch]$OncePerDay
)
$ErrorActionPreference = 'Stop'
if (-not $OutputPath) {
    $docs = [Environment]::GetFolderPath('MyDocuments')
    if (-not $docs) { $docs = Join-Path $env:USERPROFILE 'Documents' }
    $OutputPath = Join-Path $docs 'Deepchart\tradehold-news.txt'
}
# A persistent request gate prevents the scheduled task and manual runs
# from repeatedly hitting a rate-limited endpoint. The exclusive file handle
# also prevents overlapping sync processes on this installation.
$directory = Split-Path -Parent $OutputPath
if (-not $directory) { throw 'Use an absolute OutputPath.' }
[IO.Directory]::CreateDirectory($directory) | Out-Null
$gatePath = "$OutputPath.retry-after"
try {
    $gate = [IO.File]::Open($gatePath, [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
} catch [IO.IOException] {
    Write-Host 'Calendar sync already running or request gate unavailable; no request sent.'
    return
}
function Set-NextRequest([long]$seconds) {
    $bytes = [Text.Encoding]::ASCII.GetBytes([string]$seconds)
    $gate.Position = 0
    $gate.SetLength(0)
    $gate.Write($bytes, 0, $bytes.Length)
    $gate.Flush()
}
try {
    $nextAllowed = 0L
    if ($gate.Length -gt 0) {
        if ($gate.Length -gt 32) { throw 'Invalid calendar request gate; no request sent.' }
        $buffer = New-Object byte[] ([int]$gate.Length)
        $read = $gate.Read($buffer, 0, $buffer.Length)
        if (-not [long]::TryParse([Text.Encoding]::ASCII.GetString($buffer, 0, $read), [ref]$nextAllowed)) {
            throw 'Invalid calendar request gate; no request sent.'
        }
    }
    $requestTime = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    if ($DeferMinutes -gt 0) {
        $nextAllowed = [Math]::Max($nextAllowed, ($requestTime + 60L * $DeferMinutes))
        Set-NextRequest $nextAllowed
        Write-Host "Calendar request deferred until $([DateTimeOffset]::FromUnixTimeSeconds($nextAllowed).ToLocalTime().ToString('yyyy-MM-dd HH:mm:ss zzz')). No request sent."
        return
    }
    # Scheduled runs at noon and logon share the same daily snapshot.
    # Do not make another HTTP request if today's calendar is already present
    # and covers the current warning horizon. Explicit manual refreshes still
    # respect the provider's request gate.
    if ($OncePerDay -and [IO.File]::Exists($OutputPath)) {
        try {
            $header = (Get-Content -LiteralPath $OutputPath -TotalCount 1) -split '\|'
            if ($header.Count -eq 6 -and $header[0] -eq 'DTHNEWS2' -and $header[5] -eq $Currencies) {
                $fetched = [long]$header[1]
                $generated = [long]$header[2]
                $coverageFrom = [long]$header[3]
                $coverageTo = [long]$header[4]
                $fetchedLocal = [DateTimeOffset]::FromUnixTimeSeconds($fetched).ToLocalTime()
                if ($fetched -gt 0 -and $fetched -le $requestTime + 120 -and
                    $generated -gt 0 -and $generated -le $fetched + 120 -and
                    $requestTime - $generated -le 93600 -and
                    $fetchedLocal.Date -eq (Get-Date).Date -and
                    $coverageFrom -gt 0 -and $coverageFrom -le $requestTime -and
                    $coverageTo -ge $requestTime + 3600) {
                    Write-Host "Calendar already refreshed today at $($fetchedLocal.ToString('HH:mm:ss')). No request sent."
                    return
                }
            }
        } catch {
            # A malformed or unreadable cache must not suppress a refresh.
            Write-Warning "Could not validate the existing daily snapshot: $($_.Exception.Message)"
        }
    }
    if ($requestTime -lt $nextAllowed) {
        $message = "Calendar request deferred until $([DateTimeOffset]::FromUnixTimeSeconds($nextAllowed).ToLocalTime().ToString('yyyy-MM-dd HH:mm:ss zzz')). No request sent."
        if ($OncePerDay) { throw $message }
        Write-Host $message
        return
    }
    # Set the gate before any network activity, even if parsing or download fails.
    Set-NextRequest ($requestTime + 900L)
    $uri = 'https://nfs.faireconomy.media/ff_calendar_thisweek.json'
    try {
        $response = Invoke-WebRequest -Uri $uri -UseBasicParsing -TimeoutSec 20 -Headers @{ Accept = 'application/json' } -UserAgent 'deepTradeHolder/1.4 EconomicCalendar'
    } catch {
        $http = $_.Exception.Response
        if ($null -ne $http -and [int]$http.StatusCode -eq 429) {
            $nowRetry = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
            $retry = $http.Headers['Retry-After']
            $delay = 3600L
            if ($retry) {
                $delta = 0L
                $date = [DateTimeOffset]::MinValue
                if ([long]::TryParse([string]$retry, [ref]$delta) -and $delta -ge 0 -and $delta -le 253402300799L - $nowRetry) {
                    $delay = [Math]::Max(900L, $delta)
                } elseif ([DateTimeOffset]::TryParse([string]$retry, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::AssumeUniversal, [ref]$date)) {
                    $delay = [Math]::Max(900L, ($date.ToUnixTimeSeconds() - $nowRetry))
                }
            }
            $nextAllowed = $nowRetry + $delay
            Set-NextRequest $nextAllowed
            throw "Forex Factory HTTP 429. Next permitted request: $([DateTimeOffset]::FromUnixTimeSeconds($nextAllowed).ToLocalTime().ToString('yyyy-MM-dd HH:mm:ss zzz')). Existing calendar retained."
        }
        throw
    }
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
    if ([IO.File]::Exists($OutputPath)) {
        # Windows PowerShell 5.1 may coerce a null string argument to an
        # empty path. Use a real, unique backup path for atomic replacement.
        $backup = "$temp.bak"
        [IO.File]::Replace($temp, $OutputPath, $backup)
        # Only remove the backup after a successful replacement. A cleanup
        # failure must not turn a successfully refreshed calendar into a failure.
        try { [IO.File]::Delete($backup) }
        catch { Write-Warning "Calendar updated; could not remove backup '$backup': $($_.Exception.Message)" }
    }
    else { [IO.File]::Move($temp, $OutputPath) }
} finally {
    if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) }
}
Write-Host "Updated $($lines.Count - 1) high-impact Forex Factory events: $OutputPath"

} finally {
    $gate.Dispose()
}
