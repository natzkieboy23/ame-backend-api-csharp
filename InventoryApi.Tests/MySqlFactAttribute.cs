namespace InventoryApi.Tests;

/// <summary>A [Fact] that is skipped unless AMEAPI_TEST_MYSQL holds a server connection string.</summary>
public sealed class MySqlFactAttribute : FactAttribute
{
    public const string EnvVar = "AMEAPI_TEST_MYSQL";
    public static string? ServerConnectionString => Environment.GetEnvironmentVariable(EnvVar);

    public MySqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(ServerConnectionString))
            Skip = $"set {EnvVar} to run MySQL integration tests";
    }
}
