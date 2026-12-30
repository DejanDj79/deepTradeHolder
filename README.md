# deepTradeHolder

A DeepCharts C# custom indicator for monitoring the age of active futures entries and making a configurable minimum-hold threshold obvious during fast trading.

## Current version (v1.11)

The panel displays a single net futures position for the selected chart account and symbol. It reads `TradingApi.PositionNetQuantity` and measures time from the most recent observed entry, increase in absolute quantity, or reversal.

```text
FLAT → LONG 1     = start timer
LONG 1 → LONG 2   = reset timer, display LONG 2
LONG 2 → LONG 1   = keep active timer or SAFE state, display LONG 1
HOLD → SAFE       = stop and reset elapsed to 00:00.0; latch SAFE
LONG 1 → FLAT     = clear timer
LONG → SHORT      = reset timer for the opposite side
```

Partial exits do not shorten the timer: the inspected API cannot identify which lot was closed. The indicator cannot detect fills that leave the net quantity unchanged between observations, and the timestamp is an observation time rather than a confirmed execution timestamp.

Default timing: **15 seconds minimum + 2 seconds buffer = SAFE at 17 seconds**. The indicator is a timing aid and not a guarantee of prop-firm compliance. Earlier versions were tested on SIM and the user's prop account; v1.11 requires local validation.

## Settings

### Timing

- **Minimum hold (seconds)** — default `15`
- **Safety buffer (seconds)** — default `2`

### Alerts

- **Enable ALL SAFE alert**
- **Alert sound** — uses the sounds configured in DeepCharts

The sound fires once when the overall status enters `ALL SAFE`. Adding a new entry resets the alert state so it can fire again when the enlarged position becomes fully safe.

### Layout

- **Panel position** — `TopLeft`, `TopRight`, `BottomLeft`, `BottomRight`; positions the entire panel including the expandable news section
- **Font size**

### Colors

Native color pickers are available in the main indicator parameters:
- **Colors - Panel**: background, border, dividers, title, column headings / waiting, footer.
- **Colors - Position**: FLAT, HOLD, MIN REACHED, SAFE.
- **Colors - News**: background, border and text for news warning phases, idle and calendar errors. Before/release share border and text colors.

The v1.6 palette uses direct ColorRef parameters instead of the v1.5
palette-only series. All 23 default colors are retained; HOLD and SAFE use
theme colors by default. The old custom subgraph color selections are not
automatically migrated. There are no declared subgraphs; the platform controls
whether an empty Subgraphs tab is visible. Change settings while flat until
the effect of settings changes on timer recalculation has been verified.

## Requirements

- DeepCharts desktop
- .NET 10 SDK
- DeepCharts installed by default in:
  `C:\Program Files\Volumetrica Trading\Deepchart\`

The project references the DeepCharts `VolSysAPI.dll` and `VolumetricaCore.dll`.

## Build

The Developer ID is intentionally **not committed** to this public repository.

From the repository root:

```powershell
dotnet build src\deepTradeHolder.csproj -p:DeepchartDevId=YOUR-DEVELOPER-ID
```

If DeepCharts is installed somewhere else:

```powershell
dotnet build src\deepTradeHolder.csproj `
  -p:DeepchartDevId=YOUR-DEVELOPER-ID `
  -p:DeepchartDir="D:\Path\To\Deepchart\"
```

The build and calendar scripts resolve the actual Windows Documents known folder, including OneDrive only if Windows has redirected Documents there. The existence of a separate OneDrive Documents folder does not change the destination.

After building, reload/restart DeepCharts and look under **Indicators → Personal → Trade Hold Timer**.


## High-impact economic news (desktop personal indicator)

Outside active warning windows, a valid calendar shows the next high-impact event for the current Windows local day (time, currency and title). After the final event, it shows `NEWS | No more news today` only when coverage extends through the end of that day. Stale or invalid calendar warnings take precedence over the next-event preview.

The chart displays a countdown and scheduled release title during the configured
pre-news warning window (10 minutes by default), even while the position is flat.
Each event occupies one line: e.g. `14:30 USD Non-Farm Payrolls 09:42`.
At the scheduled time the timer shows NOW, then a + countdown for the remaining
post-release interval (5 minutes by default). Set **Warning minutes after release** to 0 to disable the post-news
interval. The countdown is based on the scheduled time, not confirmation of
publication. Recently observed releases are retained in memory during the
post-news interval if they disappear from a refreshed feed; if the indicator is
reloaded after a release, a removed event may no longer be available.
News is informational only; it never submits, cancels or blocks orders.

The independent Windows PowerShell script fetches the same [Forex Factory weekly JSON export](https://nfs.faireconomy.media/ff_calendar_thisweek.json) as FFZ, without an API key. The public export may be rate limited or change. The snapshot records successful retrieval time, not the provider's publication time.
USD high-impact releases are the default; the provider's impact classification
may differ from a prop firm's restricted-event list. No account data is sent.
The script writes a local calendar atomically and retains the previous file
if the download fails. No network request runs inside the indicator.

After building the indicator, run the following from the repository root
in PowerShell:

```powershell
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File tools\Install-NewsCalendarTask.ps1
```

The installer replaces the previous task with a per-user Windows scheduled task at 12:00 local time (override with `-RefreshTime HH:mm`) plus logon catch-up. It sends no immediate network request. A valid snapshot already fetched that local day suppresses further automatic downloads; failed scheduled runs may retry twice at one-hour intervals, respecting Retry-After. After reinstalling the task, or if no snapshot exists, start the installed task once with `Start-ScheduledTask -TaskName 'deepTradeHolder-NewsCalendar'`. The indicator accepts a snapshot for at most 26 hours and still checks coverage. Daily retrieval can miss intraday calendar changes; verify important release times independently. Leave **Calendar file override** blank to use the path embedded at build time, based on the default DeepCharts Indicators directory. For a nonstandard directory, use the same explicit calendar path for both the sync script and the indicator override. Enable the news alert and set the warning interval as desired. If you move the repository, rerun the task installer from its new location to update the registered script path. To refresh manually:

```powershell
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File tools\Sync-NewsCalendar.ps1
```

The calendar uses UTC internally; displayed times use the Windows local
timezone. Synchronize the Windows clock. Missing, malformed or stale calendar
data produces a visible warning rather than implying there are no news events.
The banner distinguishes expired coverage, excessive snapshot age (hours),
clock mismatch, future coverage and unavailable data.
The Forex Factory JSON export may not distinguish tentative times from confirmed scheduled times. The indicator reads the file
through the SDK's desktop personal-only file API (the installed API declaration was inspected, but runtime access is not yet verified); notifications are updated
on real-time chart calculation callbacks, not an independent wall-clock
timer. It is not a guarantee of complete coverage or an exact alert on
inactive charts. Verify provider availability, SDK file access and actual
chart behavior locally before relying on it.

To uninstall the refresh task:

```powershell
Unregister-ScheduledTask -TaskName 'deepTradeHolder-NewsCalendar' -Confirm:$false
```

## Known limitations

- Trading integration is desktop-only because DeepCharts marks `TradingApi` / `ITradingAPI` as desktop-only.
- The inspected API does not expose individual open-lot identity or original execution timestamps.
- If the indicator is added while a position is already open, its timer starts when that position is first observed by the indicator, not at the historical fill time.
- Partial reductions cannot be matched to an original entry, so the last observed scale-in time is retained conservatively.
- The current documented indicator API does not expose mouse/drag events; the panel uses corner-position presets.

## Source

The project structure follows Volumetrica Trading's official DeepCharts indicator SDK/examples:

https://github.com/VolumetricaTrading/deepchart-indicators-api

See [docs/TradeHoldTimer-V1.md](docs/TradeHoldTimer-V1.md) for historical V1 implementation notes and tests; the multi-entry display described there was replaced in v1.4.
