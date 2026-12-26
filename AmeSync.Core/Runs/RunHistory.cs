using System.Text.Json;
using Serilog;

namespace AmeSync.Runs;

public sealed record RunRecord(string Key, string Label, DateTime At, bool Ok, string Text, double Seconds);

/// <summary>The last 200 list runs, newest first. Use from one thread.</summary>
public sealed class RunHistory
{
    public const int Max = 200;
    private readonly string _path;
    private readonly List<RunRecord> _items = [];
    public IReadOnlyList<RunRecord> Items => _items;

    public RunHistory(string path)
    {
        _path = path;
        if (!File.Exists(path)) return;
        try { _items = JsonSerializer.Deserialize<List<RunRecord>>(File.ReadAllText(path)) ?? []; }
        catch (JsonException ex)
        {
            Log.Warning(ex, "The run history was damaged and starts again empty");
            File.Move(path, path + ".broken", overwrite: true);
        }
    }

    public RunRecord? Last(string key) => _items.FirstOrDefault(r => r.Key == key);

    public void Add(RunRecord record)
    {
        _items.Insert(0, record);
        if (_items.Count > Max) _items.RemoveRange(Max, _items.Count - Max);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(_items));
        File.Move(tmp, _path, overwrite: true);
    }
}
