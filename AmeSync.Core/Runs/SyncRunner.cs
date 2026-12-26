using System.Diagnostics;
using AmeSync.Pulls;
using AmeSync.Qb;
using Serilog;
namespace AmeSync.Runs;
public enum PullState { Running, Done, Failed }
public sealed record PullUpdate(string Key, PullState State, string Text, int Done = 0, int Total = 0, double Seconds = 0);

public static class SyncRunner
{
    private sealed class Direct(Action<PullProgress> report) : IProgress<PullProgress>
    { public void Report(PullProgress value) => report(value); }

    /// <param name="report">Called on the worker thread, in order.</param>
    public static async Task RunAsync(IQbClient qb, string mysqlConn, IEnumerable<PullInfo> pulls, Action<PullUpdate> report, CancellationToken ct)
    {
        string? lost = null;
        foreach (var pull in pulls)
        {
            ct.ThrowIfCancellationRequested();   // only between lists
            if (lost is not null) { report(new(pull.Key, PullState.Failed, $"Not run: {lost}")); continue; }
            var clock = Stopwatch.StartNew();
            report(new(pull.Key, PullState.Running, "Starting"));
            try
            {
                var result = await pull.Create(mysqlConn, qb).RunAsync(
                    new Direct(p => report(new(pull.Key, PullState.Running, p.Text, p.Done, p.Total))));
                Log.Information("{List}: {Result} in {Seconds:F1}s", pull.Label, result.ToString(), clock.Elapsed.TotalSeconds);
                report(new(pull.Key, PullState.Done, result.ToString(), result.Total, result.Total, clock.Elapsed.TotalSeconds));
            }
            catch (Exception ex)
            {
                if (ex is QbException { SessionLost: true }) lost = ex.Message;
                Log.Error(ex, "{List} failed", pull.Label);
                report(new(pull.Key, PullState.Failed, ex.Message, Seconds: clock.Elapsed.TotalSeconds));
            }
        }
    }
}
