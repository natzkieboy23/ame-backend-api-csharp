using System.Text.Json;
using System.Text.Json.Serialization;
using MySqlConnector;
namespace AmeSync.Config;
public sealed class SyncConfig
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public string Server { get; set; } = "localhost";
    public uint Port { get; set; } = 3306;
    public string Database { get; set; } = "amedb";
    public string User { get; set; } = "";
    public string ProtectedPassword { get; set; } = "";
    public string CompanyFile { get; set; } = "";
    public int RequestTimeoutSeconds { get; set; } = 180;
    /// <summary>Where the API for the scanner phones runs. Only used to show its status.</summary>
    public string ApiUrl { get; set; } = AmeSync.Api.ApiCheck.DefaultUrl;
    public string Theme { get; set; } = "System";

    [JsonIgnore] public string Password
    {
        get => SecretProtector.Unprotect(ProtectedPassword);
        set => ProtectedPassword = SecretProtector.Protect(value);
    }
    [JsonIgnore] public string ConnectionString => new MySqlConnectionStringBuilder
    {
        Server = Server, Port = Port, Database = Database, UserID = User, Password = Password,
        CharacterSet = "utf8mb4", ConnectionTimeout = 5,
        UseAffectedRows = true,   // unchanged rows count as 0, not as inserted
    }.ConnectionString;

    public static SyncConfig Load(string path) =>
        JsonSerializer.Deserialize<SyncConfig>(File.ReadAllText(path)) ?? throw new InvalidDataException($"{path} is empty.");
    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, path, overwrite: true);
    }
}
