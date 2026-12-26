# AME Inventory Sync (WPF) - design

Date: 2026-12-26. Status: design approved in chat; this written spec awaits review.
Reference project: `D:\other-project-repository\QB-SYNCER`.

## Goal

Replace the `InventoryApi.exe --sync` console with a modern WPF desktop app. The operator can
pull lists from QuickBooks, review and send bills, and see what failed and why.

## Scope

In: six list pulls, bill review and send, activity log, settings, tray icon, installer.

Out of version 2.0.0: scheduled sync, multiple company files, editing bills,
any change to API endpoints or the mobile app.

## Architecture

| Project | Purpose | Platform |
|---|---|---|
| `InventoryApi` | REST API and Windows Service. Loses the `--sync` mode in the last task. | x86 (unchanged) |
| `AmeSync.Core` | QuickBooks session, pulls, bill sending, config, history. No UI types. | AnyCPU |
| `AmeSync.App` | WPF shell, views, view models. | x86, because QBXMLRP2 is a 32-bit in-process COM server |
| `AmeSync.Tests` | xUnit tests for `AmeSync.Core`. | AnyCPU |

Rules:

- Every QuickBooks COM object is created, called and released on one STA thread
  (`StaComApartment`, copied from QB-SYNCER).
- Only one QuickBooks operation runs at a time. The app is single-instance.
- Core reports progress through callbacks and never writes to the console.
- The QuickBooks application name stays `AME Inventory`. QuickBooks may still ask for permission
  once, because the exe is different.
- The app never runs elevated: an elevated process cannot reach a non-elevated QuickBooks over COM.

## Pages

### Shell
Custom title bar, Mica backdrop, light/dark/system theme. The navigation rail is 208 px wide and
collapses to 56 px icons. Bills shows a count badge. One accent colour (the Windows accent);
green, amber and red are used only for status, always with text or an icon beside them.

### Home
- Database and QuickBooks status. The database is checked every 30 s. QuickBooks is **not**
  polled: the page shows the result and age of the last real session, plus a Test button.
- Bills banner: `3 ready, 1 needs fixing` and a Review button.
- One row per list: name, row count, last result and age, progress while running, Run button.
- `Sync all` runs every list in one session, in this order: UOM sets, inventory sites, vendors,
  items, price levels, item sites. A failed list does not stop the next one, unless the
  QuickBooks session itself is lost. Cancel takes effect between lists.

### Bills
- Left: pending bills (`Status = 'ADD'`) with vendor, reference, date, total, state.
- Right: line items, problems and warnings for the selected bill.
- States: **Ready**, **Needs fixing** (cannot be ticked), **Unclear** (cannot be ticked).
- Send asks for confirmation showing the number of bills and the total.
- Results show per bill as they arrive.

Blocking problems: no vendor, no lines, a line with no item.
Warnings: a line has no valid cost; a line has no inventory site. (Changed on 2026-12-26: sites are now sent with each line.)

### Activity
Last 200 runs, plus today's log with search and level filter, and an Open log folder button.

### Settings
Database server, port, name, user, password; company file (blank = file open in QuickBooks);
request timeout; theme; Test database; Test QuickBooks. If the values differ from the API's
`appsettings.json`, a warning names the differing fields (never the password itself).

## Never sending a bill twice

1. Before sending, the bill is re-read. If it is no longer `ADD`, it is skipped.
2. An attempt is written to `bill-journal.json` and flushed to disk **before** the request.
3. The answer decides the outcome:

| Answer | Outcome | Journal |
|---|---|---|
| Has `BillRet/TxnID`, whatever the status code | Accepted: store the QB TxnID in the journal, then mark `Synced` | cleared after the DB update |
| Error status, no `BillRet` | Rejected: stays `ADD` | cleared |
| qbXML parse error | Rejected: QuickBooks refused the whole request | cleared |
| Timeout, lost session, unreadable answer, success without a TxnID | **Unclear** | kept |

4. If QuickBooks accepted a bill but the DB update failed, the journal holds its TxnID and the app
   finishes the update the next time bills load.
5. For an Unclear bill, the operator checks QuickBooks and chooses **It is in QuickBooks** (mark
   `Synced`) or **It is not there** (make it Ready again). Both ask for confirmation.
6. If the journal file cannot be read, sending is disabled. It is never treated as empty.

Limit: the journal is per PC. Bills should be sent from one PC only.

## Data and performance

- Each pull writes in one transaction. A failure leaves the previous data in place.
- Sync connections use `UseAffectedRows=True`, so counts are inserted / updated / unchanged.
  Today, unchanged rows are likely counted as inserted.
- qbXML status 1 ("nothing found") is an empty result, not an error.
- Grids and the log are virtualized; the on-screen log is capped at 3,000 lines.

## Files on disk

`C:\ProgramData\AME Inventory\`: `sync-config.json`, `run-history.json`, `bill-journal.json`, `logs\`.

The database password is encrypted with DPAPI at machine scope: it is not readable in the file,
but any program running on that PC could decrypt it. The API's `appsettings.json` still holds its
own copy in plain text; changing that is outside this work.

On first run, settings are imported from the installed API's `appsettings.json`.

## Testing

- Unit tests: response parsing, bill checks, journal, send outcomes, runner, config.
- MySQL tests run only when `AMESYNC_TEST_MYSQL` is set. They create and drop their own database.
- Manual: real QuickBooks with a **backup** company file and a **copy** of the database.

## Open points

- `SerialNumber` and `LotNumber` are sent after `ClassRef` today. The order must be checked against
  the qbXML schema of the client's QuickBooks version. The builder is ported unchanged until then.
- .NET 8 support ended in November 2026. This plan keeps `net8.0-windows` to match the API and
  QB-SYNCER; upgrading both is separate work.
