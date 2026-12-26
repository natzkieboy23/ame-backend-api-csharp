using AmeSync.Qb;
using AmeSync.Sending;

namespace AmeSync.Bills;

public sealed record PendingBill(BillSummary Bill, IReadOnlyList<LineRow> Lines)
{
    public ReferenceNotes References { get; init; } = new();
    public decimal Total => Lines.Sum(l => l.LineTotal ?? 0);
}

public sealed class BillSummary
{
    public string    TxnID               { get; set; } = string.Empty;
    public string?   VendorRef_ListID    { get; set; }
    public string?   VendorRef_FullName  { get; set; }
    public string?   APAccountRef_ListID { get; set; }
    public string?   TermsRef_ListID     { get; set; }
    public DateTime? TxnDate             { get; set; }
    public DateTime? DueDate             { get; set; }
    public string?   RefNumber           { get; set; }
    public string?   Memo                { get; set; }
    public string?   Status              { get; set; }
    public int       LineCount           { get; set; }
}

public sealed class UomRow
{
    public string ListID       { get; set; } = string.Empty;
    public string FullName     { get; set; } = string.Empty;
    public string BaseUnitName { get; set; } = string.Empty;
}

public sealed class LineRow
{
    public string    TxnLineID                 { get; set; } = string.Empty;
    public string    IDKEY                     { get; set; } = string.Empty;
    public int?      SeqNum                    { get; set; }
    public string?   ItemRef_ListID            { get; set; }
    public string?   ItemRef_FullName          { get; set; }
    public string?   Description               { get; set; }
    public decimal?  Quantity                  { get; set; }
    public string?   UnitOfMeasure             { get; set; }
    public string?   Cost                      { get; set; }
    public decimal?  CostValue                 => QbXml.ParseDec(Cost);
    /// <summary>What QuickBooks will calculate: the stored Amount is not sent.</summary>
    public decimal?  LineTotal                 => Quantity * CostValue;
    public decimal?  Amount                    { get; set; }
    public string?   InventorySiteRef_ListID   { get; set; }
    public string?   InventorySiteRef_FullName { get; set; }
    public bool      HasSite                   => !string.IsNullOrWhiteSpace(InventorySiteRef_ListID) || !string.IsNullOrWhiteSpace(InventorySiteRef_FullName);
    public string?   SerialNumber              { get; set; }
    public string?   LotNumber                 { get; set; }
    public string?   ClassRef_ListID           { get; set; }
    public string?   ClassRef_FullName         { get; set; }
}
