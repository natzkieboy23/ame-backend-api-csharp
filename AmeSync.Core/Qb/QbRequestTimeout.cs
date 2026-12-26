namespace AmeSync.Qb;

/// <summary>
/// How long a single qbXML request may take before the session is treated as wedged.
///
/// Every other timeout in this system guards *opening* a session; none guarded the
/// request itself. `IRequestProcessor.ProcessRequest` is a blocking COM call with no
/// cancellation, so a QuickBooks that stops answering parked the orchestrator thread
/// forever and froze the whole company rotation — observed 2026-08-04, stuck 80+
/// minutes on `SNACKBAR step: salesReceiptImport` while branch↔central traffic
/// (a different thread) kept flowing and hid the stall.
///
/// Kept separate from <see cref="QbSessionService"/> and free of dependencies so the
/// clamping is unit-tested; the COM call it guards cannot be.
/// </summary>
public static class QbRequestTimeout
{
    /// Comfortably past the slowest healthy request seen in the field: a full
    /// `receivepaymenttodeposit` read of ~1,900 rows takes about 48 seconds.
    public const int DefaultSeconds = 180;

    /// Below this a legitimate large read would be cut off and the session poisoned
    /// for no reason.
    public const int MinSeconds = 30;

    /// Above this the guard stops being a guard — a whole rotation of four companies
    /// runs in minutes, so an hour-long request is a hang by any measure.
    public const int MaxSeconds = 1800;

    /// <summary>
    /// Clamp a configured value into the supported range. Zero or negative means
    /// "unset" and yields the default rather than an instant timeout, so a config.json
    /// with the key blanked out cannot disable QuickBooks reads entirely.
    /// </summary>
    public static TimeSpan FromConfig(int seconds)
    {
        if (seconds <= 0) seconds = DefaultSeconds;
        if (seconds < MinSeconds) seconds = MinSeconds;
        if (seconds > MaxSeconds) seconds = MaxSeconds;
        return TimeSpan.FromSeconds(seconds);
    }
}
