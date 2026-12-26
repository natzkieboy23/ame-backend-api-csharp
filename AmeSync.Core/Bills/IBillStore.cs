namespace AmeSync.Bills;
public interface IBillStore
{
    Task<IReadOnlyList<PendingBill>> GetPendingAsync();
    /// <summary>The bill as it is now, or null when it is no longer waiting to be sent.</summary>
    Task<PendingBill?> ReloadAsync(string billId);
    Task StampPieceUomAsync(string billId);
    Task MarkSyncedAsync(string billId, string? qbTxnId);
}
