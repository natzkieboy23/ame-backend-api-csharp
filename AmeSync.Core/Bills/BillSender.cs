using AmeSync.Qb;
using Serilog;
namespace AmeSync.Bills;
public sealed record BillSendResult(string BillId, BillOutcome Outcome, string Message);

public sealed class BillSender(IBillStore store, BillJournal journal)
{
    /// <summary>Finishes bills QuickBooks accepted but the database never recorded.</summary>
    public async Task RecoverAsync()
    {
        foreach (var b in await store.GetPendingAsync())
            if (journal.Find(b.Bill.TxnID)?.QbTxnId is { } qbId)
            {
                await store.MarkSyncedAsync(b.Bill.TxnID, qbId);
                journal.Clear(b.Bill.TxnID);
                Log.Information("Bill {Id} recovered as {QbId}", b.Bill.TxnID, qbId);
            }
    }

    /// <param name="report">Called once per bill, on the worker thread.</param>
    public async Task SendAsync(IQbClient qb, IEnumerable<string> billIds, Action<BillSendResult> report, CancellationToken ct)
    {
        foreach (var id in billIds)
        {
            ct.ThrowIfCancellationRequested();   // only between bills
            if (journal.Find(id) is not null)
            {
                report(new(id, BillOutcome.Unclear, "An earlier attempt is not settled. Check QuickBooks first."));
                continue;
            }
            await store.StampPieceUomAsync(id);
            var bill = await store.ReloadAsync(id);
            if (bill is null) { report(new(id, BillOutcome.Rejected, "Skipped: it is no longer waiting to be sent.")); continue; }
            var problems = BillCheck.Run(bill).Problems;
            if (problems.Count > 0) { report(new(id, BillOutcome.Rejected, string.Join(" ", problems))); continue; }

            var xml = BillXml.Build(bill, qb.QbXmlVersion);
            journal.Attempt(id);
            BillAnswer answer;
            var lost = false;
            try { answer = BillResponse.Parse(qb.Send(xml)); }
            catch (QbException ex)
            {
                answer = new(ex.Refused ? BillOutcome.Rejected : BillOutcome.Unclear, null, ex.Message);
                lost = ex.SessionLost;
            }

            if (answer.Outcome == BillOutcome.Rejected) journal.Clear(id);
            if (answer.Outcome == BillOutcome.Accepted)
            {
                // If this write fails, the attempt stays in the journal: unclear at worst, never resent.
                try { journal.Accepted(id, answer.QbTxnId!); }
                catch (Exception ex) { Log.Error(ex, "Bill {Id}: could not record {QbId} in the journal", id, answer.QbTxnId); }
                try { await store.MarkSyncedAsync(id, answer.QbTxnId); journal.Clear(id); }
                catch (Exception ex)
                {
                    Log.Error(ex, "Bill {Id} is in QuickBooks as {QbId} but the database update failed", id, answer.QbTxnId);
                    answer = answer with { Message = "Sent. The database update failed and will be finished automatically." };
                }
            }
            Log.Information("Bill {Id}: {Outcome} {Message}", id, answer.Outcome, answer.Message);
            report(new(id, answer.Outcome, answer.Message));
            if (lost) return;
        }
    }

    /// <summary>The operator looked in QuickBooks and settled an unclear bill.</summary>
    public async Task ResolveAsync(string billId, bool isInQuickBooks)
    {
        if (isInQuickBooks) await store.MarkSyncedAsync(billId, null);
        journal.Clear(billId);
        Log.Warning("Bill {Id} settled by the operator: in QuickBooks = {Yes}", billId, isInQuickBooks);
    }
}
