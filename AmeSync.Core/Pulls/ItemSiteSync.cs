using System.Xml.Linq;
using AmeSync.Qb;
using Dapper;
using MySqlConnector;
using static AmeSync.Qb.QbXml;

namespace AmeSync.Pulls;

/// <summary>
/// Pulls all ItemSites records from QuickBooks and upserts them into
/// the MySQL `itemsites` table, keyed on ListID.
/// Captures per-site quantities for every inventory and assembly item.
/// </summary>
public sealed class ItemSiteSync(string mysqlConn, IQbClient qb) : IListPull
{
    // ── QBXML request ────────────────────────────────────────────────────────

    private string BuildRequest() => $"""
        <?xml version="1.0" encoding="utf-8"?>
        <?qbxml version="{qb.QbXmlVersion}"?>
        <QBXML>
          <QBXMLMsgsRq onError="continueOnError">
            <ItemSitesQueryRq requestID="1">
              <ActiveStatus>All</ActiveStatus>
            </ItemSitesQueryRq>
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

    private static List<ItemSiteRow> ParseResponse(string xml)
    {
        var rs = QbResponse.Read(xml, "ItemSitesQueryRs");

        return rs.Elements("ItemSitesRet").Select(e => new ItemSiteRow
        {
            ListID       = Val(e, "ListID") ?? string.Empty,
            TimeCreated  = ParseDt(Val(e, "TimeCreated")),
            TimeModified = ParseDt(Val(e, "TimeModified")),
            EditSequence = Val(e, "EditSequence"),

            ItemInventoryAssemblyRef_ListID   = Val(e, "ItemInventoryAssemblyRef/ListID"),
            ItemInventoryAssemblyRef_FullName = Val(e, "ItemInventoryAssemblyRef/FullName"),

            ItemInventoryRef_ListID   = Val(e, "ItemInventoryRef/ListID"),
            ItemInventoryRef_FullName = Val(e, "ItemInventoryRef/FullName"),

            InventorySiteRef_ListID   = Val(e, "InventorySiteRef/ListID"),
            InventorySiteRef_FullName = Val(e, "InventorySiteRef/FullName"),

            InventorySiteLocationRef_ListID   = Val(e, "InventorySiteLocationRef/ListID"),
            InventorySiteLocationRef_FullName = Val(e, "InventorySiteLocationRef/FullName"),

            ReorderLevel                          = Val(e, "ReorderLevel"),
            QuantityOnHand                        = ParseDec(Val(e, "QuantityOnHand")),
            QuantityOnPurchaseOrders              = ParseDec(Val(e, "QuantityOnPurchaseOrders")),
            QuantityOnSalesOrders                 = ParseDec(Val(e, "QuantityOnSalesOrders")),
            QuantityToBeBuiltByPendingBuildTxns   = ParseDec(Val(e, "QuantityToBeBuiltByPendingBuildTxns")),
            QuantityRequiredByPendingBuildTxns    = ParseDec(Val(e, "QuantityRequiredByPendingBuildTxns")),
            QuantityOnPendingTransfers            = ParseDec(Val(e, "QuantityOnPendingTransfers")),
            AssemblyBuildPoint                    = ParseDec(Val(e, "AssemblyBuildPoint")),

            UserData = Val(e, "UserData"),
            Status   = Val(e, "Status"),
        }).ToList();
    }

    // ── MySQL upsert ─────────────────────────────────────────────────────────

    private async Task<SyncResult> UpsertAsync(List<ItemSiteRow> rows, IProgress<PullProgress> progress)
    {
        const string sql = """
            INSERT INTO itemsites (
                ListID, TimeCreated, TimeModified, EditSequence,
                ItemInventoryAssemblyRef_ListID, ItemInventoryAssemblyRef_FullName,
                ItemInventoryRef_ListID, ItemInventoryRef_FullName,
                InventorySiteRef_ListID, InventorySiteRef_FullName,
                InventorySiteLocationRef_ListID, InventorySiteLocationRef_FullName,
                ReorderLevel,
                QuantityOnHand, QuantityOnPurchaseOrders, QuantityOnSalesOrders,
                QuantityToBeBuiltByPendingBuildTxns, QuantityRequiredByPendingBuildTxns,
                QuantityOnPendingTransfers, AssemblyBuildPoint,
                UserData, Status
            ) VALUES (
                @ListID, @TimeCreated, @TimeModified, @EditSequence,
                @ItemInventoryAssemblyRef_ListID, @ItemInventoryAssemblyRef_FullName,
                @ItemInventoryRef_ListID, @ItemInventoryRef_FullName,
                @InventorySiteRef_ListID, @InventorySiteRef_FullName,
                @InventorySiteLocationRef_ListID, @InventorySiteLocationRef_FullName,
                @ReorderLevel,
                @QuantityOnHand, @QuantityOnPurchaseOrders, @QuantityOnSalesOrders,
                @QuantityToBeBuiltByPendingBuildTxns, @QuantityRequiredByPendingBuildTxns,
                @QuantityOnPendingTransfers, @AssemblyBuildPoint,
                @UserData, @Status
            )
            ON DUPLICATE KEY UPDATE
                TimeModified                          = VALUES(TimeModified),
                EditSequence                          = VALUES(EditSequence),
                ItemInventoryAssemblyRef_ListID       = VALUES(ItemInventoryAssemblyRef_ListID),
                ItemInventoryAssemblyRef_FullName     = VALUES(ItemInventoryAssemblyRef_FullName),
                ItemInventoryRef_ListID               = VALUES(ItemInventoryRef_ListID),
                ItemInventoryRef_FullName             = VALUES(ItemInventoryRef_FullName),
                InventorySiteRef_ListID               = VALUES(InventorySiteRef_ListID),
                InventorySiteRef_FullName             = VALUES(InventorySiteRef_FullName),
                InventorySiteLocationRef_ListID       = VALUES(InventorySiteLocationRef_ListID),
                InventorySiteLocationRef_FullName     = VALUES(InventorySiteLocationRef_FullName),
                ReorderLevel                          = VALUES(ReorderLevel),
                QuantityOnHand                        = VALUES(QuantityOnHand),
                QuantityOnPurchaseOrders              = VALUES(QuantityOnPurchaseOrders),
                QuantityOnSalesOrders                 = VALUES(QuantityOnSalesOrders),
                QuantityToBeBuiltByPendingBuildTxns   = VALUES(QuantityToBeBuiltByPendingBuildTxns),
                QuantityRequiredByPendingBuildTxns    = VALUES(QuantityRequiredByPendingBuildTxns),
                QuantityOnPendingTransfers            = VALUES(QuantityOnPendingTransfers),
                AssemblyBuildPoint                    = VALUES(AssemblyBuildPoint),
                UserData                              = VALUES(UserData),
                Status                               = VALUES(Status)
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

internal class ItemSiteRow
{
    public string    ListID       { get; set; } = string.Empty;
    public DateTime? TimeCreated  { get; set; }
    public DateTime? TimeModified { get; set; }
    public string?   EditSequence { get; set; }

    public string? ItemInventoryAssemblyRef_ListID   { get; set; }
    public string? ItemInventoryAssemblyRef_FullName { get; set; }

    public string? ItemInventoryRef_ListID   { get; set; }
    public string? ItemInventoryRef_FullName { get; set; }

    public string? InventorySiteRef_ListID   { get; set; }
    public string? InventorySiteRef_FullName { get; set; }

    public string? InventorySiteLocationRef_ListID   { get; set; }
    public string? InventorySiteLocationRef_FullName { get; set; }

    public string?   ReorderLevel                        { get; set; }
    public decimal?  QuantityOnHand                      { get; set; }
    public decimal?  QuantityOnPurchaseOrders            { get; set; }
    public decimal?  QuantityOnSalesOrders               { get; set; }
    public decimal?  QuantityToBeBuiltByPendingBuildTxns { get; set; }
    public decimal?  QuantityRequiredByPendingBuildTxns  { get; set; }
    public decimal?  QuantityOnPendingTransfers          { get; set; }
    public decimal?  AssemblyBuildPoint                  { get; set; }

    public string? UserData { get; set; }
    public string? Status   { get; set; }
}
