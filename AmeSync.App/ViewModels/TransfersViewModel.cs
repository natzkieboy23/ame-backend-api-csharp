using AmeSync.Bills;
using AmeSync.Config;
using AmeSync.Sending;
using AmeSync.Transfers;

namespace AmeSync.App.ViewModels;

public sealed class TransferRowViewModel(PendingTransfer transfer) : OutboxRowViewModel("transfer", TransferCheck.Run(transfer))
{
    public PendingTransfer Transfer => transfer;
    public override string Id => transfer.Transfer.TxnID;
    public string Route => $"{transfer.Transfer.FromSite_FullName ?? "(no site)"} \u2192 {transfer.Transfer.ToSite_FullName ?? "(no site)"}";
    public string Reference => string.IsNullOrWhiteSpace(transfer.Transfer.RefNumber) ? "No reference" : transfer.Transfer.RefNumber;
    public string Date => transfer.Transfer.TxnDate?.ToString("MMM d, yyyy") ?? "No date";
    public decimal Units => transfer.Units;
    public override string Description => $"{Route}, {Reference}, {Units:0.######} units";
    public override bool Matches(string search) => string.IsNullOrWhiteSpace(search) || Contains(Route, search) || Contains(Reference, search);
}

public sealed class TransfersViewModel(AppHost host) : OutboxViewModel(host, "transfer")
{
    protected override string JournalFile => AppPaths.TransferJournalFile;
    protected override BillJournal Journal() => Host.TransferJournal();
    protected override JournalledSender Sender(SyncConfig config, BillJournal journal) => new TransferSender(new TransferStore(config.ConnectionString), journal);
    protected override async Task<IReadOnlyList<OutboxRowViewModel>> LoadRowsAsync(SyncConfig config) =>
        (await new TransferStore(config.ConnectionString).GetPendingAsync()).Select(t => new TransferRowViewModel(t)).ToList();
    protected override string Sum(IReadOnlyList<OutboxRowViewModel> rows) => $"{rows.Cast<TransferRowViewModel>().Sum(r => r.Units):0.######} units";
}
