using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace InventoryApi.Models;

/// <summary>
/// One item on a stock transfer. The MySQL table has no primary key, so TxnLineID must
/// always be set when a line is created.
/// </summary>
[Table("transferinventorylinedetail")]
public class TransferInventoryLineDetail
{
    [Key]
    [Column("TxnLineID")]
    [MaxLength(36)]
    public string TxnLineID { get; set; } = string.Empty;

    /// <summary>TxnID of the transfer this line belongs to.</summary>
    [Column("IDKEY")]
    [MaxLength(255)]
    public string IDKEY { get; set; } = string.Empty;

    [Column("SeqNum")] public int? SeqNum { get; set; }

    [Column("ItemRef_ListID")]   [MaxLength(36)]  public string? ItemRef_ListID   { get; set; }
    [Column("ItemRef_FullName")] [MaxLength(159)] public string? ItemRef_FullName { get; set; }

    [Column("QuantityTransferred")] public decimal? QuantityTransferred { get; set; }
}
