# AME Inventory Sync (WPF) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace the QuickBooks sync console with a modern WPF app that never sends a bill twice.

**Architecture:** `AmeSync.Core` holds all sync logic behind small interfaces. `AmeSync.App` is a thin WPF-UI/MVVM layer. `InventoryApi` stays a Windows Service and loses its console mode last.

**Tech Stack:** .NET 8, WPF, WPF-UI 3.0.5, CommunityToolkit.Mvvm 8.3.2, Dapper 2.1.35, MySqlConnector 2.3.7, Serilog, xUnit 2.9.2, Inno Setup 6.

**Spec:** `docs/superpowers/specs/2026-12-26-ame-sync-wpf-design.md`

## Conventions

- Work from `D:\other-project-repository\AME\backend-api-csharp`, on branch `feat/ame-sync-wpf`.
- `dotnet` is not on PATH. In PowerShell: `$dotnet = 'C:\Program Files\dotnet\dotnet.exe'`.
- `$ref` means `D:\other-project-repository\QB-SYNCER\src`. It is read-only: never edit it.
- Do not run bill sending against the live company file or live database.
- Logic is given as code. For views, the plan gives bindings and layout; the reference XAML named in the task shows the control syntax.

## File map

```
AmeSync.Core/
  Qb/        copied: StaComApartment, QbSessionService, QbErrorMapper, QbFilePath, QbDiagnostics,
             QbXmlTrace*, QbRequestTimeout, QbConnectionCheck, QbVersion, QbXmlSafeText
             new: IQbClient, QbClient, QbResponse, QbXml
  Pulls/     IListPull, PullCatalog, SyncResult, six *Sync classes
  Bills/     BillModels, BillCheck, BillXml, BillResponse, BillJournal, IBillStore, BillStore, BillSender
  Runs/      SyncRunner, RunHistory
  Config/    AppPaths, SyncConfig, SecretProtector, ApiSettings
  Ui/        RelativeTime, LogFileReader, LogFilter (copied)
AmeSync.App/
  App, AppHost, ShellWindow, Styles.xaml, ThemeHelper, Converters, StartupDiagnostics
  ViewModels/  Shell, Home, PullRow, Bills, BillRow, Activity, Settings
  Views/       HomeView, BillsView, ActivityView, SettingsView
AmeSync.Tests/
```

---

## Phase 1: Baseline

### Task 1: Commit the current 1.0.2 work

- [ ] **Step 1:** `git switch -c feat/ame-sync-wpf`
- [ ] **Step 2:** Build: `& $dotnet build InventoryApi/InventoryApi.csproj -p:SyncBuild=true`. Expected: 0 errors.
- [ ] **Step 3:** Commit the existing changes on their own:

```powershell
git add InventoryApi/QuickBooks installer.iss
git commit -m "feat(sync): file logging, per-step errors and non-ASCII escaping (1.0.2)"
```

### Task 2: Fix two console bugs

The console stays in use until Phase 6, so it gets these fixes now.

**Files:** Modify `InventoryApi/QuickBooks/BillPush.cs`, `InventoryApi/QuickBooks/SyncConsole.cs`

- [ ] **Step 1:** Replace the body of `ParseSingleBillAddRs` after the `rs is null` check. A returned TxnID means the bill exists, even with a warning code:

```csharp
var qbTxnId = rs.Element("BillRet")?.Element("TxnID")?.Value;
if (!string.IsNullOrWhiteSpace(qbTxnId)) return (qbTxnId, null);

var status = (string?)rs.Attribute("statusCode") ?? "-1";
var msg    = (string?)rs.Attribute("statusMessage") ?? "Unknown QB error";
return status == "0"
    ? (null, "QuickBooks reported success but returned no TxnID. Check QuickBooks before sending again.")
    : (null, $"QB error {status}: {msg}");
```

- [ ] **Step 2:** In `RunOptionAsync`, create the session before the `try`, so a failed `Open()` is disposed:

```csharp
using var session = new QbSession(qbConfig);
try
{
    // header, Open(), Ok and logger.Info lines stay as they are; remove "session = new QbSession(qbConfig);"
}
```

Delete `QbSession session;` and unwrap the later `using (session) { ... }` block, keeping its contents.

- [ ] **Step 3:** Build as in Task 1. Expected: 0 errors.
- [ ] **Step 4:** `git commit -am "fix(sync): treat bills with a TxnID as sent and dispose failed sessions"`

---

## Phase 2: Core

### Task 3: Create the projects

**Files:** Create `AmeSync.Core/AmeSync.Core.csproj`, `AmeSync.Tests/AmeSync.Tests.csproj`; modify `InventoryApi.slnx`

- [ ] **Step 1:** `AmeSync.Core/AmeSync.Core.csproj` (UseWPF is for the Dispatcher in `StaComApartment`):

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0-windows</TargetFramework>
    <UseWPF>true</UseWPF>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <RootNamespace>AmeSync</RootNamespace>
  </PropertyGroup>
  <ItemGroup>
    <InternalsVisibleTo Include="AmeSync.Tests" />
    <Using Include="System.IO" />
    <PackageReference Include="Dapper" Version="2.1.35" />
    <PackageReference Include="MySqlConnector" Version="2.3.7" />
    <PackageReference Include="Serilog" Version="4.0.0" />
    <PackageReference Include="System.Security.Cryptography.ProtectedData" Version="8.0.0" />
  </ItemGroup>
</Project>
```

- [ ] **Step 2:** `AmeSync.Tests/AmeSync.Tests.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0-windows</TargetFramework>
    <UseWPF>true</UseWPF>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <IsPackable>false</IsPackable>
  </PropertyGroup>
  <ItemGroup>
    <Using Include="Xunit" />
    <Using Include="System.IO" />
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.11.1" />
    <PackageReference Include="xunit" Version="2.9.2" />
    <PackageReference Include="xunit.runner.visualstudio" Version="2.8.2" />
    <ProjectReference Include="..\AmeSync.Core\AmeSync.Core.csproj" />
  </ItemGroup>
</Project>
```

- [ ] **Step 3:** Add both `<Project Path="..." />` lines to `InventoryApi.slnx`.
- [ ] **Step 4:** `& $dotnet build InventoryApi.slnx`. Expected: 0 errors.
- [ ] **Step 5:** `git add AmeSync.Core AmeSync.Tests InventoryApi.slnx; git commit -m "chore: add AmeSync.Core and tests"`

### Task 4: Copy the proven QuickBooks and helper code

- [ ] **Step 1:** Copy and rename in one pass:

```powershell
$core = 'D:\other-project-repository\QB-SYNCER\src\QbSyncer.Core'
$map = @{
  'Qb'     = 'QB\StaComApartment','QB\QbSessionService','QB\QbErrorMapper','QB\QbFilePath','QB\QbDiagnostics',
             'QB\QbXmlTrace','QB\QbXmlTraceFormatter','QB\QbRequestTimeout','QB\QbConnectionCheck','QB\QbVersion','QB\QbXmlSafeText'
  'Config' = @('Config\SecretProtector')
  'Ui'     = 'Ui\RelativeTime','Ui\LogFileReader','Ui\LogFilter','Sync\LogEntry'
}
$utf8 = New-Object System.Text.UTF8Encoding $false
foreach ($dir in $map.Keys) {
  $target = Join-Path $PWD "AmeSync.Core\$dir"
  New-Item -ItemType Directory -Force $target | Out-Null
  foreach ($f in $map[$dir]) {
    $text = [IO.File]::ReadAllText("$core\$f.cs")
    $text = $text.Replace('QbSyncer.QB','AmeSync.Qb').Replace('QbSyncer','AmeSync').Replace('QB Syncer','AME Inventory')
    [IO.File]::WriteAllText((Join-Path $target ((Split-Path $f -Leaf) + '.cs')), $text, $utf8)
  }
}
```

- [ ] **Step 2:** In `QbErrorMapper.cs`, replace the sentence `If it keeps happening, make Settings > Reload item sites longer and run list tasks less often.` with `If it keeps happening, sync Item sites less often.`
- [ ] **Step 3:** Build. If a copied file needs another small helper type, copy that file with the same replacements. Do not copy the sync engine, scheduler or process gate.
- [ ] **Step 4:** Copy the matching tests with the same replacements: `QbErrorMapperTests`, `QbFilePathTests`, `QbRequestTimeoutTests`, `QbXmlSafeTextTests`, `QbXmlTraceFormatterTests`, `QbConnectionCheckTests`, `LogFileReaderTests`.
- [ ] **Step 5:** `& $dotnet test AmeSync.Tests`. Expected: all pass.
- [ ] **Step 6:** Commit: `feat(core): add QuickBooks session layer from QB-SYNCER`

### Task 5: QuickBooks client and response reader

**Files:** Create `AmeSync.Core/Qb/IQbClient.cs`, `QbClient.cs`, `QbResponse.cs`, `QbXml.cs`; test `AmeSync.Tests/QbResponseTests.cs`

- [ ] **Step 1: Failing test**

```csharp
using AmeSync.Qb;
namespace AmeSync.Tests;

public class QbResponseTests
{
    private static string Rs(string attrs, string body = "") =>
        $"<QBXML><QBXMLMsgsRs><VendorQueryRs {attrs}>{body}</VendorQueryRs></QBXMLMsgsRs></QBXML>";

    [Fact] public void Success_returns_rows() =>
        Assert.Single(QbResponse.Read(Rs("statusCode=\"0\"", "<VendorRet/>"), "VendorQueryRs").Elements("VendorRet"));

    [Fact] public void Nothing_found_is_empty_not_an_error() =>
        Assert.Empty(QbResponse.Read(Rs("statusCode=\"1\" statusSeverity=\"Info\""), "VendorQueryRs").Elements());

    [Fact] public void Error_status_throws_with_code()
    {
        var ex = Assert.Throws<QbException>(() =>
            QbResponse.Read(Rs("statusCode=\"3260\" statusSeverity=\"Error\" statusMessage=\"No access\""), "VendorQueryRs"));
        Assert.Contains("3260", ex.Message);
    }

    [Fact] public void Missing_element_throws() =>
        Assert.Throws<QbException>(() => QbResponse.Read("<QBXML/>", "VendorQueryRs"));
}
```

- [ ] **Step 2:** Run `& $dotnet test AmeSync.Tests --filter QbResponseTests`. Expected: build fails, types missing.
- [ ] **Step 3: Implement**

```csharp
// IQbClient.cs
namespace AmeSync.Qb;

/// <param name="refused">True only when QuickBooks certainly did not process the request.</param>
/// <param name="sessionLost">True when nothing more can be sent on this session.</param>
public sealed class QbException(string message, bool refused = false, bool sessionLost = false) : Exception(message)
{
    public bool Refused { get; } = refused;
    public bool SessionLost { get; } = sessionLost;
}

public interface IQbClient : IDisposable
{
    string QbXmlVersion { get; }
    /// <summary>Returns the response XML or throws <see cref="QbException"/>.</summary>
    string Send(string requestXml);
}
```

```csharp
// QbClient.cs
namespace AmeSync.Qb;

public sealed class QbClient : IQbClient
{
    private readonly QbSessionService _session = new();
    public string QbXmlVersion { get; private set; } = QbVersion.Fallback;
    public QbConnectionInfo? Info { get; private set; }

    private QbClient() { }

    /// <summary>Blocking: call from a background thread.</summary>
    public static QbClient Open(string companyFile, int timeoutSeconds)
    {
        var client = new QbClient();
        try
        {
            client._session.RequestTimeout = QbRequestTimeout.FromConfig(timeoutSeconds);
            if (!client._session.BeginSession(companyFile, out var error))
                throw new QbException(QbErrorMapper.DescribeForConnect(error, companyFile), refused: true, sessionLost: true);
            var host = client.Send(QbVersion.HostQueryXml);
            client.QbXmlVersion = QbVersion.Pick(host);
            client.Info = QbConnectionCheck.Parse(host, client.Send(QbConnectionCheck.CompanyQueryFor(client.QbXmlVersion)));
            return client;
        }
        catch { client.Dispose(); throw; }
    }

    public string Send(string requestXml)
    {
        var response = _session.SendRequest(requestXml);
        if (!string.IsNullOrWhiteSpace(response)) return response;
        var raw = _session.LastError;
        var refused = QbErrorMapper.IsParseError(raw);
        throw new QbException(
            string.IsNullOrWhiteSpace(raw) ? "QuickBooks returned an empty answer." : QbErrorMapper.Describe(raw),
            refused, sessionLost: !refused);
    }

    public void Dispose() => _session.Dispose();
}
```

```csharp
// QbResponse.cs
using System.Xml.Linq;
namespace AmeSync.Qb;

public static class QbResponse
{
    public static XElement Read(string xml, string element)
    {
        var rs = XDocument.Parse(xml).Descendants(element).FirstOrDefault()
            ?? throw new QbException($"{element} was not found in the QuickBooks answer.");
        var code = (string?)rs.Attribute("statusCode") ?? "-1";
        if (code is "0" or "1") return rs;                                  // 1 = nothing found
        if ((string?)rs.Attribute("statusSeverity") == "Warn") return rs;   // rows are still valid
        throw new QbException(QbErrorMapper.DescribeStatus(code, (string?)rs.Attribute("statusMessage")), refused: true);
    }
}
```

```csharp
// QbXml.cs - replaces the private helpers repeated in every sync class
using System.Globalization;
using System.Xml.Linq;
namespace AmeSync.Qb;

internal static class QbXml
{
    public static string? Val(XElement el, string path)
    {
        XElement? cur = el;
        foreach (var part in path.Split('/')) cur = cur?.Element(part);
        return string.IsNullOrWhiteSpace(cur?.Value) ? null : cur.Value.Trim();
    }
    public static DateTime? ParseDt(string? s) => DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    public static decimal? ParseDec(string? s) => decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : null;
}
```

`ParseDt` converts offsets to local time, as `DateTime.TryParse(s)` does today.

- [ ] **Step 4:** Run the tests. Expected: 4 pass.
- [ ] **Step 5:** Commit: `feat(core): QuickBooks client with typed errors`

### Task 6: Port the six pulls

**Files:** Create `AmeSync.Core/Pulls/IListPull.cs`, `SyncResult.cs`, `PullCatalog.cs`, and `VendorSync.cs`, `ItemSync.cs`, `InventorySiteSync.cs`, `ItemSiteSync.cs`, `UOMSetSync.cs`, `PriceLevelSync.cs` (copied from `InventoryApi/QuickBooks/`; originals stay until Task 16). Test `AmeSync.Tests/PullTests.cs`, `MySqlFactAttribute.cs`

- [ ] **Step 1: Contracts**

```csharp
// SyncResult.cs
namespace AmeSync.Pulls;
public sealed record SyncResult(int Total = 0, int Inserted = 0, int Updated = 0)
{
    public int Unchanged => Total - Inserted - Updated;
    public SyncResult Count(int affected) => affected switch
    {
        1 => this with { Total = Total + 1, Inserted = Inserted + 1 },
        2 => this with { Total = Total + 1, Updated = Updated + 1 },
        _ => this with { Total = Total + 1 },
    };
    public override string ToString() => $"{Total:N0} rows: {Inserted:N0} new, {Updated:N0} changed, {Unchanged:N0} same";
}
```

```csharp
// IListPull.cs
namespace AmeSync.Pulls;
/// <summary>Total is 0 while QuickBooks is still answering (show an indeterminate bar).</summary>
public sealed record PullProgress(string Text, int Done, int Total);
public interface IListPull
{
    Task<SyncResult> RunAsync(IProgress<PullProgress> progress);
}
```

```csharp
// PullCatalog.cs - order matters: item sites refer to items and sites
using AmeSync.Qb;
namespace AmeSync.Pulls;
public sealed record PullInfo(string Key, string Label, string Table, Func<string, IQbClient, IListPull> Create);
public static class PullCatalog
{
    public static readonly IReadOnlyList<PullInfo> All =
    [
        new("uom",        "UOM sets",        "unitofmeasureset", (db, qb) => new UOMSetSync(db, qb)),
        new("site",       "Inventory sites", "inventorysite",    (db, qb) => new InventorySiteSync(db, qb)),
        new("vendor",     "Vendors",         "vendor",           (db, qb) => new VendorSync(db, qb)),
        new("item",       "Items",           "iteminventory",    (db, qb) => new ItemSync(db, qb)),
        new("pricelevel", "Price levels",    "pricelevel",       (db, qb) => new PriceLevelSync(db, qb)),
        new("itemsite",   "Item sites",      "itemsites",        (db, qb) => new ItemSiteSync(db, qb)),
    ];
}
```

- [ ] **Step 2: Failing test**

```csharp
using AmeSync.Pulls;
using AmeSync.Qb;
namespace AmeSync.Tests;

internal sealed class FakeQb(Func<string, string> answer) : IQbClient
{
    public List<string> Sent { get; } = [];
    public string QbXmlVersion => "11.0";
    public string Send(string xml) { Sent.Add(xml); return answer(xml); }
    public void Dispose() { }
}

public class PullTests
{
    [Fact] public void Counts_follow_mysql_affected_rows()
    {
        var r = new SyncResult().Count(1).Count(2).Count(0);
        Assert.Equal((3, 1, 1, 1), (r.Total, r.Inserted, r.Updated, r.Unchanged));
    }

    // The bad connection string proves an empty answer never touches the database.
    [Fact] public async Task Empty_answer_writes_nothing()
    {
        var qb = new FakeQb(_ => "<QBXML><QBXMLMsgsRs><VendorQueryRs statusCode=\"1\"/></QBXMLMsgsRs></QBXML>");
        var r = await new VendorSync("Server=invalid.invalid", qb).RunAsync(new Progress<PullProgress>());
        Assert.Equal(0, r.Total);
    }
}
```

- [ ] **Step 3:** In each copied class make exactly these edits:
  1. Namespace `AmeSync.Pulls`; add `using AmeSync.Qb;` and `using static AmeSync.Qb.QbXml;`.
  2. Signature `public sealed class XSync(string mysqlConn, IQbClient qb) : IListPull`; `session.` becomes `qb.`; `DoRequests` becomes `Send`.
  3. `RunAsync(IProgress<PullProgress> progress)`. The first `Console.WriteLine` becomes `progress.Report(new("Reading from QuickBooks", 0, 0));`; delete the second. Pass `progress` to `UpsertAsync`.
  4. In `ParseResponse`, replace the `XDocument.Parse` line, the null check and the status check with `var rs = QbResponse.Read(xml, "<Entity>QueryRs");`.
  5. Delete the private `Val`, `ParseDt` and `ParseDec`.
  6. Replace the write loop with the version below. The SQL stays unchanged.

```csharp
await using var conn = new MySqlConnection(mysqlConn);
await conn.OpenAsync();
await using var tx = await conn.BeginTransactionAsync();
var result = new SyncResult();
foreach (var row in rows)
{
    result = result.Count(await conn.ExecuteAsync(sql, row, tx));
    if (result.Total % 100 == 0 || result.Total == rows.Count)
        progress.Report(new("Saving", result.Total, rows.Count));
}
await tx.CommitAsync();
return result;
```

  `PriceLevelSync` keeps its child handling inside the loop. Pass `tx` to all three `ExecuteAsync` calls, and group children once before the loop with `children.ToLookup(c => c.IDKEY)`.

- [ ] **Step 4:** Run `& $dotnet test AmeSync.Tests --filter PullTests`. Expected: 2 pass.
- [ ] **Step 5: MySQL test.** Copy `MySqlFactAttribute.cs` from the reference tests, with namespace `AmeSync.Tests` and variable `AMESYNC_TEST_MYSQL`. Add a fixture that creates `amesync_test_<guid>`, applies `schema/vendor.schema.sql`, and drops **only that database** on dispose. Test: pull one vendor twice through `VendorSync` with `UseAffectedRows=True`; expect `Inserted = 1`, then `Unchanged = 1`; change its name and expect `Updated = 1`. Then send two vendors where the second has a 300-character `Name`; expect a `MySqlException` and an unchanged row count.
- [ ] **Step 6:** Commit: `feat(core): port list pulls with progress and one transaction per list`

### Task 7: Bill checks, XML and answer parsing

**Files:** Create `AmeSync.Core/Bills/BillModels.cs`, `BillCheck.cs`, `BillXml.cs`, `BillResponse.cs`; test `AmeSync.Tests/BillLogicTests.cs`

- [ ] **Step 1:** `BillModels.cs`: copy `BillSummary`, `LineRow` and `UomRow` from the end of `BillPush.cs`, make them `public sealed`, and add:

```csharp
public sealed record PendingBill(BillSummary Bill, IReadOnlyList<LineRow> Lines)
{
    public decimal Total => Lines.Sum(l => (l.Quantity ?? 0) * (QbXml.ParseDec(l.Cost) ?? 0));
}
```

- [ ] **Step 2: Failing tests**

```csharp
using AmeSync.Bills;
namespace AmeSync.Tests;

public class BillLogicTests
{
    internal static PendingBill Bill(string id = "B1", string? vendor = "V1", LineRow? line = null) =>
        new(new BillSummary { TxnID = id, VendorRef_ListID = vendor, Status = "ADD" },
            [line ?? new LineRow { ItemRef_ListID = "I1", Quantity = 2, Cost = "10.5" }]);

    private static string Rs(string attrs, string body = "") =>
        $"<QBXML><QBXMLMsgsRs><BillAddRs {attrs}>{body}</BillAddRs></QBXMLMsgsRs></QBXML>";
    private const string Ret = "<BillRet><TxnID>QB-1</TxnID></BillRet>";

    [Fact] public void Good_bill_has_no_problems()
    {
        var c = BillCheck.Run(Bill());
        Assert.Empty(c.Problems); Assert.Empty(c.Warnings); Assert.Equal(21m, Bill().Total);
    }
    [Fact] public void Missing_vendor_blocks() => Assert.Single(BillCheck.Run(Bill(vendor: null)).Problems);
    [Fact] public void Missing_lines_block() =>
        Assert.Single(BillCheck.Run(new(new BillSummary { VendorRef_ListID = "V" }, [])).Problems);
    [Fact] public void Missing_item_blocks() =>
        Assert.Single(BillCheck.Run(Bill(line: new LineRow { Quantity = 1, Cost = "1" })).Problems);
    [Fact] public void Site_only_warns()
    {
        var c = BillCheck.Run(Bill(line: new LineRow { ItemRef_ListID = "I", Cost = "1", InventorySiteRef_ListID = "S" }));
        Assert.Empty(c.Problems); Assert.Single(c.Warnings);
    }

    [Theory]
    [InlineData("statusCode=\"0\"", Ret, BillOutcome.Accepted)]
    [InlineData("statusCode=\"530\" statusSeverity=\"Warn\"", Ret, BillOutcome.Accepted)]
    [InlineData("statusCode=\"3140\" statusSeverity=\"Error\"", "", BillOutcome.Rejected)]
    [InlineData("statusCode=\"0\"", "", BillOutcome.Unclear)]
    public void Answer_decides_outcome(string attrs, string body, BillOutcome expected) =>
        Assert.Equal(expected, BillResponse.Parse(Rs(attrs, body)).Outcome);

    [Fact] public void Unreadable_answer_is_unclear() => Assert.Equal(BillOutcome.Unclear, BillResponse.Parse("<oops").Outcome);

    [Fact] public void Non_ascii_is_sent_as_references()
    {
        var bill = Bill(); bill.Bill.Memo = "PEÑA";
        var xml = BillXml.Build(bill, "11.0");
        Assert.Contains("PE&#209;A", xml);
        Assert.All(xml, ch => Assert.True(ch < 128));
    }
}
```

- [ ] **Step 3: Implement**

```csharp
// BillCheck.cs
using AmeSync.Qb;
namespace AmeSync.Bills;
public sealed record BillCheckResult(IReadOnlyList<string> Problems, IReadOnlyList<string> Warnings);
public static class BillCheck
{
    public static BillCheckResult Run(PendingBill b)
    {
        List<string> problems = [], warnings = [];
        if (Blank(b.Bill.VendorRef_ListID) && Blank(b.Bill.VendorRef_FullName)) problems.Add("No vendor.");
        if (b.Lines.Count == 0) problems.Add("No line items.");
        for (var i = 0; i < b.Lines.Count; i++)
        {
            var line = b.Lines[i];
            if (Blank(line.ItemRef_ListID) && Blank(line.ItemRef_FullName)) problems.Add($"Line {i + 1} has no item.");
            if (QbXml.ParseDec(line.Cost) is null) warnings.Add($"Line {i + 1} has no valid cost. QuickBooks will use its own.");
            if (!Blank(line.InventorySiteRef_ListID) || !Blank(line.InventorySiteRef_FullName))
                warnings.Add($"Line {i + 1} has an inventory site. It will not be sent.");
        }
        return new(problems, warnings);
    }
    private static bool Blank(string? s) => string.IsNullOrWhiteSpace(s);
}
```

```csharp
// BillResponse.cs
using System.Xml;
using System.Xml.Linq;
using AmeSync.Qb;
namespace AmeSync.Bills;
public enum BillOutcome { Accepted, Rejected, Unclear }
public sealed record BillAnswer(BillOutcome Outcome, string? QbTxnId, string Message);
public static class BillResponse
{
    public static BillAnswer Parse(string xml)
    {
        XElement? rs;
        try { rs = XDocument.Parse(xml).Descendants("BillAddRs").FirstOrDefault(); }
        catch (XmlException ex) { return new(BillOutcome.Unclear, null, $"The answer could not be read: {ex.Message}"); }
        if (rs is null) return new(BillOutcome.Unclear, null, "The answer had no result for this bill.");

        var code = (string?)rs.Attribute("statusCode") ?? "-1";
        var text = (string?)rs.Attribute("statusMessage");
        var id = QbXml.Val(rs, "BillRet/TxnID");
        if (id is not null) return new(BillOutcome.Accepted, id, code == "0" ? "Sent." : $"Sent with a warning. QB {code}: {text}");
        return (string?)rs.Attribute("statusSeverity") == "Error"
            ? new(BillOutcome.Rejected, null, QbErrorMapper.DescribeStatus(code, text))
            : new(BillOutcome.Unclear, null, $"QuickBooks returned no bill number. QB {code}: {text}");
    }
}
```

`BillXml.cs`: `public static class BillXml` with `public static string Build(PendingBill bill, string version)`. Copy `BuildSingleBillAddRq` and `AppendBillAddRq` from `BillPush.cs` with the element order unchanged. Drop the unused `piecesUom` parameter, use `version` in the header, and call `QbXmlSafeText.Escape` instead of the private `Escape`.

- [ ] **Step 4:** Run `& $dotnet test AmeSync.Tests --filter BillLogicTests`. Expected: 11 pass.
- [ ] **Step 5:** Commit: `feat(core): bill checks and three-way answer parsing`

### Task 8: Journal and bill sender

**Files:** Create `AmeSync.Core/Bills/BillJournal.cs`, `IBillStore.cs`, `BillStore.cs`, `BillSender.cs`; test `AmeSync.Tests/BillSenderTests.cs`

- [ ] **Step 1: Failing tests**

```csharp
using AmeSync.Bills;
using AmeSync.Qb;
namespace AmeSync.Tests;

public sealed class BillSenderTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"amesync-{Guid.NewGuid():N}.json");
    public void Dispose() => File.Delete(_file);

    private sealed class FakeStore(params PendingBill[] bills) : IBillStore
    {
        public bool FailMark;
        public Dictionary<string, string?> Synced { get; } = [];
        public Task<IReadOnlyList<PendingBill>> GetPendingAsync() =>
            Task.FromResult<IReadOnlyList<PendingBill>>(bills.Where(b => !Synced.ContainsKey(b.Bill.TxnID)).ToList());
        public Task<PendingBill?> ReloadAsync(string id) =>
            Task.FromResult(bills.FirstOrDefault(b => b.Bill.TxnID == id && !Synced.ContainsKey(id)));
        public Task StampPieceUomAsync(string id) => Task.CompletedTask;
        public Task MarkSyncedAsync(string id, string? qb)
        {
            if (FailMark) throw new InvalidOperationException("db down");
            Synced[id] = qb; return Task.CompletedTask;
        }
    }

    private const string Ok = "<QBXML><BillAddRs statusCode=\"0\"><BillRet><TxnID>QB-1</TxnID></BillRet></BillAddRs></QBXML>";
    private const string Bad = "<QBXML><BillAddRs statusCode=\"3140\" statusSeverity=\"Error\"/></QBXML>";

    private async Task<List<BillSendResult>> Send(IBillStore store, IQbClient qb, params string[] ids)
    {
        var results = new List<BillSendResult>();
        await new BillSender(store, new BillJournal(_file, "amedb")).SendAsync(qb, ids, results.Add, default);
        return results;
    }

    [Fact] public async Task Accepted_bill_is_marked_and_journal_cleared()
    {
        var store = new FakeStore(BillLogicTests.Bill());
        await Send(store, new FakeQb(_ => Ok), "B1");
        Assert.Equal("QB-1", store.Synced["B1"]);
        Assert.Null(new BillJournal(_file, "amedb").Find("B1"));
    }

    [Fact] public async Task Rejected_bill_can_be_sent_again()
    {
        await Send(new FakeStore(BillLogicTests.Bill()), new FakeQb(_ => Bad), "B1");
        Assert.Null(new BillJournal(_file, "amedb").Find("B1"));
    }

    [Fact] public async Task Timeout_is_unclear_stops_the_batch_and_is_never_resent()
    {
        var store = new FakeStore(BillLogicTests.Bill("B1"), BillLogicTests.Bill("B2"));
        var qb = new FakeQb(_ => throw new QbException("timeout", sessionLost: true));
        var first = await Send(store, qb, "B1", "B2");
        Assert.Equal(BillOutcome.Unclear, Assert.Single(first).Outcome);

        var again = new FakeQb(_ => Ok);
        await Send(store, again, "B1");
        Assert.Empty(again.Sent);
    }

    [Fact] public async Task Failed_db_update_is_finished_later_without_resending()
    {
        var store = new FakeStore(BillLogicTests.Bill()) { FailMark = true };
        await Send(store, new FakeQb(_ => Ok), "B1");
        store.FailMark = false;
        await new BillSender(store, new BillJournal(_file, "amedb")).RecoverAsync();
        Assert.Equal("QB-1", store.Synced["B1"]);
    }

    [Fact] public async Task Attempt_is_on_disk_before_the_request()
    {
        var seen = false;
        await Send(new FakeStore(BillLogicTests.Bill()),
            new FakeQb(_ => { seen = new BillJournal(_file, "amedb").Find("B1") is not null; return Ok; }), "B1");
        Assert.True(seen);
    }

    [Fact] public void Damaged_journal_is_not_treated_as_empty()
    {
        File.WriteAllText(_file, "{broken");
        Assert.ThrowsAny<Exception>(() => new BillJournal(_file, "amedb"));
    }
}
```

- [ ] **Step 2:** Run the filter `BillSenderTests`. Expected: build fails, types missing.
- [ ] **Step 3: Implement**

```csharp
// BillJournal.cs
using System.Text.Json;
namespace AmeSync.Bills;
public sealed record JournalEntry(DateTime AttemptedAt, string? QbTxnId);

/// <summary>Bills sent but not yet settled. A damaged file throws: treating it as empty could resend a bill.</summary>
public sealed class BillJournal
{
    private readonly object _gate = new();
    private readonly string _path, _database;
    private readonly Dictionary<string, JournalEntry> _entries;

    public BillJournal(string path, string database)
    {
        (_path, _database) = (path, database.ToLowerInvariant());
        _entries = File.Exists(path)
            ? JsonSerializer.Deserialize<Dictionary<string, JournalEntry>>(File.ReadAllText(path))
                ?? throw new InvalidDataException($"{path} is damaged.")
            : [];
    }

    private string Key(string billId) => $"{_database}|{billId}";
    public JournalEntry? Find(string billId) { lock (_gate) return _entries.GetValueOrDefault(Key(billId)); }
    public void Attempt(string billId) => Change(e => e[Key(billId)] = new(DateTime.Now, null));
    public void Accepted(string billId, string qbTxnId) => Change(e => e[Key(billId)] = new(DateTime.Now, qbTxnId));
    public void Clear(string billId) => Change(e => e.Remove(Key(billId)));

    private void Change(Action<Dictionary<string, JournalEntry>> change)
    {
        lock (_gate)
        {
            change(_entries);
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            using (var file = File.Create(tmp))
            {
                JsonSerializer.Serialize(file, _entries);
                file.Flush(flushToDisk: true);
            }
            File.Move(tmp, _path, overwrite: true);
        }
    }
}
```

```csharp
// IBillStore.cs
namespace AmeSync.Bills;
public interface IBillStore
{
    Task<IReadOnlyList<PendingBill>> GetPendingAsync();
    /// <summary>The bill as it is now, or null when it is no longer waiting to be sent.</summary>
    Task<PendingBill?> ReloadAsync(string billId);
    Task StampPieceUomAsync(string billId);
    Task MarkSyncedAsync(string billId, string? qbTxnId);
}
```

```csharp
// BillSender.cs
using AmeSync.Qb;
using Serilog;
namespace AmeSync.Bills;
public sealed record BillSendResult(string BillId, BillOutcome Outcome, string Message);

public sealed class BillSender(IBillStore store, BillJournal journal)
{
    /// <summary>Finishes bills QuickBooks accepted but the database never recorded.</summary>
    public async Task RecoverAsync()
    {
        foreach (var b in await store.GetPendingAsync())
            if (journal.Find(b.Bill.TxnID)?.QbTxnId is { } qbId)
            {
                await store.MarkSyncedAsync(b.Bill.TxnID, qbId);
                journal.Clear(b.Bill.TxnID);
                Log.Information("Bill {Id} recovered as {QbId}", b.Bill.TxnID, qbId);
            }
    }

    /// <param name="report">Called once per bill, on the worker thread.</param>
    public async Task SendAsync(IQbClient qb, IEnumerable<string> billIds, Action<BillSendResult> report, CancellationToken ct)
    {
        foreach (var id in billIds)
        {
            ct.ThrowIfCancellationRequested();   // only between bills
            if (journal.Find(id) is not null)
            {
                report(new(id, BillOutcome.Unclear, "An earlier attempt is not settled. Check QuickBooks first."));
                continue;
            }
            await store.StampPieceUomAsync(id);
            var bill = await store.ReloadAsync(id);
            if (bill is null) { report(new(id, BillOutcome.Rejected, "Skipped: it is no longer waiting to be sent.")); continue; }
            var problems = BillCheck.Run(bill).Problems;
            if (problems.Count > 0) { report(new(id, BillOutcome.Rejected, string.Join(" ", problems))); continue; }

            var xml = BillXml.Build(bill, qb.QbXmlVersion);
            journal.Attempt(id);
            BillAnswer answer;
            var lost = false;
            try { answer = BillResponse.Parse(qb.Send(xml)); }
            catch (QbException ex)
            {
                answer = new(ex.Refused ? BillOutcome.Rejected : BillOutcome.Unclear, null, ex.Message);
                lost = ex.SessionLost;
            }

            if (answer.Outcome == BillOutcome.Rejected) journal.Clear(id);
            if (answer.Outcome == BillOutcome.Accepted)
            {
                journal.Accepted(id, answer.QbTxnId!);
                try { await store.MarkSyncedAsync(id, answer.QbTxnId); journal.Clear(id); }
                catch (Exception ex)
                {
                    Log.Error(ex, "Bill {Id} is in QuickBooks as {QbId} but the database update failed", id, answer.QbTxnId);
                    answer = answer with { Message = "Sent. The database update failed and will be finished automatically." };
                }
            }
            Log.Information("Bill {Id}: {Outcome} {Message}", id, answer.Outcome, answer.Message);
            report(new(id, answer.Outcome, answer.Message));
            if (lost) return;
        }
    }

    /// <summary>The operator looked in QuickBooks and settled an unclear bill.</summary>
    public async Task ResolveAsync(string billId, bool isInQuickBooks)
    {
        if (isInQuickBooks) await store.MarkSyncedAsync(billId, null);
        journal.Clear(billId);
        Log.Warning("Bill {Id} settled by the operator: in QuickBooks = {Yes}", billId, isInQuickBooks);
    }
}
```

`BillStore(string mysqlConn) : IBillStore` takes its SQL from `BillPush.cs`:
  - `GetPendingAsync`: the existing bill query, then **one** line query with `WHERE l.IDKEY IN @Ids`, grouped in memory. Return early when there are no bills.
  - `ReloadAsync`: the same two queries, with `AND b.TxnID = @Id`.
  - `StampPieceUomAsync`: the existing Piece lookup and update for one bill; do nothing when no `Piece` set exists.
  - `MarkSyncedAsync`: the existing update plus `AND Status = 'ADD'`, and `ExternalGUID = COALESCE(@QbTxnId, ExternalGUID)`. Throw `InvalidOperationException` when it affects 0 rows.

- [ ] **Step 4:** Run the tests. Expected: 6 pass.
- [ ] **Step 5:** Commit: `feat(core): journalled bill sending that never resends an unclear bill`

### Task 9: Config, history and runner

**Files:** Create `AmeSync.Core/Config/AppPaths.cs`, `SyncConfig.cs`, `ApiSettings.cs`, `AmeSync.Core/Runs/RunHistory.cs`, `SyncRunner.cs`; test `ConfigTests.cs`, `SyncRunnerTests.cs`

- [ ] **Step 1: Failing tests**

```csharp
// ConfigTests.cs
using AmeSync.Config;
using MySqlConnector;
namespace AmeSync.Tests;

public class ConfigTests
{
    [Fact] public void Password_is_not_stored_in_clear_text_and_round_trips()
    {
        var file = Path.Combine(Path.GetTempPath(), $"cfg-{Guid.NewGuid():N}.json");
        try
        {
            new SyncConfig { Server = "h", Password = "sample-pw!" }.Save(file);
            Assert.DoesNotContain("sample-pw!", File.ReadAllText(file));
            Assert.Equal("sample-pw!", SyncConfig.Load(file).Password);
        }
        finally { File.Delete(file); }
    }

    [Fact] public void Api_settings_are_imported()
    {
        var c = ApiSettings.Parse("""{"ConnectionStrings":{"DefaultConnection":"Server=db1;Port=3307;Database=amedb;User=u;Password=p;"},"QuickBooks":{"CompanyFile":"C:\\a.qbw"}}""");
        Assert.Equal(("db1", 3307u, "amedb", "C:\\a.qbw"), (c.Server, c.Port, c.Database, c.CompanyFile));
        Assert.True(new MySqlConnectionStringBuilder(c.ConnectionString).UseAffectedRows);
    }
}
```

```csharp
// SyncRunnerTests.cs
using AmeSync.Pulls;
using AmeSync.Qb;
using AmeSync.Runs;
namespace AmeSync.Tests;

public class SyncRunnerTests
{
    private sealed class Pull(Func<SyncResult> run) : IListPull
    { public Task<SyncResult> RunAsync(IProgress<PullProgress> p) => Task.FromResult(run()); }

    private static PullInfo Info(string key, Func<SyncResult> run) => new(key, key, key, (_, _) => new Pull(run));

    private static async Task<List<PullUpdate>> Run(params PullInfo[] pulls)
    {
        var updates = new List<PullUpdate>();
        await SyncRunner.RunAsync(new FakeQb(_ => ""), "", pulls, updates.Add, default);
        return updates.Where(u => u.State is PullState.Done or PullState.Failed).ToList();
    }

    [Fact] public async Task One_failed_list_does_not_stop_the_next()
    {
        var u = await Run(Info("a", () => throw new QbException("no access", refused: true)), Info("b", () => new(1, 1)));
        Assert.Equal(new[] { PullState.Failed, PullState.Done }, u.Select(x => x.State).ToArray());
    }

    [Fact] public async Task Lost_session_fails_the_rest()
    {
        var ran = false;
        var u = await Run(Info("a", () => throw new QbException("gone", sessionLost: true)), Info("b", () => { ran = true; return new(); }));
        Assert.False(ran);
        Assert.Equal(new[] { PullState.Failed, PullState.Failed }, u.Select(x => x.State).ToArray());
    }
}
```

- [ ] **Step 2: Implement**

```csharp
// AppPaths.cs
namespace AmeSync.Config;
public static class AppPaths
{
    public static string DataDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AME Inventory");
    public static string ConfigFile => Path.Combine(DataDir, "sync-config.json");
    public static string HistoryFile => Path.Combine(DataDir, "run-history.json");
    public static string JournalFile => Path.Combine(DataDir, "bill-journal.json");
    public static string LogDir => Path.Combine(DataDir, "logs");
    /// <summary>The app is installed in a subfolder of the API's folder.</summary>
    public static string ApiSettingsFile => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "appsettings.json"));
}
```

```csharp
// SyncConfig.cs
using System.Text.Json;
using System.Text.Json.Serialization;
using MySqlConnector;
namespace AmeSync.Config;
public sealed class SyncConfig
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public string Server { get; set; } = "localhost";
    public uint Port { get; set; } = 3306;
    public string Database { get; set; } = "amedb";
    public string User { get; set; } = "";
    public string ProtectedPassword { get; set; } = "";
    public string CompanyFile { get; set; } = "";
    public int RequestTimeoutSeconds { get; set; } = 180;
    public string Theme { get; set; } = "System";

    [JsonIgnore] public string Password
    {
        get => SecretProtector.Unprotect(ProtectedPassword);
        set => ProtectedPassword = SecretProtector.Protect(value);
    }
    [JsonIgnore] public string ConnectionString => new MySqlConnectionStringBuilder
    {
        Server = Server, Port = Port, Database = Database, UserID = User, Password = Password,
        CharacterSet = "utf8mb4", ConnectionTimeout = 5,
        UseAffectedRows = true,   // unchanged rows count as 0, not as inserted
    }.ConnectionString;

    public static SyncConfig Load(string path) =>
        JsonSerializer.Deserialize<SyncConfig>(File.ReadAllText(path)) ?? throw new InvalidDataException($"{path} is empty.");
    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, path, overwrite: true);
    }
}
```

```csharp
// ApiSettings.cs
using System.Text.Json;
using MySqlConnector;
namespace AmeSync.Config;
public static class ApiSettings
{
    public static SyncConfig Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var cs = new MySqlConnectionStringBuilder(
            doc.RootElement.GetProperty("ConnectionStrings").GetProperty("DefaultConnection").GetString()!);
        var file = doc.RootElement.TryGetProperty("QuickBooks", out var qb) && qb.TryGetProperty("CompanyFile", out var f) ? f.GetString() : "";
        return new() { Server = cs.Server, Port = cs.Port, Database = cs.Database, User = cs.UserID, Password = cs.Password, CompanyFile = file ?? "" };
    }

    /// <summary>Names of the database settings that differ. Never returns the values.</summary>
    public static IReadOnlyList<string> Differences(SyncConfig a, SyncConfig b)
    {
        var names = new List<string>();
        if (!a.Server.Equals(b.Server, StringComparison.OrdinalIgnoreCase)) names.Add("server");
        if (a.Port != b.Port) names.Add("port");
        if (!a.Database.Equals(b.Database, StringComparison.OrdinalIgnoreCase)) names.Add("database");
        if (a.User != b.User) names.Add("user");
        if (a.Password != b.Password) names.Add("password");
        return names;
    }
}
```

```csharp
// SyncRunner.cs
using System.Diagnostics;
using AmeSync.Pulls;
using AmeSync.Qb;
using Serilog;
namespace AmeSync.Runs;
public enum PullState { Running, Done, Failed }
public sealed record PullUpdate(string Key, PullState State, string Text, int Done = 0, int Total = 0, double Seconds = 0);

public static class SyncRunner
{
    private sealed class Direct(Action<PullProgress> report) : IProgress<PullProgress>
    { public void Report(PullProgress value) => report(value); }

    /// <param name="report">Called on the worker thread, in order.</param>
    public static async Task RunAsync(IQbClient qb, string mysqlConn, IEnumerable<PullInfo> pulls, Action<PullUpdate> report, CancellationToken ct)
    {
        string? lost = null;
        foreach (var pull in pulls)
        {
            ct.ThrowIfCancellationRequested();   // only between lists
            if (lost is not null) { report(new(pull.Key, PullState.Failed, $"Not run: {lost}")); continue; }
            var clock = Stopwatch.StartNew();
            report(new(pull.Key, PullState.Running, "Starting"));
            try
            {
                var result = await pull.Create(mysqlConn, qb).RunAsync(
                    new Direct(p => report(new(pull.Key, PullState.Running, p.Text, p.Done, p.Total))));
                Log.Information("{List}: {Result} in {Seconds:F1}s", pull.Label, result.ToString(), clock.Elapsed.TotalSeconds);
                report(new(pull.Key, PullState.Done, result.ToString(), result.Total, result.Total, clock.Elapsed.TotalSeconds));
            }
            catch (Exception ex)
            {
                if (ex is QbException { SessionLost: true }) lost = ex.Message;
                Log.Error(ex, "{List} failed", pull.Label);
                report(new(pull.Key, PullState.Failed, ex.Message, Seconds: clock.Elapsed.TotalSeconds));
            }
        }
    }
}
```

`RunHistory(string path)`: holds `List<RunRecord>` where `RunRecord(string Key, string Label, DateTime At, bool Ok, string Text, double Seconds)`. Methods `Add(RunRecord)` (newest first, trimmed to 200, saved through a temp file) and `Last(string key)`. An unreadable file is renamed to `.broken` and history restarts empty; unlike the journal, losing it is harmless.

- [ ] **Step 3:** `& $dotnet test AmeSync.Tests`. Expected: all pass; MySQL tests are skipped when the variable is unset.
- [ ] **Step 4:** Commit: `feat(core): config, run history and sync runner`

---

## Phase 3: Shell and Home

### Task 10: App shell

**Files:** Create `AmeSync.App/AmeSync.App.csproj`, `App.xaml(.cs)`, `AppHost.cs`, `ShellWindow.xaml(.cs)`, `Styles.xaml`, `ThemeHelper.cs`, `Converters.cs`, `StartupDiagnostics.cs`, `ViewModels/ShellViewModel.cs`; modify `InventoryApi.slnx`

- [ ] **Step 1:** Copy `$ref\QbSyncer.App\QbSyncer.App.csproj`. Set `AssemblyName` to `AmeSync`, `RootNamespace` to `AmeSync.App`, `ApplicationIcon` to `..\assets\icon.ico`, `Version` to `2.0.0`, enable `Nullable` and `ImplicitUsings`, and reference `AmeSync.Core`. Replace the `app.ico` resource with `<Resource Include="..\assets\icon.ico" Link="app.ico" />`. Keep `PlatformTarget` x86.
- [ ] **Step 2:** Port `App.xaml.cs`, `StartupDiagnostics.cs`, `ThemeHelper.cs` and `Converters.cs` with the Task 4 replacements. Changes: mutex `Global\AmeSync.SingleInstance`; log file `sync-app-.log`; on first run, import `AppPaths.ApiSettingsFile` when it exists, otherwise open Settings.
- [ ] **Step 3: `AppHost`** owns shared state and serializes all QuickBooks work:

```csharp
public sealed partial class AppHost : ObservableObject
{
    private readonly SemaphoreSlim _one = new(1, 1);
    private CancellationTokenSource? _cts;

    public SyncConfig Config { get; private set; }
    public RunHistory History { get; } = new(AppPaths.HistoryFile);
    public SnackbarService Snackbar { get; } = new();
    [ObservableProperty] private bool _busy;
    [ObservableProperty] private string _quickBooksText = "Not checked yet";
    [ObservableProperty] private bool? _quickBooksOk;
    [ObservableProperty] private DateTime? _quickBooksAt;

    public AppHost(SyncConfig config) => Config = config;
    public void Cancel() => _cts?.Cancel();
    public void Save(SyncConfig config) { config.Save(AppPaths.ConfigFile); Config = config; }
    public static void Ui(Action action) => Application.Current?.Dispatcher.BeginInvoke(action);

    /// <summary>Runs one QuickBooks job off the UI thread. Returns false when another job is running.</summary>
    public async Task<bool> WithQuickBooksAsync(Func<IQbClient, SyncConfig, CancellationToken, Task> job)
    {
        if (!await _one.WaitAsync(0)) return false;
        _cts = new CancellationTokenSource();
        var (config, ct) = (Config, _cts.Token);
        Busy = true;
        try
        {
            await Task.Run(async () =>
            {
                QbClient qb;
                try { qb = QbClient.Open(config.CompanyFile, config.RequestTimeoutSeconds); }
                catch (Exception ex) { Ui(() => SetQuickBooks(false, ex.Message)); throw; }
                using (qb)
                {
                    Ui(() => SetQuickBooks(true, qb.Info!.CompanyName));
                    await job(qb, config, ct);
                }
            });
            return true;
        }
        finally { Busy = false; _cts.Dispose(); _cts = null; _one.Release(); }
    }

    private void SetQuickBooks(bool ok, string text) => (QuickBooksOk, QuickBooksText, QuickBooksAt) = (ok, text, DateTime.Now);
}
```

Callers catch the exception and show `ex.Message`; `OperationCanceledException` shows "Cancelled".

- [ ] **Step 4: `ShellWindow`**: start from the reference XAML. Differences: 1120x720 (minimum 860x560); rail width bound to `RailCollapsed` (208 / 56) with a toggle button; four pages; each nav item has a tooltip and `AutomationProperties.Name`; no fixed footer. Status colours live in `Styles.xaml` as `OkBrush`, `WarnBrush`, `ErrorBrush`, with separate light and dark values set by `ThemeHelper`.
- [ ] **Step 5: Closing**: the window hides to the tray only while `Busy`; otherwise it exits. Tray menu: Open, Sync all, Exit. Exit while busy asks first.
- [ ] **Step 6:** Build and start the app. Check: opens without QuickBooks running, light and dark both readable, rail collapses, a second start is refused.
- [ ] **Step 7:** Commit: `feat(app): WPF shell with theme, tray and navigation`

### Task 11: Home

**Files:** Create `ViewModels/HomeViewModel.cs`, `PullRowViewModel.cs`, `Views/HomeView.xaml(.cs)`

- [ ] **Step 1: Row view model**

```csharp
public sealed partial class PullRowViewModel(PullInfo info, RunRecord? last) : ObservableObject
{
    public PullInfo Info { get; } = info;
    [ObservableProperty] private string _count = "-";
    [ObservableProperty] private string _text = last?.Text ?? "Never synced";
    [ObservableProperty] private DateTime? _at = last?.At;
    [ObservableProperty] private bool _failed = last is { Ok: false };
    [ObservableProperty] private bool _running;
    [ObservableProperty] private bool _indeterminate;
    [ObservableProperty] private double _percent;

    public void Apply(PullUpdate u)
    {
        Running = u.State == PullState.Running;
        Failed = u.State == PullState.Failed;
        Indeterminate = Running && u.Total == 0;
        Percent = u.Total == 0 ? 0 : 100.0 * u.Done / u.Total;
        Text = Running && u.Total > 0 ? $"{u.Text} {u.Done:N0} of {u.Total:N0}" : u.Text;
        if (!Running) At = DateTime.Now;
    }
}
```

- [ ] **Step 2: `HomeViewModel`**: `Rows` from `PullCatalog.All`; `SyncAllCommand`, `SyncOneCommand(PullRowViewModel)`, `CancelCommand`, `TestQuickBooksCommand`, `ReviewBillsCommand`. Sync commands call `host.WithQuickBooksAsync((qb, cfg, ct) => SyncRunner.RunAsync(qb, cfg.ConnectionString, pulls, u => AppHost.Ui(() => OnUpdate(u)), ct))`. `OnUpdate` finds the row, calls `Apply`, and adds a `RunRecord` on Done or Failed. All sync commands are disabled while `host.Busy`.
- [ ] **Step 3: Database timer**: a 30 s `DispatcherTimer`, skipped while the previous tick runs or the window is hidden. On a background thread it reads `SELECT COUNT(*)` for each `PullInfo.Table` (constants, never user input) and the pending bills. Wrap the handler in try/catch: an exception in an `async void` handler would stop the app.
- [ ] **Step 4: `HomeView`**, top to bottom:
  1. Title, with `Sync all` (primary) on the right. While busy it becomes `Cancel`.
  2. Two status pills: dot, name, detail, age. The QuickBooks pill has a Test button.
  3. Bills banner, hidden when nothing is pending.
  4. One card holding six rows, 56 px each: label, count (right-aligned), result with age, Run icon button. A running row shows a 3 px progress bar on its lower edge. A failed row shows its text in `ErrorBrush` with an icon, wrapping to 2 lines, with the full text in a tooltip.
- [ ] **Step 5:** Check with the database unreachable (set a wrong port in `sync-config.json`; do not stop the shared MySQL service): the page stays responsive with a clear message. Also check with QuickBooks closed, and with one list and all lists against a backup company file.
- [ ] **Step 6:** Commit: `feat(app): Home page with live sync progress`

---

## Phase 4: Bills

### Task 12: Bills page

**Files:** Create `ViewModels/BillsViewModel.cs`, `BillRowViewModel.cs`, `Views/BillsView.xaml(.cs)`

- [ ] **Step 1: Row state**

```csharp
public enum BillRowState { Ready, NeedsFixing, Unclear, Sending, Sent, Rejected }

public sealed partial class BillRowViewModel : ObservableObject
{
    public PendingBill Bill { get; }
    public BillCheckResult Check { get; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanSelect))] private BillRowState _state;
    [ObservableProperty] private bool _selected;
    [ObservableProperty] private string _message;
    public bool CanSelect => State is BillRowState.Ready or BillRowState.Rejected;

    public BillRowViewModel(PendingBill bill, JournalEntry? unsettled)
    {
        (Bill, Check) = (bill, BillCheck.Run(bill));
        _state = unsettled is not null ? BillRowState.Unclear
               : Check.Problems.Count > 0 ? BillRowState.NeedsFixing : BillRowState.Ready;
        _message = unsettled is not null
            ? $"Sent {unsettled.AttemptedAt:MMM d, HH:mm}, but the result is not known."
            : string.Join(" ", Check.Problems);
    }

    public void Apply(BillSendResult r)
    {
        Selected = false;
        Message = r.Message;
        State = r.Outcome switch
        {
            BillOutcome.Accepted => BillRowState.Sent,
            BillOutcome.Rejected => BillRowState.Rejected,
            _ => BillRowState.Unclear,
        };
    }
}
```

- [ ] **Step 2: `BillsViewModel`**: `LoadAsync` creates the journal and store, runs `RecoverAsync`, then builds rows. If the journal cannot be read, set `SendBlockedReason` and disable sending. `SendCommand` snapshots the ticked IDs, confirms `Send 3 bills, total 12,450.00, to QuickBooks?`, sets those rows to Sending, and runs `BillSender.SendAsync` inside `WithQuickBooksAsync`. In `finally`, reload rows still marked Sending, so an interrupted batch never leaves a wrong state. Nothing is ticked by default.
- [ ] **Step 3: `BillsView`**: two panes with a `GridSplitter`. Left: search box, `Select all ready`, virtualized `DataGrid` (tick, vendor, reference, date, total right-aligned, state chip). Right: bill header, problems and warnings, virtualized line grid (item, description, quantity, unit, cost, amount). The footer shows the ticked count and total beside `Send to QuickBooks`. Empty state: `No bills waiting`.
- [ ] **Step 4:** For an Unclear bill the right pane explains what to look for (vendor, reference, date, total) and offers `It is in QuickBooks` and `It is not there`. Each confirms, then calls `ResolveAsync`. The second dialog warns: "If the bill is in QuickBooks, sending it again creates a duplicate."
- [ ] **Step 5: Test on a backup company file and a copied database:**
  - one good bill, and one QuickBooks rejects (an invalid terms ListID);
  - a name containing `Ñ`;
  - end `AmeSync.exe` in Task Manager during a send, then restart: the bill must be Unclear or finished, never Ready;
  - make the database update fail right after a send (on the test copy, a trigger that rejects updates to `bill`), then remove the trigger: the bill must recover without being resent.
- [ ] **Step 6:** Commit: `feat(app): bill review and send`

---

## Phase 5: Activity and Settings

### Task 13: Activity

**Files:** Create `ViewModels/ActivityViewModel.cs`, `Views/ActivityView.xaml(.cs)`

- [ ] **Step 1:** Two tabs. Runs: `host.History` with list, time, result, duration. Log: the current day's file through the copied `LogFileReader` and `LogFilter`, with search, level filter, Refresh, Copy and Open log folder. Use `$ref\QbSyncer.App\Views\ActivityView.xaml` for the virtualized list.
- [ ] **Step 2:** Check with a log of at least 50,000 lines: scrolling and typing in search stay smooth.
- [ ] **Step 3:** Commit: `feat(app): activity page`

### Task 14: Settings

**Files:** Create `ViewModels/SettingsViewModel.cs`, `Views/SettingsView.xaml(.cs)`

- [ ] **Step 1:** Edit a copy of the config; Save replaces it. Server, database and user are required, port is 1-65535, timeout is 30-1800, and a company file, when given, must exist. Save is disabled while `host.Busy`. The password box is never pre-filled: blank keeps the saved password.
- [ ] **Step 2:** `Test database` uses the unsaved values and shows server version and database. `Test QuickBooks` opens a session with the unsaved company file.
- [ ] **Step 3:** When `ApiSettings.Differences` is not empty, show `The API uses different database settings: server, user.` If the API file cannot be read, hide the notice and log it.
- [ ] **Step 4:** Check: wrong password, wrong port, first run with and without `appsettings.json`, theme change without restart.
- [ ] **Step 5:** Commit: `feat(app): settings with connection tests`

---

## Phase 6: Release

### Task 15: Publish and installer

**Files:** Modify `publish.ps1`, `installer.iss`

- [ ] **Step 1:** In `publish.ps1`, after the API publish succeeds, run the tests, then publish the app to `publish\AmeSync` with `-c Release -r win-x86 --self-contained true` (folder publish, not single file). Then clear NXCOMPAT on `AmeSync.exe` using the block from `QB-SYNCER\installers\build-installer.ps1`; without it, QuickBooks 2012 can crash the app during the permission prompt. Fail the script on any non-zero exit code. Use the full `dotnet.exe` path, since `dotnet` is not on PATH.
- [ ] **Step 2:** In `installer.iss`:
  - version `2.0.0`;
  - `Source: "publish\AmeSync\*"; DestDir: "{app}\AmeSync"; Flags: ignoreversion recursesubdirs`;
  - `[Dirs] Name: "{commonappdata}\AME Inventory"; Permissions: users-modify`, so a second Windows user can also write there;
  - both shortcuts become `AME Inventory Sync`, pointing to `{app}\AmeSync\AmeSync.exe`;
  - `[InstallDelete]` removes the two old `AME Sync Console` shortcuts;
  - stop the service in `PrepareToInstall`, before files are copied, and wait until it has stopped (today it is stopped only afterwards, while its exe is in use);
  - update the finish message.
- [ ] **Step 3:** Build the installer. Test an upgrade from 1.0.2 and a clean install on a VM or spare PC. Check: service running, Swagger opens, `appsettings.json` unchanged, app imports settings, uninstall removes the service.
- [ ] **Step 4:** Commit: `build: ship AME Inventory Sync with the API`

### Task 16: Remove the console

Do this only after Task 12's checks pass on real QuickBooks.

- [ ] **Step 1:** Delete `InventoryApi/QuickBooks/`, `InventoryApi/run-sync.ps1`, the `--sync` block and `using InventoryApi.QuickBooks;` in `Program.cs`, and the `SyncBuild` property group. Remove `-p:SyncBuild=false` from `publish.ps1`. Remove the `Dapper` package from the API if nothing else uses it.
- [ ] **Step 2:** Update `CLAUDE.md` and `README.md` here, and the parent `CLAUDE.md`: new projects, commands and deployment.
- [ ] **Step 3:** Build the solution and run all tests. Start the API and check `GET /api/vendor` and Swagger.
- [ ] **Step 4:** Commit: `refactor: remove the sync console, replaced by AME Inventory Sync`

---

## Release checklist

- [ ] All tests pass, including MySQL tests with `AMESYNC_TEST_MYSQL` set.
- [ ] All six pulls match QuickBooks row counts on the backup company file.
- [ ] The kill and failed-update tests in Task 12 never produced a duplicate bill.
- [ ] Light, dark, 125% and 150% scaling are readable; every action works from the keyboard.
- [ ] The API and mobile app work as before.
- [ ] The serial/lot element order is confirmed for the client's QuickBooks version, or no bill uses them.
