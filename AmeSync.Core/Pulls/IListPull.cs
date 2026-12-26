namespace AmeSync.Pulls;
/// <summary>Total is 0 while QuickBooks is still answering (show an indeterminate bar).</summary>
public sealed record PullProgress(string Text, int Done, int Total);
public interface IListPull
{
    Task<SyncResult> RunAsync(IProgress<PullProgress> progress);
}
