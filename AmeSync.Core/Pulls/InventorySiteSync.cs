using System.Xml.Linq;
using AmeSync.Qb;
using Dapper;
using MySqlConnector;
using static AmeSync.Qb.QbXml;

namespace AmeSync.Pulls;

/// <summary>
/// Pulls all InventorySite records from QuickBooks and upserts them into
/// the MySQL `inventorysite` table, keyed on ListID.
/// </summary>
public sealed class InventorySiteSync(string mysqlConn, IQbClient qb) : IListPull
{
    // ── QBXML request ────────────────────────────────────────────────────────

    private string BuildRequest() => $"""
        <?xml version="1.0" encoding="utf-8"?>
        <?qbxml version="{qb.QbXmlVersion}"?>
        <QBXML>
          <QBXMLMsgsRq onError="continueOnError">
            <InventorySiteQueryRq requestID="1">
              <ActiveStatus>All</ActiveStatus>
            </InventorySiteQueryRq>
          </QBXMLMsgsRq>
        </QBXML>
        """;

    // ── Public entry point ───────────────────────────────────────────────────

    public async Task<SyncResult> RunAsync(IProgress<PullProgress> progress)
    {
        progress.Report(new("Reading from QuickBooks", 0, 0));
        var responseXml = qb.Send(BuildRequest());

        var sites = ParseResponse(responseXml);

        if (sites.Count == 0) return new SyncResult();

        return await UpsertAsync(sites, progress, MissingRows.IsComplete(responseXml, "InventorySiteQueryRs"));
    }

    // ── XML parsing ──────────────────────────────────────────────────────────

    private static List<InventorySiteRow> ParseResponse(string xml)
    {
        var rs = QbResponse.Read(xml, "InventorySiteQueryRs");

        return rs.Elements("InventorySiteRet").Select(e => new InventorySiteRow
        {
            ListID       = Val(e, "ListID") ?? string.Empty,
            TimeCreated  = ParseDt(Val(e, "TimeCreated")),
            TimeModified = ParseDt(Val(e, "TimeModified")),
            EditSequence = Val(e, "EditSequence"),
            Name         = Val(e, "Name"),
            IsActive     = Val(e, "IsActive"),

            ParentSiteRef_ListID   = Val(e, "ParentSiteRef/ListID"),
            ParentSiteRef_FullName = Val(e, "ParentSiteRef/FullName"),

            IsDefaultSite = Val(e, "IsDefaultSite"),
            SiteDesc      = Val(e, "SiteDesc"),
            Contact       = Val(e, "Contact"),
            Phone         = Val(e, "Phone"),
            Fax           = Val(e, "Fax"),
            Email         = Val(e, "Email"),

            SiteAddress_Addr1      = Val(e, "SiteAddress/Addr1"),
            SiteAddress_Addr2      = Val(e, "SiteAddress/Addr2"),
            SiteAddress_Addr3      = Val(e, "SiteAddress/Addr3"),
            SiteAddress_Addr4      = Val(e, "SiteAddress/Addr4"),
            SiteAddress_Addr5      = Val(e, "SiteAddress/Addr5"),
            SiteAddress_City       = Val(e, "SiteAddress/City"),
            SiteAddress_State      = Val(e, "SiteAddress/State"),
            SiteAddress_PostalCode = Val(e, "SiteAddress/PostalCode"),
            SiteAddress_Country    = Val(e, "SiteAddress/Country"),

            SiteAddressBlock_Addr1 = Val(e, "SiteAddressBlock/Addr1"),
            SiteAddressBlock_Addr2 = Val(e, "SiteAddressBlock/Addr2"),
            SiteAddressBlock_Addr3 = Val(e, "SiteAddressBlock/Addr3"),
            SiteAddressBlock_Addr4 = Val(e, "SiteAddressBlock/Addr4"),
            SiteAddressBlock_Addr5 = Val(e, "SiteAddressBlock/Addr5"),

            UserData = Val(e, "UserData"),
        }).ToList();
    }

    // ── MySQL upsert ─────────────────────────────────────────────────────────

    private async Task<SyncResult> UpsertAsync(List<InventorySiteRow> rows, IProgress<PullProgress> progress, bool complete)
    {
        const string sql = """
            INSERT INTO inventorysite (
                ListID, TimeCreated, TimeModified, EditSequence,
                Name, IsActive,
                ParentSiteRef_ListID, ParentSiteRef_FullName,
                IsDefaultSite, SiteDesc, Contact, Phone, Fax, Email,
                SiteAddress_Addr1, SiteAddress_Addr2, SiteAddress_Addr3,
                SiteAddress_Addr4, SiteAddress_Addr5,
                SiteAddress_City, SiteAddress_State,
                SiteAddress_PostalCode, SiteAddress_Country,
                SiteAddressBlock_Addr1, SiteAddressBlock_Addr2,
                SiteAddressBlock_Addr3, SiteAddressBlock_Addr4,
                SiteAddressBlock_Addr5,
                UserData
            ) VALUES (
                @ListID, @TimeCreated, @TimeModified, @EditSequence,
                @Name, @IsActive,
                @ParentSiteRef_ListID, @ParentSiteRef_FullName,
                @IsDefaultSite, @SiteDesc, @Contact, @Phone, @Fax, @Email,
                @SiteAddress_Addr1, @SiteAddress_Addr2, @SiteAddress_Addr3,
                @SiteAddress_Addr4, @SiteAddress_Addr5,
                @SiteAddress_City, @SiteAddress_State,
                @SiteAddress_PostalCode, @SiteAddress_Country,
                @SiteAddressBlock_Addr1, @SiteAddressBlock_Addr2,
                @SiteAddressBlock_Addr3, @SiteAddressBlock_Addr4,
                @SiteAddressBlock_Addr5,
                @UserData
            )
            ON DUPLICATE KEY UPDATE
                TimeModified           = VALUES(TimeModified),
                EditSequence           = VALUES(EditSequence),
                Name                   = VALUES(Name),
                IsActive               = VALUES(IsActive),
                ParentSiteRef_ListID   = VALUES(ParentSiteRef_ListID),
                ParentSiteRef_FullName = VALUES(ParentSiteRef_FullName),
                IsDefaultSite          = VALUES(IsDefaultSite),
                SiteDesc               = VALUES(SiteDesc),
                Contact                = VALUES(Contact),
                Phone                  = VALUES(Phone),
                Fax                    = VALUES(Fax),
                Email                  = VALUES(Email),
                SiteAddress_Addr1      = VALUES(SiteAddress_Addr1),
                SiteAddress_Addr2      = VALUES(SiteAddress_Addr2),
                SiteAddress_Addr3      = VALUES(SiteAddress_Addr3),
                SiteAddress_Addr4      = VALUES(SiteAddress_Addr4),
                SiteAddress_Addr5      = VALUES(SiteAddress_Addr5),
                SiteAddress_City       = VALUES(SiteAddress_City),
                SiteAddress_State      = VALUES(SiteAddress_State),
                SiteAddress_PostalCode = VALUES(SiteAddress_PostalCode),
                SiteAddress_Country    = VALUES(SiteAddress_Country),
                SiteAddressBlock_Addr1 = VALUES(SiteAddressBlock_Addr1),
                SiteAddressBlock_Addr2 = VALUES(SiteAddressBlock_Addr2),
                SiteAddressBlock_Addr3 = VALUES(SiteAddressBlock_Addr3),
                SiteAddressBlock_Addr4 = VALUES(SiteAddressBlock_Addr4),
                SiteAddressBlock_Addr5 = VALUES(SiteAddressBlock_Addr5),
                UserData               = VALUES(UserData)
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
        result = await MissingRows.TurnOffAsync(conn, tx, "inventorysite", rows.Select(r => r.ListID), complete, result);
        await tx.CommitAsync();
        return result;
    }
}

// ── Internal row model ────────────────────────────────────────────────────────

internal class InventorySiteRow
{
    public string    ListID       { get; set; } = string.Empty;
    public DateTime? TimeCreated  { get; set; }
    public DateTime? TimeModified { get; set; }
    public string?   EditSequence { get; set; }
    public string?   Name         { get; set; }
    public string?   IsActive     { get; set; }

    public string?   ParentSiteRef_ListID   { get; set; }
    public string?   ParentSiteRef_FullName { get; set; }

    public string?   IsDefaultSite { get; set; }
    public string?   SiteDesc      { get; set; }
    public string?   Contact       { get; set; }
    public string?   Phone         { get; set; }
    public string?   Fax           { get; set; }
    public string?   Email         { get; set; }

    public string?   SiteAddress_Addr1      { get; set; }
    public string?   SiteAddress_Addr2      { get; set; }
    public string?   SiteAddress_Addr3      { get; set; }
    public string?   SiteAddress_Addr4      { get; set; }
    public string?   SiteAddress_Addr5      { get; set; }
    public string?   SiteAddress_City       { get; set; }
    public string?   SiteAddress_State      { get; set; }
    public string?   SiteAddress_PostalCode { get; set; }
    public string?   SiteAddress_Country    { get; set; }

    public string?   SiteAddressBlock_Addr1 { get; set; }
    public string?   SiteAddressBlock_Addr2 { get; set; }
    public string?   SiteAddressBlock_Addr3 { get; set; }
    public string?   SiteAddressBlock_Addr4 { get; set; }
    public string?   SiteAddressBlock_Addr5 { get; set; }

    public string?   UserData { get; set; }
}
