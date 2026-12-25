namespace InventoryApi.QuickBooks;

/// <summary>
/// Appends timestamped log entries to logs/sync-YYYY-MM-DD.log
/// next to the running exe. A new instance is created per operation.
/// All operations on the same day share one log file.
/// Safe for sequential (non-concurrent) use.
/// </summary>
public sealed class SyncLogger : IDisposable
{
    private readonly StreamWriter _writer;
    private readonly string _logPath;
    private readonly string _op;
    private bool _disposed;

    public string LogPath => _logPath;

    public SyncLogger(string operationName)
    {
        _op = operationName;

        // Use ProgramData so logs are writable by both the Windows Service (SYSTEM)
        // and a non-elevated desktop shortcut — without VirtualStore redirection.
        var logDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "AME Inventory",
            "logs");
        Directory.CreateDirectory(logDir);

        _logPath = Path.Combine(logDir, $"sync-{DateTime.Now:yyyy-MM-dd}.log");
        _writer  = new StreamWriter(_logPath, append: true, System.Text.Encoding.UTF8)
        {
            AutoFlush = true,
        };

        _writer.WriteLine(new string('─', 80));
        Write("INFO", $"[{_op}] started  —  {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
    }

    // ── Logging methods ───────────────────────────────────────────────────────

    public void Info(string message)  => Write("INFO ", $"[{_op}] {message}");
    public void Warn(string message)  => Write("WARN ", $"[{_op}] {message}");
    public void Error(string message) => Write("ERROR", $"[{_op}] {message}");

    public void Exception(string context, Exception ex)
    {
        Write("ERROR", $"[{_op}] {context}: {ex.Message}");
        if (ex.InnerException is not null)
            Write("ERROR", $"[{_op}]   Inner    : {ex.InnerException.Message}");
        Write("ERROR", $"[{_op}]   Type     : {ex.GetType().FullName}");
        Write("ERROR", $"[{_op}]   StackTrace: {ex.StackTrace?.Replace(Environment.NewLine, " | ")}");
    }

    public void Complete(string summary, double elapsedSeconds)
    {
        Write("INFO ", $"[{_op}] completed in {elapsedSeconds:F2}s  —  {summary}");
        _writer.WriteLine(new string('─', 80));
    }

    public void Cancelled()
    {
        Write("INFO ", $"[{_op}] cancelled by user.");
        _writer.WriteLine(new string('─', 80));
    }

    // ── Internal ──────────────────────────────────────────────────────────────

    private void Write(string level, string message)
    {
        if (_disposed) return;
        _writer.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{level}] {message}");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _writer.Dispose();
    }
}
