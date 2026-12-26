using AmeSync.Config;
using MySqlConnector;
namespace AmeSync.Tests;

public class ConfigTests
{
    [Fact] public void Password_is_not_stored_in_clear_text_and_round_trips()
    {
        var file = Path.Combine(Path.GetTempPath(), $"cfg-{Guid.NewGuid():N}.json");
        try
        {
            new SyncConfig { Server = "h", Password = "sample-pw!" }.Save(file);
            Assert.DoesNotContain("sample-pw!", File.ReadAllText(file));
            Assert.Equal("sample-pw!", SyncConfig.Load(file).Password);
        }
        finally { File.Delete(file); }
    }

    [Fact] public void Api_settings_are_imported()
    {
        var c = ApiSettings.Parse("""{"ConnectionStrings":{"DefaultConnection":"Server=db1;Port=3307;Database=amedb;User=u;Password=p;"},"QuickBooks":{"CompanyFile":"C:\\a.qbw"}}""");
        Assert.Equal(("db1", 3307u, "amedb", "C:\\a.qbw"), (c.Server, c.Port, c.Database, c.CompanyFile));
        Assert.True(new MySqlConnectionStringBuilder(c.ConnectionString).UseAffectedRows);
    }
}
