using System.Globalization;
using System.Text.RegularExpressions;

namespace AmeSync.Ui;

public enum LogLevelKind { Info = 0, Warning = 1, Error = 2 }

/// <param name="Text">The message, followed by its stack trace lines when there are any.</param>
public sealed record LogLine(DateTime At, LogLevelKind Level, string Text)
{
    public bool Matches(string? search, LogLevelKind minimum) =>
        Level >= minimum && (string.IsNullOrWhiteSpace(search) || Text.Contains(search, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Reads the daily Serilog file (sync-app-YYYYMMDD.log) without blocking the running logger.</summary>
public static partial class LogReader
{
    public const int MaxEntries = 3000;
    private const long MaxBytes = 5 * 1024 * 1024;

    [GeneratedRegex(@"^(\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2})\.\d{3} [+-]\d{2}:\d{2} \[(\w{3})\] (.*)$")]
    private static partial Regex EntryLine();

    /// <summary>Days that have a log, newest first. Today is always there.</summary>
    public static IReadOnlyList<DateTime> Days(string dir) =>
        (Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "sync-app-????????.log") : [])
        .Select(f => DateTime.TryParseExact(Path.GetFileNameWithoutExtension(f)[^8..], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : DateTime.Today)
        .Append(DateTime.Today).Distinct().OrderDescending().ToList();

    /// <summary>The last <see cref="MaxEntries"/> entries of one day, oldest first.</summary>
    public static IReadOnlyList<LogLine> ReadDay(string dir, DateTime day)
    {
        var path = Path.Combine(dir, $"sync-app-{day:yyyyMMdd}.log");
        return File.Exists(path) ? Parse(ReadTail(path)).TakeLast(MaxEntries).ToList() : [];
    }

    public static IEnumerable<LogLine> Parse(IEnumerable<string> lines)
    {
        LogLine? current = null;
        List<string> more = [];
        LogLine Finish() => more.Count == 0 ? current! : current! with { Text = current.Text + Environment.NewLine + string.Join(Environment.NewLine, more) };
        foreach (var raw in lines)
        {
            var m = EntryLine().Match(raw);
            if (!m.Success)
            {
                if (current is not null && !string.IsNullOrWhiteSpace(raw)) more.Add(raw);
                continue;
            }
            if (current is not null) yield return Finish();
            more = [];
            var level = m.Groups[2].Value switch
            {
                "ERR" or "FTL" => LogLevelKind.Error,
                "WRN" => LogLevelKind.Warning,
                _ => LogLevelKind.Info,
            };
            current = new(DateTime.ParseExact(m.Groups[1].Value, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), level, m.Groups[3].Value);
        }
        if (current is not null) yield return Finish();
    }

    private static List<string> ReadTail(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var cut = fs.Length > MaxBytes;
        if (cut) fs.Seek(-MaxBytes, SeekOrigin.End);
        using var reader = new StreamReader(fs);
        if (cut) reader.ReadLine();   // partial line
        List<string> lines = [];
        while (reader.ReadLine() is { } line) lines.Add(line);
        return lines;
    }
}
