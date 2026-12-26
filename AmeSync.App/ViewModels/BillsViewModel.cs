using AmeSync.Bills;
using AmeSync.Config;
using AmeSync.Sending;

namespace AmeSync.App.ViewModels;

public sealed class BillRowViewModel(PendingBill bill) : OutboxRowViewModel("bill", BillCheck.Run(bill))
{
    public PendingBill Bill => bill;
    public override string Id => bill.Bill.TxnID;
    public string Vendor => bill.Bill.VendorRef_FullName ?? "(no vendor)";
    public string Reference => string.IsNullOrWhiteSpace(bill.Bill.RefNumber) ? "No reference" : bill.Bill.RefNumber;
    public string Date => bill.Bill.TxnDate?.ToString("MMM d, yyyy") ?? "No date";
    public decimal Total => bill.Total;
    public string Site { get; } = bill.Lines.Select(l => l.HasSite ? l.InventorySiteRef_FullName ?? "Unnamed site" : "No site").Distinct().ToList() switch
    {
        [] => "No site",
        [var one] => one,
        var many => $"{many.Count} sites",
    };
    public override string Description => $"{Vendor}, {Reference}, {Total:N2}";
    public override bool Matches(string search) => string.IsNullOrWhiteSpace(search) || Contains(Vendor, search) || Contains(Reference, search);
}

public sealed class BillsViewModel(AppHost host) : OutboxViewModel(host, "bill")
{
    protected override string JournalFile => AppPaths.JournalFile;
    protected override BillJournal Journal() => Host.Journal();
    protected override JournalledSender Sender(SyncConfig config, BillJournal journal) => new BillSender(new BillStore(config.ConnectionString), journal);
    protected override async Task<IReadOnlyList<OutboxRowViewModel>> LoadRowsAsync(SyncConfig config) =>
        (await new BillStore(config.ConnectionString).GetPendingAsync()).Select(b => new BillRowViewModel(b)).ToList();
    protected override string Sum(IReadOnlyList<OutboxRowViewModel> rows) => $"total {rows.Cast<BillRowViewModel>().Sum(r => r.Total):N2}";
}
