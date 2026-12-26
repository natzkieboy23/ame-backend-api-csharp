using System.Text.Json;
using MySqlConnector;
namespace AmeSync.Config;
public static class ApiSettings
{
    public static SyncConfig Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var cs = new MySqlConnectionStringBuilder(
            doc.RootElement.GetProperty("ConnectionStrings").GetProperty("DefaultConnection").GetString()!);
        var file = doc.RootElement.TryGetProperty("QuickBooks", out var qb) && qb.TryGetProperty("CompanyFile", out var f) ? f.GetString() : "";
        return new() { Server = cs.Server, Port = cs.Port, Database = cs.Database, User = cs.UserID, Password = cs.Password, CompanyFile = file ?? "" };
    }

    /// <summary>Names of the database settings that differ. Never returns the values.</summary>
    public static IReadOnlyList<string> Differences(SyncConfig a, SyncConfig b)
    {
        var names = new List<string>();
        if (!a.Server.Equals(b.Server, StringComparison.OrdinalIgnoreCase)) names.Add("server");
        if (a.Port != b.Port) names.Add("port");
        if (!a.Database.Equals(b.Database, StringComparison.OrdinalIgnoreCase)) names.Add("database");
        if (a.User != b.User) names.Add("user");
        if (a.Password != b.Password) names.Add("password");
        return names;
    }
}
