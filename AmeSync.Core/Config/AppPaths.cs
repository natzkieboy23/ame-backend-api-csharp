namespace AmeSync.Config;
public static class AppPaths
{
    /// <summary>AMESYNC_DATA_DIR lets a test copy run without touching the real settings and journal.</summary>
    public static string DataDir { get; } = Environment.GetEnvironmentVariable("AMESYNC_DATA_DIR") is { Length: > 0 } dir ? dir
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AME Inventory");
    public static string ConfigFile => Path.Combine(DataDir, "sync-config.json");
    public static string HistoryFile => Path.Combine(DataDir, "run-history.json");
    public static string JournalFile => Path.Combine(DataDir, "bill-journal.json");
    public static string TransferJournalFile => Path.Combine(DataDir, "transfer-journal.json");
    public static string LogDir => Path.Combine(DataDir, "logs");
    /// <summary>The app is installed in a subfolder of the API's folder.</summary>
    public static string ApiSettingsFile => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "appsettings.json"));
}
