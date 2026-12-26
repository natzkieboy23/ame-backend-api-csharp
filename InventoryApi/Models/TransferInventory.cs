using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace InventoryApi.Models;

/// <summary>Header of a stock transfer between two inventory sites.</summary>
[Table("transferinventory")]
public class TransferInventory
{
    [Key]
    [Column("TxnID")]
    [MaxLength(36)]
    public string TxnID { get; set; } = string.Empty;

    [Column("TimeCreated")]  public DateTime? TimeCreated  { get; set; }
    [Column("TimeModified")] public DateTime? TimeModified { get; set; }
    [Column("EditSequence")] [MaxLength(16)] public string? EditSequence { get; set; }
    [Column("TxnDate")]      public DateTime? TxnDate { get; set; }
    [Column("RefNumber")]    [MaxLength(25)] public string? RefNumber { get; set; }

    [Column("FromInventorySiteRef_ListID")]   [MaxLength(36)] public string? FromInventorySiteRef_ListID   { get; set; }
    [Column("FromInventorySiteRef_FullName")] [MaxLength(31)] public string? FromInventorySiteRef_FullName { get; set; }
    [Column("ToInventorySiteRef_ListID")]     [MaxLength(36)] public string? ToInventorySiteRef_ListID     { get; set; }
    [Column("ToInventorySiteRef_FullName")]   [MaxLength(31)] public string? ToInventorySiteRef_FullName   { get; set; }

    [Column("Memo")]         [MaxLength(1000)] public string? Memo         { get; set; }
    [Column("Status")]       [MaxLength(10)]   public string? Status       { get; set; }

    // Reserved for the QuickBooks TxnID once the transfer has been sent.
    [Column("ExternalGUID")] [MaxLength(40)]   public string? ExternalGUID { get; set; }

    public ICollection<TransferInventoryLineDetail> LineItems { get; set; } = new List<TransferInventoryLineDetail>();
}
