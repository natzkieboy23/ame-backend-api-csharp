using AmeSync.Pulls;
using AmeSync.Qb;
namespace AmeSync.Tests;

internal sealed class FakeQb(Func<string, string> answer) : IQbClient
{
    public List<string> Sent { get; } = [];
    public string QbXmlVersion => "11.0";
    public string Send(string xml) { Sent.Add(xml); return answer(xml); }
    public void Dispose() { }
}

public class PullTests
{
    [Fact] public void Counts_follow_mysql_affected_rows()
    {
        var r = new SyncResult().Count(1).Count(2).Count(0);
        Assert.Equal((3, 1, 1, 1), (r.Total, r.Inserted, r.Updated, r.Unchanged));
    }

    [Theory]
    [InlineData("<QBXML><VendorQueryRs requestID=\"1\" statusCode=\"0\" statusSeverity=\"Info\">", true)]
    [InlineData("<QBXML><VendorQueryRs requestID=\"1\" statusCode=\"530\" statusSeverity=\"Warn\">", false)]
    public void Only_a_clean_answer_is_complete(string xml, bool complete) => Assert.Equal(complete, MissingRows.IsComplete(xml, "VendorQueryRs"));

    // The bad connection string proves an empty answer never touches the database.
    [Fact] public async Task Empty_answer_writes_nothing()
    {
        var qb = new FakeQb(_ => "<QBXML><QBXMLMsgsRs><VendorQueryRs statusCode=\"1\"/></QBXMLMsgsRs></QBXML>");
        var r = await new VendorSync("Server=invalid.invalid", qb).RunAsync(new Progress<PullProgress>());
        Assert.Equal(0, r.Total);
    }
}
