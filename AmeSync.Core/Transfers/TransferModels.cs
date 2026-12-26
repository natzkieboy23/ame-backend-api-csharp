using AmeSync.Sending;
namespace AmeSync.Transfers;

public sealed record PendingTransfer(TransferSummary Transfer, IReadOnlyList<TransferLine> Lines)
{
    public ReferenceNotes References { get; init; } = new();
    public decimal Units => Lines.Sum(l => l.Quantity ?? 0);
}

public sealed class TransferSummary
{
    public string    TxnID             { get; set; } = string.Empty;
    public DateTime? TxnDate           { get; set; }
    public string?   RefNumber         { get; set; }
    public string?   Memo              { get; set; }
    public string?   FromSite_ListID   { get; set; }
    public string?   FromSite_FullName { get; set; }
    public string?   ToSite_ListID     { get; set; }
    public string?   ToSite_FullName   { get; set; }
}

public sealed class TransferLine
{
    public string   IDKEY            { get; set; } = string.Empty;
    public string?  ItemRef_ListID   { get; set; }
    public string?  ItemRef_FullName { get; set; }
    /// <summary>In the item's base unit: the QuickBooks request has no unit.</summary>
    public decimal? Quantity         { get; set; }
    /// <summary>Stock at the From site at the last Item sites sync; null when not known.</summary>
    public decimal? OnHand           { get; set; }
}
