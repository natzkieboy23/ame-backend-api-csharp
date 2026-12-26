using Dapper;
using MySqlConnector;
namespace AmeSync.Sending;

public enum RefKind { Vendor, Item, Site }

/// <summary>What the lists say about the vendor, items and sites of one record.</summary>
public sealed class ReferenceNotes
{
    public List<string> Problems { get; } = [];
    public List<string> Warnings { get; } = [];
}

public sealed class ListEntry
{
    public string  ListID   { get; set; } = "";
    public string? Name     { get; set; }
    public string? IsActive { get; set; }
    /// <summary>Items only: the name of the base unit.</summary>
    public string? Unit     { get; set; }
    public bool Active => !string.Equals(IsActive, "false", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Finds IDs that QuickBooks no longer has. A vendor, item or site that was deleted and made again has a new ID;
/// names are unique in QuickBooks lists, so the active entry with the same name is the one to send.
/// </summary>
public sealed class References(IReadOnlyDictionary<RefKind, IReadOnlyList<ListEntry>> lists)
{
    // Values are passed in, not joined: the tables have different collations, which MySQL refuses to compare.
    private static readonly Dictionary<RefKind, string> Sql = new()
    {
        [RefKind.Vendor] = "SELECT ListID, Name, IsActive FROM vendor WHERE ListID IN @ids OR Name IN @names",
        [RefKind.Site] = "SELECT ListID, Name, IsActive FROM inventorysite WHERE ListID IN @ids OR Name IN @names",
        [RefKind.Item] = """
            SELECT i.ListID, i.FullName AS Name, i.IsActive, u.BaseUnitName AS Unit
            FROM iteminventory i
            LEFT JOIN unitofmeasureset u ON u.ListID = CONVERT(i.UnitOfMeasureSetRef_ListID USING utf8mb4) COLLATE utf8mb4_unicode_ci
            WHERE i.ListID IN @ids OR i.FullName IN @names
            """,
    };

    public static async Task<References> LoadAsync(MySqlConnection conn, IEnumerable<(RefKind Kind, string? Id, string? Name)> wanted)
    {
        var lists = new Dictionary<RefKind, IReadOnlyList<ListEntry>>();
        foreach (var group in wanted.Where(w => !string.IsNullOrWhiteSpace(w.Id)).GroupBy(w => w.Kind))
        {
            var ids = group.Select(w => w.Id!).Distinct().ToList();
            var names = group.Select(w => w.Name ?? "").Distinct().ToList();
            lists[group.Key] = (await conn.QueryAsync<ListEntry>(Sql[group.Key], new { ids, names })).ToList();
        }
        return new(lists);
    }

    /// <summary>The entry to send, or null when nothing must change. Adds a note when the operator should know.</summary>
    /// <param name="where">Starts the note, such as "Line 2".</param>
    public ListEntry? Replace(RefKind kind, string? id, string? name, string where, ReferenceNotes notes)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;   // sent by name, or reported as missing elsewhere
        var list = lists.TryGetValue(kind, out var found) ? found : [];
        var own = list.FirstOrDefault(e => Same(e.ListID, id));
        if (own is { Active: true }) return null;

        var noun = kind.ToString().ToLowerInvariant();
        var label = string.IsNullOrWhiteSpace(name) ? id : name;
        var sameName = string.IsNullOrWhiteSpace(name) ? [] : list.Where(e => e.Active && Same(e.Name, name)).ToList();
        if (sameName.Count == 1)
        {
            notes.Warnings.Add($"{where}: the {noun} \"{label}\" has a new ID in QuickBooks. The new one will be used.");
            return sameName[0];
        }
        if (own is not null)
            notes.Warnings.Add($"{where}: the {noun} \"{label}\" is inactive or was deleted in QuickBooks, so QuickBooks may reject this.");
        else
            notes.Problems.Add($"{where}: the {noun} \"{label}\" is not in the synced QuickBooks list. Sync {Page(kind)} on the Home page. If this stays, it was deleted in QuickBooks.");
        return null;
    }

    private static string Page(RefKind kind) => kind switch { RefKind.Vendor => "Vendors", RefKind.Item => "Items", _ => "Inventory sites" };
    private static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
}
