using System.Globalization;
using AmeSync.Sending;
namespace AmeSync.Bills;
public sealed record BillSendResult(string BillId, BillOutcome Outcome, string Message);

public sealed class BillSender(IBillStore store, BillJournal journal) : JournalledSender(journal)
{
    protected override string Kind => "Bill";
    protected override async Task<IEnumerable<string>> PendingIdsAsync() => (await store.GetPendingAsync()).Select(b => b.Bill.TxnID);
    protected override BillAnswer Parse(string xml) => BillResponse.Parse(xml);
    protected override Task MarkSyncedAsync(string id, string? qbTxnId) => store.MarkSyncedAsync(id, qbTxnId);

    protected override async Task<SendRequest> PrepareAsync(string id, string qbXmlVersion)
    {
        await store.StampPieceUomAsync(id);
        var bill = await store.ReloadAsync(id);
        if (bill is null) return new(null, "Skipped: it is no longer waiting to be sent.");
        var problems = BillCheck.Run(bill).Problems;
        if (bill.Lines.Any(l => l.HasSite) && decimal.Parse(qbXmlVersion, CultureInfo.InvariantCulture) < 10m)
            return new(null, "This QuickBooks version cannot receive inventory sites: qbXML 10.0 or later is needed.");
        return problems.Count > 0 ? new(null, string.Join(" ", problems)) : new(BillXml.Build(bill, qbXmlVersion));
    }
}
