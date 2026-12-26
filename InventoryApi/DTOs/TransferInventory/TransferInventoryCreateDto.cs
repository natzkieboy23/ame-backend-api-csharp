namespace InventoryApi.DTOs.TransferInventory;

public class TransferInventoryCreateDto
{
    /// <summary>
    /// Optional client-generated GUID. Sending the same TxnID again returns the
    /// transfer already created instead of adding a duplicate.
    /// </summary>
    public string?   TxnID                       { get; set; }
    public DateTime? TxnDate                     { get; set; }
    public string?   RefNumber                   { get; set; }
    public string?   Memo                        { get; set; }
    public string?   FromInventorySiteRef_ListID { get; set; }
    public string?   ToInventorySiteRef_ListID   { get; set; }

    public List<TransferInventoryLineCreateDto>? LineItems { get; set; }
}

public class TransferInventoryLineCreateDto
{
    public string?  ItemRef_ListID { get; set; }
    public decimal? Quantity       { get; set; }
}
