using AmeSync.Sending;
using Dapper;
using MySqlConnector;
namespace AmeSync.Transfers;

public interface ITransferStore
{
    Task<IReadOnlyList<PendingTransfer>> GetPendingAsync();
    /// <summary>The transfer as it is now, or null when it is no longer waiting to be sent.</summary>
    Task<PendingTransfer?> ReloadAsync(string id);
    Task MarkSyncedAsync(string id, string? qbTxnId);
}

public sealed class TransferStore(string mysqlConn) : ITransferStore
{
    private const string HeadSql = """
        SELECT TxnID, TxnDate, RefNumber, Memo,
               FromInventorySiteRef_ListID AS FromSite_ListID, FromInventorySiteRef_FullName AS FromSite_FullName,
               ToInventorySiteRef_ListID AS ToSite_ListID, ToInventorySiteRef_FullName AS ToSite_FullName
        FROM transferinventory
        WHERE Status = 'ADD'
        """;
    private const string LineSql = """
        SELECT IDKEY, ItemRef_ListID, ItemRef_FullName, QuantityTransferred AS Quantity
        FROM transferinventorylinedetail
        WHERE IDKEY IN @Ids
        ORDER BY SeqNum
        """;
    // Values are passed in, not joined: the tables have different collations, which MySQL refuses to compare.
    private const string StockSql = """
        SELECT ItemInventoryRef_ListID AS Item, InventorySiteRef_ListID AS Site, SUM(QuantityOnHand) AS OnHand
        FROM itemsites
        WHERE InventorySiteRef_ListID IN @Sites AND ItemInventoryRef_ListID IN @Items
          AND COALESCE(InventorySiteLocationRef_ListID, '') = ''
        GROUP BY ItemInventoryRef_ListID, InventorySiteRef_ListID
        """;
    private sealed record Stock(string Item, string Site, decimal? OnHand);

    public async Task<IReadOnlyList<PendingTransfer>> GetPendingAsync()
    {
        await using var conn = new MySqlConnection(mysqlConn);
        return await LoadAsync(conn, HeadSql + "\nORDER BY TxnDate DESC", null);
    }

    public async Task<PendingTransfer?> ReloadAsync(string id)
    {
        await using var conn = new MySqlConnection(mysqlConn);
        return (await LoadAsync(conn, HeadSql + "\nAND TxnID = @id", new { id })).SingleOrDefault();
    }

    private static async Task<IReadOnlyList<PendingTransfer>> LoadAsync(MySqlConnection conn, string sql, object? args)
    {
        var heads = (await conn.QueryAsync<TransferSummary>(sql, args)).ToList();
        if (heads.Count == 0) return [];
        var lines = (await conn.QueryAsync<TransferLine>(LineSql, new { Ids = heads.Select(h => h.TxnID) })).ToLookup(l => l.IDKEY);

        var refs = await References.LoadAsync(conn, heads.SelectMany(h => new[]
            {
                (RefKind.Site, h.FromSite_ListID, h.FromSite_FullName), (RefKind.Site, h.ToSite_ListID, h.ToSite_FullName),
            }).Concat(lines.SelectMany(g => g).Select(l => (RefKind.Item, l.ItemRef_ListID, l.ItemRef_FullName))));
        var transfers = heads.Select(h => Link(new PendingTransfer(h, lines[h.TxnID].ToList()), refs)).ToList();

        var sites = heads.Select(h => h.FromSite_ListID).OfType<string>().Distinct().ToList();
        var items = lines.SelectMany(g => g).Select(l => l.ItemRef_ListID).OfType<string>().Distinct().ToList();
        if (sites.Count > 0 && items.Count > 0)
        {
            var stock = (await conn.QueryAsync<Stock>(StockSql, new { Sites = sites, Items = items })).ToDictionary(s => (s.Item, s.Site), s => s.OnHand);
            foreach (var h in heads)
                foreach (var l in lines[h.TxnID])
                    if (l.ItemRef_ListID is { } item && h.FromSite_ListID is { } site) l.OnHand = stock.GetValueOrDefault((item, site));
        }
        return transfers;
    }

    /// <summary>Uses the current IDs in memory only: the saved transfer keeps what was submitted.</summary>
    private static PendingTransfer Link(PendingTransfer t, References refs)
    {
        var h = t.Transfer;
        if (refs.Replace(RefKind.Site, h.FromSite_ListID, h.FromSite_FullName, "From site", t.References) is { } from) h.FromSite_ListID = from.ListID;
        if (refs.Replace(RefKind.Site, h.ToSite_ListID, h.ToSite_FullName, "To site", t.References) is { } to) h.ToSite_ListID = to.ListID;
        for (var i = 0; i < t.Lines.Count; i++)
            if (refs.Replace(RefKind.Item, t.Lines[i].ItemRef_ListID, t.Lines[i].ItemRef_FullName, $"Line {i + 1}", t.References) is { } item)
                t.Lines[i].ItemRef_ListID = item.ListID;
        return t;
    }

    public async Task MarkSyncedAsync(string id, string? qbTxnId)
    {
        await using var conn = new MySqlConnection(mysqlConn);
        var rows = await conn.ExecuteAsync("""
            UPDATE transferinventory
            SET Status = 'Synced', ExternalGUID = COALESCE(@qbTxnId, ExternalGUID), TimeModified = @Now
            WHERE TxnID = @id AND Status = 'ADD'
            """, new { id, qbTxnId, Now = DateTime.UtcNow });
        if (rows == 0) throw new InvalidOperationException($"Transfer {id} is no longer waiting to be sent.");
    }
}
