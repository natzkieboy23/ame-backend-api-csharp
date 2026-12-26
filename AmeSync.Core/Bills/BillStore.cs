using AmeSync.Sending;
using Dapper;
using MySqlConnector;

namespace AmeSync.Bills;

public sealed class BillStore(string mysqlConn) : IBillStore
{
    private const string BillSql = """
        SELECT b.TxnID, b.VendorRef_ListID, b.VendorRef_FullName,
               b.APAccountRef_ListID, b.TermsRef_ListID,
               b.TxnDate, b.DueDate, b.RefNumber, b.Memo, b.Status
        FROM bill b
        WHERE b.Status = 'ADD'
        """;

    // The tables were created with different collations (see schema/*.sql), which MySQL refuses to
    // compare. The explicit collation is the one of iteminventory.ListID, so its index is still used.
    private const string LineSql = """
        SELECT l.TxnLineID, l.IDKEY, l.SeqNum,
               l.ItemRef_ListID, l.ItemRef_FullName,
               l.Description, l.Quantity,
               COALESCE(NULLIF(l.UnitOfMeasure, ''), u.BaseUnitName) AS UnitOfMeasure,
               l.Cost, l.Amount,
               l.InventorySiteRef_ListID, l.InventorySiteRef_FullName,
               l.SerialNumber, l.LotNumber,
               l.ClassRef_ListID, l.ClassRef_FullName
        FROM txnitemlinedetail l
        LEFT JOIN iteminventory i ON i.ListID = CONVERT(l.ItemRef_ListID USING utf8mb4) COLLATE utf8mb4_unicode_ci
        LEFT JOIN unitofmeasureset u ON u.ListID = CONVERT(i.UnitOfMeasureSetRef_ListID USING utf8mb4) COLLATE utf8mb4_unicode_ci
        WHERE l.IDKEY IN @Ids
        ORDER BY l.SeqNum
        """;

    public async Task<IReadOnlyList<PendingBill>> GetPendingAsync()
    {
        await using var conn = new MySqlConnection(mysqlConn);
        return await LoadAsync(conn, BillSql + "\nORDER BY b.TxnDate DESC", null);
    }

    public async Task<PendingBill?> ReloadAsync(string billId)
    {
        await using var conn = new MySqlConnection(mysqlConn);
        return (await LoadAsync(conn, BillSql + "\nAND b.TxnID = @Id", new { Id = billId })).SingleOrDefault();
    }

    private static async Task<IReadOnlyList<PendingBill>> LoadAsync(MySqlConnection conn, string sql, object? args)
    {
        var bills = (await conn.QueryAsync<BillSummary>(sql, args)).ToList();
        if (bills.Count == 0) return [];
        var lines = (await conn.QueryAsync<LineRow>(LineSql, new { Ids = bills.Select(b => b.TxnID) })).ToLookup(l => l.IDKEY);
        var refs = await References.LoadAsync(conn, bills.Select(b => (RefKind.Vendor, (string?)b.VendorRef_ListID, b.VendorRef_FullName))
            .Concat(lines.SelectMany(g => g).SelectMany(l => new[]
            {
                (RefKind.Item, l.ItemRef_ListID, l.ItemRef_FullName),
                (RefKind.Site, l.InventorySiteRef_ListID, l.InventorySiteRef_FullName),
            })));
        return bills.Select(b => Link(new PendingBill(b, lines[b.TxnID].ToList()), refs)).ToList();
    }

    /// <summary>Uses the current IDs in memory only: the saved bill keeps what was submitted.</summary>
    private static PendingBill Link(PendingBill bill, References refs)
    {
        if (refs.Replace(RefKind.Vendor, bill.Bill.VendorRef_ListID, bill.Bill.VendorRef_FullName, "Vendor", bill.References) is { } vendor)
            bill.Bill.VendorRef_ListID = vendor.ListID;
        for (var i = 0; i < bill.Lines.Count; i++)
        {
            var line = bill.Lines[i];
            if (refs.Replace(RefKind.Item, line.ItemRef_ListID, line.ItemRef_FullName, $"Line {i + 1}", bill.References) is { } item)
            {
                line.ItemRef_ListID = item.ListID;
                if (string.IsNullOrWhiteSpace(line.UnitOfMeasure)) line.UnitOfMeasure = item.Unit;
            }
            if (refs.Replace(RefKind.Site, line.InventorySiteRef_ListID, line.InventorySiteRef_FullName, $"Line {i + 1}", bill.References) is { } site)
                line.InventorySiteRef_ListID = site.ListID;
        }
        return bill;
    }

    /// <summary>Marks the lines with the 'Piece' unit set, when the company has one.</summary>
    public async Task StampPieceUomAsync(string billId)
    {
        await using var conn = new MySqlConnection(mysqlConn);
        var piece = await conn.QueryFirstOrDefaultAsync<UomRow>(
            "SELECT ListID, Name AS FullName, BaseUnitName FROM unitofmeasureset WHERE Name = 'Piece' LIMIT 1");
        if (piece is null) return;
        await conn.ExecuteAsync("""
            UPDATE txnitemlinedetail
            SET OverrideUOMSetRef_ListID = @ListID, OverrideUOMSetRef_FullName = @FullName
            WHERE IDKEY = @billId
            """, new { piece.ListID, piece.FullName, billId });
    }

    public async Task MarkSyncedAsync(string billId, string? qbTxnId)
    {
        await using var conn = new MySqlConnection(mysqlConn);
        var rows = await conn.ExecuteAsync("""
            UPDATE bill
            SET Status = 'Synced', ExternalGUID = COALESCE(@qbTxnId, ExternalGUID), TimeModified = @Now
            WHERE TxnID = @billId AND Status = 'ADD'
            """, new { billId, qbTxnId, Now = DateTime.UtcNow });
        if (rows == 0) throw new InvalidOperationException($"Bill {billId} is no longer waiting to be sent.");
    }
}
