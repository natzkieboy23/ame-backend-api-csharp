using System.Xml.Linq;
using AmeSync.Qb;
using Dapper;
using MySqlConnector;
using static AmeSync.Qb.QbXml;

namespace AmeSync.Pulls;

/// <summary>
/// Pulls all UnitOfMeasureSet records from QuickBooks and upserts them into
/// the MySQL `unitofmeasureset` table, keyed on ListID.
/// </summary>
public sealed class UOMSetSync(string mysqlConn, IQbClient qb) : IListPull
{
    // ── QBXML request ────────────────────────────────────────────────────────

    private string BuildRequest() => $"""
        <?xml version="1.0" encoding="utf-8"?>
        <?qbxml version="{qb.QbXmlVersion}"?>
        <QBXML>
          <QBXMLMsgsRq onError="continueOnError">
            <UnitOfMeasureSetQueryRq requestID="1">
              <ActiveStatus>All</ActiveStatus>
            </UnitOfMeasureSetQueryRq>
          </QBXMLMsgsRq>
        </QBXML>
        """;

    // ── Public entry point ───────────────────────────────────────────────────

    public async Task<SyncResult> RunAsync(IProgress<PullProgress> progress)
    {
        progress.Report(new("Reading from QuickBooks", 0, 0));
        var responseXml = qb.Send(BuildRequest());

        var rows = ParseResponse(responseXml);

        if (rows.Count == 0) return new SyncResult();

        return await UpsertAsync(rows, progress);
    }

    // ── XML parsing ──────────────────────────────────────────────────────────

    private static List<UOMSetRow> ParseResponse(string xml)
    {
        var rs = QbResponse.Read(xml, "UnitOfMeasureSetQueryRs");

        return rs.Elements("UnitOfMeasureSetRet").Select(e =>
        {
            var baseUnit = e.Element("BaseUnit");
            return new UOMSetRow
            {
                ListID               = Val(e, "ListID") ?? string.Empty,
                TimeCreated          = ParseDt(Val(e, "TimeCreated")),
                TimeModified         = ParseDt(Val(e, "TimeModified")),
                EditSequence         = Val(e, "EditSequence"),
                Name                 = Val(e, "Name"),
                IsActive             = Val(e, "IsActive"),
                UnitOfMeasureType    = Val(e, "UnitOfMeasureType"),
                BaseUnitName         = baseUnit?.Element("Name")?.Value?.Trim(),
                BaseUnitAbbreviation = baseUnit?.Element("Abbreviation")?.Value?.Trim(),
                UserData             = Val(e, "UserData"),
            };
        }).ToList();
    }

    // ── MySQL upsert ─────────────────────────────────────────────────────────

    private async Task<SyncResult> UpsertAsync(List<UOMSetRow> rows, IProgress<PullProgress> progress)
    {
        const string sql = """
            INSERT INTO unitofmeasureset (
                ListID, TimeCreated, TimeModified, EditSequence,
                Name, IsActive, UnitOfMeasureType,
                BaseUnitName, BaseUnitAbbreviation, UserData
            ) VALUES (
                @ListID, @TimeCreated, @TimeModified, @EditSequence,
                @Name, @IsActive, @UnitOfMeasureType,
                @BaseUnitName, @BaseUnitAbbreviation, @UserData
            )
            ON DUPLICATE KEY UPDATE
                TimeModified         = VALUES(TimeModified),
                EditSequence         = VALUES(EditSequence),
                Name                 = VALUES(Name),
                IsActive             = VALUES(IsActive),
                UnitOfMeasureType    = VALUES(UnitOfMeasureType),
                BaseUnitName         = VALUES(BaseUnitName),
                BaseUnitAbbreviation = VALUES(BaseUnitAbbreviation),
                UserData             = VALUES(UserData)
            """;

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
    }
}

// ── Internal row model ────────────────────────────────────────────────────────

internal class UOMSetRow
{
    public string    ListID               { get; set; } = string.Empty;
    public DateTime? TimeCreated          { get; set; }
    public DateTime? TimeModified         { get; set; }
    public string?   EditSequence         { get; set; }
    public string?   Name                 { get; set; }
    public string?   IsActive             { get; set; }
    public string?   UnitOfMeasureType    { get; set; }
    public string?   BaseUnitName         { get; set; }
    public string?   BaseUnitAbbreviation { get; set; }
    public string?   UserData             { get; set; }
}
