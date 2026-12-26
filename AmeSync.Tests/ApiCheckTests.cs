using System.Net.Http;
using System.Net;
using AmeSync.Api;
using AmeSync.Config;
namespace AmeSync.Tests;

public class ApiCheckTests
{
    private sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => Task.FromResult(answer(r));
    }
    private static Task<ApiState> Run(string body, HttpStatusCode code = HttpStatusCode.OK) =>
        ApiCheck.RunAsync(new HttpClient(new Fake(_ => new(code) { Content = new StringContent(body) })), "http://pc:5141");

    [Fact] public async Task New_api_is_ok() =>
        Assert.True((await Run("""{"info":{"title":"Inventory Management API"},"paths":{"/api/transferinventory":{}}}""")).Ok);
    [Fact] public async Task Old_api_is_reported()
    {
        var s = await Run("""{"info":{"title":"Inventory Management API"},"paths":{"/api/bill":{}}}""");
        Assert.False(s.Ok); Assert.StartsWith("Old version", s.Text);
    }
    [Theory]
    [InlineData("<html>router</html>", HttpStatusCode.OK)]
    [InlineData("", HttpStatusCode.NotFound)]
    public async Task Another_program_is_not_the_api(string body, HttpStatusCode code) => Assert.StartsWith("Something else", (await Run(body, code)).Text);
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Api_without_its_database_is_not_ok(bool hangs)
    {
        var http = new HttpClient(new Fake(r => r.RequestUri!.AbsolutePath.StartsWith("/swagger")
            ? new(HttpStatusCode.OK) { Content = new StringContent("Inventory Management API /api/transferinventory") }
            : hangs ? throw new TaskCanceledException() : new(HttpStatusCode.InternalServerError)));
        var s = await ApiCheck.RunAsync(http, "http://pc:5141");
        Assert.False(s.Ok); Assert.Contains("cannot read its database", s.Text);
    }
    [Fact] public async Task No_answer_is_not_running()
    {
        var s = await ApiCheck.RunAsync(new HttpClient(new Fake(_ => throw new HttpRequestException("refused"))), "http://pc:5141");
        Assert.False(s.Ok); Assert.StartsWith("Not running", s.Text);
    }
    [Theory]
    [InlineData(" http://192.168.1.10:5141/ ", "http://192.168.1.10:5141")]
    [InlineData("192.168.1.10:5141", null)]
    [InlineData("ftp://pc", null)]
    [InlineData("", null)]
    public void Address_is_cleaned(string typed, string? expected) => Assert.Equal(expected, ApiCheck.Clean(typed));
    [Fact] public void Settings_saved_by_an_older_version_get_the_usual_address() =>
        Assert.Equal(ApiCheck.DefaultUrl, System.Text.Json.JsonSerializer.Deserialize<SyncConfig>("""{"Server":"localhost"}""")!.ApiUrl);
}
