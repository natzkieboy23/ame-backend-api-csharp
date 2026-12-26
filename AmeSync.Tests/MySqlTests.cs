using System.Runtime.CompilerServices;
using AmeSync.Bills;
using AmeSync.Pulls;
using AmeSync.Transfers;
using Dapper;
using MySqlConnector;

namespace AmeSync.Tests;

/// <summary>Creates its own database and drops only that one.</summary>
public sealed class MySqlTests : IAsyncLifetime
{
    private readonly string _db = $"amesync_test_{Guid.NewGuid():N}";
    private string _conn = "";

    private static string Schema(string name, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "..", "schema", name + ".schema.sql"));

    public async Task InitializeAsync()
    {
        if (MySqlFactAttribute.ServerConnectionString is not { Length: > 0 } server) return;
        await using (var c = new MySqlConnection(server)) await c.ExecuteAsync($"CREATE DATABASE {_db}");
        _conn = new MySqlConnectionStringBuilder(server) { Database = _db, UseAffectedRows = true }.ConnectionString;
        await using var conn = new MySqlConnection(_conn);
        foreach (var s in new[] { "vendor", "bill", "txnitemline", "iteminventory", "itemsites", "transferinventory", "transferinventorylinedetail" }) await conn.ExecuteAsync(Schema(s));
        await conn.ExecuteAsync("CREATE TABLE unitofmeasureset (ListID varchar(36) PRIMARY KEY, Name varchar(100), BaseUnitName varchar(100))");
    }

    public async Task DisposeAsync()
    {
        if (_conn.Length == 0) return;
        await using var c = new MySqlConnection(MySqlFactAttribute.ServerConnectionString);
        await c.ExecuteAsync($"DROP DATABASE {_db}");
    }

    private Task<SyncResult> Pull(params (string Id, string Name)[] vendors)
    {
        var rows = string.Concat(vendors.Select(v => $"<VendorRet><ListID>{v.Id}</ListID><Name>{v.Name}</Name></VendorRet>"));
        return new VendorSync(_conn, new FakeQb(_ => $"<QBXML><VendorQueryRs statusCode=\"0\">{rows}</VendorQueryRs></QBXML>"))
            .RunAsync(new Progress<PullProgress>());
    }

    [MySqlFact] public async Task Vendor_pull_counts_new_same_and_changed()
    {
        Assert.Equal(1, (await Pull(("V1", "One"))).Inserted);
        Assert.Equal(1, (await Pull(("V1", "One"))).Unchanged);
        Assert.Equal(1, (await Pull(("V1", "Uno"))).Updated);
    }

    [MySqlFact] public async Task Failed_pull_leaves_the_table_as_it_was()
    {
        await Assert.ThrowsAsync<MySqlException>(() => Pull(("V1", "Good"), ("V2", new string('x', 300))));
        await using var c = new MySqlConnection(_conn);
        Assert.Equal(0, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM vendor"));
    }

    [MySqlFact] public async Task Bill_store_loads_stamps_and_marks_once()
    {
        await using var c = new MySqlConnection(_conn);
        await c.ExecuteAsync("""
            INSERT INTO unitofmeasureset VALUES ('U1','Piece','pc');
            INSERT INTO iteminventory (ListID, UnitOfMeasureSetRef_ListID) VALUES ('I1','U1');
            INSERT INTO bill (TxnID, VendorRef_ListID, Status) VALUES ('B1','V1','ADD'),('B2','V1','Synced');
            INSERT INTO txnitemlinedetail (TxnLineID, IDKEY, SeqNum, ItemRef_ListID, Quantity, Cost)
            VALUES ('L2','B1',2,'I1',1,'5'),('L1','B1',1,'I1',2,'10.5');
            """);
        var store = new BillStore(_conn);
        var bill = Assert.Single(await store.GetPendingAsync());
        Assert.Equal(["L1", "L2"], bill.Lines.Select(l => l.TxnLineID));
        Assert.Equal((26m, "pc"), (bill.Total, bill.Lines[0].UnitOfMeasure));
        await store.StampPieceUomAsync("B1");
        Assert.Equal(2, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM txnitemlinedetail WHERE OverrideUOMSetRef_ListID = 'U1'"));
        await store.MarkSyncedAsync("B1", "QB-9");
        Assert.Equal("QB-9", await c.ExecuteScalarAsync<string>("SELECT ExternalGUID FROM bill WHERE TxnID = 'B1'"));
        Assert.Null(await store.ReloadAsync("B1"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.MarkSyncedAsync("B1", "QB-10"));
    }


    [MySqlFact] public async Task Transfer_store_loads_stock_and_marks_once()
    {
        await using var c = new MySqlConnection(_conn);
        await c.ExecuteAsync("""
            INSERT INTO itemsites (ListID, ItemInventoryRef_ListID, InventorySiteRef_ListID, QuantityOnHand) VALUES ('IS1','I1','S1',7),('IS2','I1','S2',99);
            INSERT INTO transferinventory (TxnID, FromInventorySiteRef_ListID, ToInventorySiteRef_ListID, Status) VALUES ('T1','S1','S2','ADD'),('T2','S1','S2','Synced');
            INSERT INTO transferinventorylinedetail (TxnLineID, IDKEY, SeqNum, ItemRef_ListID, QuantityTransferred) VALUES ('L2','T1',2,'I2',1),('L1','T1',1,'I1',2.5);
            """);
        var store = new TransferStore(_conn);
        var transfer = Assert.Single(await store.GetPendingAsync());
        Assert.Equal([("I1", 2.5m, 7m), ("I2", 1m, null)], transfer.Lines.Select(l => (l.ItemRef_ListID!, l.Quantity!.Value, l.OnHand)));
        await store.MarkSyncedAsync("T1", "QB-9");
        Assert.Equal("Synced QB-9", await c.ExecuteScalarAsync<string>("SELECT CONCAT(Status, ' ', ExternalGUID) FROM transferinventory WHERE TxnID = 'T1'"));
        Assert.Null(await store.ReloadAsync("T1"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.MarkSyncedAsync("T1", "QB-10"));
    }
}
