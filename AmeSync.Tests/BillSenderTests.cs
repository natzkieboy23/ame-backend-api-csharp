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
