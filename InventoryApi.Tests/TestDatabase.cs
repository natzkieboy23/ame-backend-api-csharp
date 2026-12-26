using InventoryApi.Data;
using InventoryApi.Models;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;

namespace InventoryApi.Tests;

/// <summary>
/// Creates an empty database with a unique name, using the real table definitions from
/// schema/, and drops it afterwards. Any database named in the connection string is
/// ignored, so amedb is never opened.
/// </summary>
public sealed class TestDatabase : IAsyncLifetime
{
    public const string Warehouse    = "SITE-WAREHOUSE";
    public const string Display      = "SITE-DISPLAY";
    public const string InactiveSite = "SITE-INACTIVE";
    public const string ItemA        = "ITEM-A";
    public const string ItemB        = "ITEM-B";
    public const string InactiveItem = "ITEM-INACTIVE";

    private static readonly string[] Tables =
    [
        "inventorysite", "iteminventory", "bill", "txnitemline",
        "transferinventory", "transferinventorylinedetail",
    ];

    private readonly string _name = $"ameapi_test_{Guid.NewGuid():N}";
    private string _serverConnection = string.Empty;
    private string _connection = string.Empty;

    public async Task InitializeAsync()
    {
        var configured = MySqlFactAttribute.ServerConnectionString;
        if (string.IsNullOrWhiteSpace(configured)) return; // every test is skipped

        _serverConnection = new MySqlConnectionStringBuilder(configured) { Database = "" }.ConnectionString;
        _connection = new MySqlConnectionStringBuilder(configured) { Database = _name }.ConnectionString;

        await ExecuteAsync(_serverConnection, $"CREATE DATABASE `{_name}` CHARACTER SET latin1");
        foreach (var table in Tables)
        {
            var path = Path.Combine(AppContext.BaseDirectory, "schema", $"{table}.schema.sql");
            await ExecuteAsync(_connection, await File.ReadAllTextAsync(path));
        }

        await using var db = CreateContext();
        db.InventorySites.AddRange(
            new InventorySite { ListID = Warehouse,    Name = "Warehouse", IsActive = "true" },
            new InventorySite { ListID = Display,      Name = "Display",   IsActive = "true" },
            new InventorySite { ListID = InactiveSite, Name = "Old Site",  IsActive = "false" });
        db.ItemInventories.AddRange(
            new ItemInventory { ListID = ItemA,        Name = "Item A",   FullName = "Group:Item A", IsActive = "true" },
            new ItemInventory { ListID = ItemB,        Name = "Item B",   FullName = "Group:Item B", IsActive = "true" },
            new ItemInventory { ListID = InactiveItem, Name = "Old Item", FullName = "Old Item",     IsActive = "false" });
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        if (_serverConnection.Length == 0) return;
        MySqlConnection.ClearAllPools();
        await ExecuteAsync(_serverConnection, $"DROP DATABASE IF EXISTS `{_name}`");
    }

    public InventoryDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<InventoryDbContext>()
            .UseMySql(_connection, new MySqlServerVersion(new Version(5, 7, 32)))
            .Options);

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new MySqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new MySqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
