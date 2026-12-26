using Serilog;

namespace AmeSync.Qb;

/// <summary>
/// Optional raw qbXML request/response log, written to its own daily file so it never crowds
/// the operational log. Off unless <c>qb_trace_xml</c> is set in config.json.
///
/// It exists because a request QuickBooks rejects at the parser reports nothing usable —
/// "QuickBooks found an error when parsing the provided XML text stream" names no element, no
/// field and no reference — and until now there was no way to see what was actually sent. The
/// one diagnosis attempted without it worked from strings dumped out of the compiled binary and
/// reached the wrong conclusion, because the builder assembles elements through a helper and
/// the binary shows only the tag names handed to it.
///
/// File writing only; the formatting and truncation rules live in
/// <see cref="QbXmlTraceFormatter"/> where they can be unit-tested.
/// </summary>
public static class QbXmlTrace
{
    private static readonly object _lock = new();
    private static string? _directory;
    private static string? _openPath;
    private static DateTime _openDate = DateTime.MinValue;

    /// <summary>
    /// Daily files, keeping roughly a working week — long enough to cover a failure the
    /// operator reports on Monday, short enough that a forgotten flag cannot grow without
    /// bound on a server that already stores four company databases.
    /// </summary>
    private const int RetainedFiles = 5;

    /// <summary>True once <see cref="Enable"/> has been called with a usable directory.</summary>
    public static bool Enabled { get; private set; }

    /// <summary>
    /// Turn tracing on and point it at a directory (the same logs folder Serilog uses). Failing
    /// to create the directory disables tracing rather than throwing — a diagnostic aid must
    /// never be able to stop the bridge it is meant to help diagnose.
    /// </summary>
    public static void Enable(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            lock (_lock)
            {
                _directory = directory;
                Enabled = true;
            }
            Log.Information("[QB] raw qbXML tracing ON — writing to {Dir}", directory);
        }
        catch (Exception ex)
        {
            Enabled = false;
            Log.Warning("[QB] raw qbXML tracing could not be enabled: {Err}", ex.Message);
        }
    }

    public static void Request(string xml) => Write("request", xml);

    public static void Response(string? xml) => Write("response", xml);

    /// <summary>What QuickBooks said when the request did not come back at all.</summary>
    public static void Failure(string error) => Write("failed", error);

    private static void Write(string label, string? payload)
    {
        if (!Enabled) return;

        try
        {
            var now = DateTime.Now;
            lock (_lock)
            {
                if (_directory is null) return;
                if (_openPath is null || now.Date != _openDate)
                {
                    _openDate = now.Date;
                    _openPath = Path.Combine(_directory, $"qbxml-trace-{now:yyyy-MM-dd}.log");
                    Prune(_directory);
                }
                File.AppendAllText(_openPath, QbXmlTraceFormatter.Entry(now, label, payload));
            }
        }
        catch (Exception ex)
        {
            // One failed write must not take a sync cycle down with it. Turn the trace off
            // rather than logging the same failure for every request that follows.
            Enabled = false;
            Log.Warning("[QB] raw qbXML tracing stopped after a write error: {Err}", ex.Message);
        }
    }

    /// <summary>Drop the oldest trace files once past the retention count. Best-effort.</summary>
    private static void Prune(string directory)
    {
        try
        {
            var stale = new DirectoryInfo(directory)
                .GetFiles("qbxml-trace-*.log")
                .OrderByDescending(f => f.Name, StringComparer.Ordinal)
                .Skip(RetainedFiles);

            foreach (var f in stale) f.Delete();
        }
        catch (Exception ex)
        {
            Log.Warning("[QB] pruning old qbXML trace files failed: {Err}", ex.Message);
        }
    }
}
