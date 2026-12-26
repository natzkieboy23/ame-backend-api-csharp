using AmeSync.Pulls;
using AmeSync.Qb;
using AmeSync.Runs;
namespace AmeSync.Tests;

public class SyncRunnerTests
{
    private sealed class Pull(Func<SyncResult> run) : IListPull
    { public Task<SyncResult> RunAsync(IProgress<PullProgress> p) => Task.FromResult(run()); }

    private static PullInfo Info(string key, Func<SyncResult> run) => new(key, key, key, (_, _) => new Pull(run));

    private static async Task<List<PullUpdate>> Run(params PullInfo[] pulls)
    {
        var updates = new List<PullUpdate>();
        await SyncRunner.RunAsync(new FakeQb(_ => ""), "", pulls, updates.Add, default);
        return updates.Where(u => u.State is PullState.Done or PullState.Failed).ToList();
    }

    [Fact] public async Task One_failed_list_does_not_stop_the_next()
    {
        var u = await Run(Info("a", () => throw new QbException("no access", refused: true)), Info("b", () => new(1, 1)));
        Assert.Equal(new[] { PullState.Failed, PullState.Done }, u.Select(x => x.State).ToArray());
    }

    [Fact] public async Task Lost_session_fails_the_rest()
    {
        var ran = false;
        var u = await Run(Info("a", () => throw new QbException("gone", sessionLost: true)), Info("b", () => { ran = true; return new(); }));
        Assert.False(ran);
        Assert.Equal(new[] { PullState.Failed, PullState.Failed }, u.Select(x => x.State).ToArray());
    }
}
