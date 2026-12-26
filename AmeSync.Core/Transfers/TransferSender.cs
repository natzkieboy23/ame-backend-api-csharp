using System.Globalization;
using AmeSync.Bills;
using AmeSync.Sending;
namespace AmeSync.Transfers;

public sealed class TransferSender(ITransferStore store, BillJournal journal) : JournalledSender(journal)
{
    protected override string Kind => "Transfer";
    protected override async Task<IEnumerable<string>> PendingIdsAsync() => (await store.GetPendingAsync()).Select(t => t.Transfer.TxnID);
    protected override BillAnswer Parse(string xml) => BillResponse.Parse(xml, "TransferInventoryAddRs", "TransferInventoryRet", "transfer");
    protected override Task MarkSyncedAsync(string id, string? qbTxnId) => store.MarkSyncedAsync(id, qbTxnId);

    protected override async Task<SendRequest> PrepareAsync(string id, string qbXmlVersion)
    {
        if (decimal.Parse(qbXmlVersion, CultureInfo.InvariantCulture) < 10m)
            return new(null, "This QuickBooks version cannot receive transfers: qbXML 10.0 or later is needed.");
        var transfer = await store.ReloadAsync(id);
        if (transfer is null) return new(null, "Skipped: it is no longer waiting to be sent.");
        var problems = TransferCheck.Run(transfer).Problems;
        return problems.Count > 0 ? new(null, string.Join(" ", problems)) : new(TransferXml.Build(transfer, qbXmlVersion));
    }
}
