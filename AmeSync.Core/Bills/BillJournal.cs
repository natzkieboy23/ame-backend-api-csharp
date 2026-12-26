using System.Text.Json;
namespace AmeSync.Bills;
public sealed record JournalEntry(DateTime AttemptedAt, string? QbTxnId);

/// <summary>Bills sent but not yet settled. A damaged file throws: treating it as empty could resend a bill.</summary>
public sealed class BillJournal
{
    private readonly object _gate = new();
    private readonly string _path, _database;
    private readonly Dictionary<string, JournalEntry> _entries;

    public BillJournal(string path, string database)
    {
        (_path, _database) = (path, database.ToLowerInvariant());
        _entries = File.Exists(path)
            ? JsonSerializer.Deserialize<Dictionary<string, JournalEntry>>(File.ReadAllText(path))
                ?? throw new InvalidDataException($"{path} is damaged.")
            : [];
    }

    private string Key(string billId) => $"{_database}|{billId}";
    public JournalEntry? Find(string billId) { lock (_gate) return _entries.GetValueOrDefault(Key(billId)); }
    public void Attempt(string billId) => Change(e => e[Key(billId)] = new(DateTime.Now, null));
    public void Accepted(string billId, string qbTxnId) => Change(e => e[Key(billId)] = new(DateTime.Now, qbTxnId));
    public void Clear(string billId) => Change(e => e.Remove(Key(billId)));

    private void Change(Action<Dictionary<string, JournalEntry>> change)
    {
        lock (_gate)
        {
            change(_entries);
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            using (var file = File.Create(tmp))
            {
                JsonSerializer.Serialize(file, _entries);
                file.Flush(flushToDisk: true);
            }
            File.Move(tmp, _path, overwrite: true);
        }
    }
}
