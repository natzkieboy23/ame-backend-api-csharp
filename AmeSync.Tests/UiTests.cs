using AmeSync.Runs;
using AmeSync.Ui;

namespace AmeSync.Tests;

public class UiTests
{
    [Fact] public void Log_keeps_every_level_and_joins_stack_traces()
    {
        var e = LogReader.Parse([
            "   at stray.Frame()",
            "2026-12-26 08:00:00.000 +08:00 [INF] started",
            "2026-12-26 08:00:01.000 +08:00 [ERR] Items failed",
            "System.Exception: boom",
            "2026-12-26 08:00:02.000 +08:00 [WRN] careful"]).ToList();
        Assert.Equal([LogLevelKind.Info, LogLevelKind.Error, LogLevelKind.Warning], e.Select(x => x.Level));
        Assert.Contains("boom", e[1].Text);
        Assert.True(e[1].Matches("ITEMS", LogLevelKind.Warning));
        Assert.False(e[0].Matches("", LogLevelKind.Warning));
    }

    [Fact] public void History_is_trimmed_newest_first_and_survives_damage()
    {
        var file = Path.Combine(Path.GetTempPath(), $"hist-{Guid.NewGuid():N}.json");
        try
        {
            var h = new RunHistory(file);
            for (var i = 0; i < 205; i++) h.Add(new("a", "A", DateTime.Now, true, $"{i}", 1));
            var again = new RunHistory(file);
            Assert.Equal(200, again.Items.Count);
            Assert.Equal("204", again.Last("a")!.Text);
            File.WriteAllText(file, "{broken");
            Assert.Empty(new RunHistory(file).Items);
        }
        finally { File.Delete(file); File.Delete(file + ".broken"); }
    }
}
