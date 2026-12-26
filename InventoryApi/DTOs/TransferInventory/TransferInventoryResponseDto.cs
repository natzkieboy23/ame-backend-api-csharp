namespace InventoryApi.DTOs.TransferInventory;

public class TransferInventoryResponseDto
{
    public string    TxnID                         { get; set; } = string.Empty;
    public DateTime? TimeCreated                   { get; set; }
    public DateTime? TimeModified                  { get; set; }
    public string?   EditSequence                  { get; set; }
    public DateTime? TxnDate                       { get; set; }
    public string?   RefNumber                     { get; set; }
    public string?   Memo                          { get; set; }
    public string?   FromInventorySiteRef_ListID   { get; set; }
    public string?   FromInventorySiteRef_FullName { get; set; }
    public string?   ToInventorySiteRef_ListID     { get; set; }
    public string?   ToInventorySiteRef_FullName   { get; set; }
    public string?   Status                        { get; set; }
    public string?   ExternalGUID                  { get; set; }

    public List<TransferInventoryLineResponseDto> LineItems { get; set; } = new();
}

public class TransferInventoryLineResponseDto
{
    public string   TxnLineID        { get; set; } = string.Empty;
    public int?     SeqNum           { get; set; }
    public string?  ItemRef_ListID   { get; set; }
    public string?  ItemRef_FullName { get; set; }
    public decimal? Quantity         { get; set; }
}
