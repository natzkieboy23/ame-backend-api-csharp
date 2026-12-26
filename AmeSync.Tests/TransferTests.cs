using System.Xml.Linq;
using AmeSync.Bills;
using AmeSync.Qb;
using AmeSync.Transfers;
namespace AmeSync.Tests;

public sealed class TransferTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"amesync-{Guid.NewGuid():N}.json");
    public void Dispose() => File.Delete(_file);

    private static PendingTransfer Transfer(string id = "T1", string? reference = "TR-1", string? memo = "Restock", string? to = "S2",
        decimal? quantity = 2.5m, decimal? onHand = null) =>
        new(new TransferSummary { TxnID = id, TxnDate = new(2026, 12, 26), RefNumber = reference, Memo = memo, FromSite_ListID = "S1", ToSite_ListID = to },
            [new TransferLine { ItemRef_ListID = "I1", Quantity = quantity, OnHand = onHand }]);

    private sealed class FakeStore(params PendingTransfer[] transfers) : ITransferStore
    {
        public bool FailMark;
        public Dictionary<string, string?> Synced { get; } = [];
        public Task<IReadOnlyList<PendingTransfer>> GetPendingAsync() =>
            Task.FromResult<IReadOnlyList<PendingTransfer>>(transfers.Where(t => !Synced.ContainsKey(t.Transfer.TxnID)).ToList());
        public async Task<PendingTransfer?> ReloadAsync(string id) => (await GetPendingAsync()).FirstOrDefault(t => t.Transfer.TxnID == id);
        public Task MarkSyncedAsync(string id, string? qb)
        {
            if (FailMark) throw new InvalidOperationException("db down");
            Synced[id] = qb; return Task.CompletedTask;
        }
    }

    private const string Ok = "<QBXML><TransferInventoryAddRs statusCode=\"0\"><TransferInventoryRet><TxnID>QB-1</TxnID></TransferInventoryRet></TransferInventoryAddRs></QBXML>";
    private const string Bad = "<QBXML><TransferInventoryAddRs statusCode=\"3140\" statusSeverity=\"Error\"/></QBXML>";

    private BillJournal Journal() => new(_file, "amedb");
    private async Task<List<BillSendResult>> Send(ITransferStore store, IQbClient qb, params string[] ids)
    {
        var results = new List<BillSendResult>();
        await new TransferSender(store, Journal()).SendAsync(qb, ids, results.Add, default);
        return results;
    }

    [Fact] public void Request_matches_the_order_of_intuits_library()
    {
        var add = XDocument.Parse(TransferXml.Build(Transfer(), "10.0")).Descendants("TransferInventoryAdd").Single();
        Assert.Equal(["TxnDate", "RefNumber", "FromInventorySiteRef", "ToInventorySiteRef", "Memo", "TransferInventoryLineAdd"], add.Elements().Select(e => e.Name.LocalName));
        Assert.Equal(["ItemRef", "QuantityToTransfer"], add.Element("TransferInventoryLineAdd")!.Elements().Select(e => e.Name.LocalName));
        Assert.Equal(("2026-12-26", "2.5", "S1"), (add.Element("TxnDate")!.Value, add.Descendants("QuantityToTransfer").Single().Value, add.Element("FromInventorySiteRef")!.Element("ListID")!.Value));
    }

    [Theory]
    [InlineData("12345678901", "note", "12345678901", "note")]
    [InlineData("123456789012", "note", null, "Ref 123456789012. note")]
    [InlineData("123456789012", null, null, "Ref 123456789012")]
    public void Long_reference_moves_to_the_memo(string reference, string? memo, string? sentRef, string sentMemo)
    {
        var add = XDocument.Parse(TransferXml.Build(Transfer(reference: reference, memo: memo), "10.0")).Descendants("TransferInventoryAdd").Single();
        Assert.Equal((sentRef, sentMemo), (add.Element("RefNumber")?.Value, add.Element("Memo")?.Value));
    }

    [Fact] public void Good_transfer_has_no_problems()
    {
        var c = TransferCheck.Run(Transfer(onHand: 5));
        Assert.Empty(c.Problems); Assert.Empty(c.Warnings);
    }
    [Fact] public void Missing_site_blocks() => Assert.Single(TransferCheck.Run(Transfer(to: null)).Problems);
    [Fact] public void Same_site_blocks() => Assert.Single(TransferCheck.Run(Transfer(to: "s1")).Problems);
    [Fact] public void Missing_items_block() => Assert.Single(TransferCheck.Run(Transfer() with { Lines = [] }).Problems);
    [Theory, InlineData(0), InlineData(-1)] public void Quantity_must_be_positive(int q) => Assert.Single(TransferCheck.Run(Transfer(quantity: q)).Problems);
    [Fact] public void Low_stock_only_warns()
    {
        var c = TransferCheck.Run(Transfer(onHand: 1));
        Assert.Empty(c.Problems); Assert.Single(c.Warnings);
    }

    [Fact] public async Task Accepted_transfer_is_marked_and_journal_cleared()
    {
        var store = new FakeStore(Transfer());
        await Send(store, new FakeQb(_ => { Assert.NotNull(Journal().Find("T1")); return Ok; }), "T1");
        Assert.Equal("QB-1", store.Synced["T1"]);
        Assert.Null(Journal().Find("T1"));
    }

    [Fact] public async Task Rejected_transfer_can_be_sent_again()
    {
        Assert.Equal(BillOutcome.Rejected, Assert.Single(await Send(new FakeStore(Transfer()), new FakeQb(_ => Bad), "T1")).Outcome);
        Assert.Null(Journal().Find("T1"));
    }

    [Fact] public async Task Timeout_is_unclear_and_never_resent()
    {
        var store = new FakeStore(Transfer("T1"), Transfer("T2"));
        var first = await Send(store, new FakeQb(_ => throw new QbException("timeout", sessionLost: true)), "T1", "T2");
        Assert.Equal(BillOutcome.Unclear, Assert.Single(first).Outcome);
        var again = new FakeQb(_ => Ok);
        await Send(store, again, "T1");
        Assert.Empty(again.Sent);
    }

    [Fact] public async Task Failed_db_update_is_finished_later_without_resending()
    {
        var store = new FakeStore(Transfer()) { FailMark = true };
        await Send(store, new FakeQb(_ => Ok), "T1");
        store.FailMark = false;
        await new TransferSender(store, Journal()).RecoverAsync();
        Assert.Equal("QB-1", store.Synced["T1"]);
    }

    [Fact] public async Task Broken_transfer_never_reaches_quickbooks()
    {
        var qb = new FakeQb(_ => Ok);
        await Send(new FakeStore(Transfer(to: null)), qb, "T1");
        Assert.Empty(qb.Sent);
    }
}
