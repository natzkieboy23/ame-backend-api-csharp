using System.Text.RegularExpressions;
using Dapper;
using MySqlConnector;
using Serilog;
namespace AmeSync.Pulls;

/// <summary>
/// Turns off rows that QuickBooks no longer has. Without this a deleted vendor stays in the scanner app, and every
/// bill made with it is rejected later. A later pull turns the row on again if QuickBooks returns it.
/// </summary>
public static class MissingRows
{
    /// <summary>True when QuickBooks answered without any warning, so a row that is absent is really gone.</summary>
    public static bool IsComplete(string xml, string element) => Regex.IsMatch(xml, $"<{element}\\b[^>]*\\bstatusCode\\s*=\\s*\"0\"");

    /// <summary>More than this is not normal housekeeping: the answer or the company file is probably wrong.</summary>
    public static int Limit(int active) => Math.Max(10, active / 20);

    /// <param name="table">A constant table name with ListID, IsActive and Status. Never user input.</param>
    public static async Task<SyncResult> TurnOffAsync(MySqlConnection conn, MySqlTransaction tx, string table, IEnumerable<string> returned, bool complete, SyncResult result)
    {
        var seen = returned.ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Status ADD marks a row made here that QuickBooks does not know yet.
        var active = (await conn.QueryAsync<string>($"SELECT ListID FROM {table} WHERE IsActive = 'true' AND COALESCE(Status, '') <> 'ADD'", transaction: tx)).ToList();
        var missing = active.Where(id => !seen.Contains(id)).ToList();
        if (missing.Count == 0) return result;
        if (!complete || missing.Count > Limit(active.Count))
        {
            Log.Warning("{Table}: {Count} active rows are not in the QuickBooks answer and were left as they are (complete answer: {Complete})", table, missing.Count, complete);
            return result with { LeftActive = missing.Count };
        }
        await conn.ExecuteAsync($"UPDATE {table} SET IsActive = 'false' WHERE ListID IN @missing", new { missing }, tx);
        Log.Information("{Table}: turned off, no longer in QuickBooks: {Ids}", table, string.Join(", ", missing));
        return result with { TurnedOff = missing.Count };
    }
}
