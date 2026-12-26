using AmeSync.Bills;
using AmeSync.Qb;
using Serilog;
namespace AmeSync.Sending;

/// <summary>What to send, or why it cannot be sent.</summary>
public sealed record SendRequest(string? Xml, string Refusal = "");

/// <summary>
/// Sends records to QuickBooks one by one and never sends one twice: every attempt is on disk before the
/// request, and an attempt without a clear answer blocks resending until the operator settles it.
/// </summary>
public abstract class JournalledSender(BillJournal journal)
{
    /// <summary>"Bill" or "Transfer", for the log.</summary>
    protected abstract string Kind { get; }
    protected abstract Task<IEnumerable<string>> PendingIdsAsync();
    /// <summary>Reads the record again and builds its request.</summary>
    protected abstract Task<SendRequest> PrepareAsync(string id, string qbXmlVersion);
    protected abstract BillAnswer Parse(string xml);
    protected abstract Task MarkSyncedAsync(string id, string? qbTxnId);

    /// <summary>Finishes records QuickBooks accepted but the database never recorded.</summary>
    public async Task RecoverAsync()
    {
        foreach (var id in await PendingIdsAsync())
            if (journal.Find(id)?.QbTxnId is { } qbId)
            {
                await MarkSyncedAsync(id, qbId);
                journal.Clear(id);
                Log.Information("{Kind} {Id} recovered as {QbId}", Kind, id, qbId);
            }
    }

    /// <param name="report">Called once per record, on the worker thread.</param>
    public async Task SendAsync(IQbClient qb, IEnumerable<string> ids, Action<BillSendResult> report, CancellationToken ct)
    {
        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();   // only between records
            if (journal.Find(id) is not null)
            {
                report(new(id, BillOutcome.Unclear, "An earlier attempt is not settled. Check QuickBooks first."));
                continue;
            }
            var request = await PrepareAsync(id, qb.QbXmlVersion);
            if (request.Xml is null)
            {
                Log.Warning("{Kind} {Id} not sent: {Reason}", Kind, id, request.Refusal);
                report(new(id, BillOutcome.Rejected, request.Refusal));
                continue;
            }

            journal.Attempt(id);
            BillAnswer answer;
            var lost = false;
            try { answer = Parse(qb.Send(request.Xml)); }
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
                catch (Exception ex) { Log.Error(ex, "{Kind} {Id}: could not record {QbId} in the journal", Kind, id, answer.QbTxnId); }
                try { await MarkSyncedAsync(id, answer.QbTxnId); journal.Clear(id); }
                catch (Exception ex)
                {
                    Log.Error(ex, "{Kind} {Id} is in QuickBooks as {QbId} but the database update failed", Kind, id, answer.QbTxnId);
                    answer = answer with { Message = "Sent. The database update failed and will be finished automatically." };
                }
            }
            Log.Write(answer.Outcome == BillOutcome.Accepted ? Serilog.Events.LogEventLevel.Information : Serilog.Events.LogEventLevel.Warning,
                "{Kind} {Id}: {Outcome} {Message}", Kind, id, answer.Outcome, answer.Message);
            report(new(id, answer.Outcome, answer.Message));
            if (lost) return;
        }
    }

    /// <summary>The operator looked in QuickBooks and settled an unclear record.</summary>
    public async Task ResolveAsync(string id, bool isInQuickBooks)
    {
        if (isInQuickBooks) await MarkSyncedAsync(id, null);
        journal.Clear(id);
        Log.Warning("{Kind} {Id} settled by the operator: in QuickBooks = {Yes}", Kind, id, isInQuickBooks);
    }
}
