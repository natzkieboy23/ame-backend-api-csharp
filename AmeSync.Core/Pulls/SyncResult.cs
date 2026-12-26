namespace AmeSync.Pulls;
public sealed record SyncResult(int Total = 0, int Inserted = 0, int Updated = 0)
{
    public int Unchanged => Total - Inserted - Updated;
    public SyncResult Count(int affected) => affected switch
    {
        1 => this with { Total = Total + 1, Inserted = Inserted + 1 },
        2 => this with { Total = Total + 1, Updated = Updated + 1 },
        _ => this with { Total = Total + 1 },
    };
    public override string ToString() => $"{Total:N0} rows: {Inserted:N0} new, {Updated:N0} changed, {Unchanged:N0} same";
}
