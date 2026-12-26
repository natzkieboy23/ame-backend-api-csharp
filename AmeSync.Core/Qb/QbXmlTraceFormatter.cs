namespace AmeSync.Qb;

/// <summary>
/// Formats one entry of the raw qbXML trace. Pure text work, split out from the file writing in
/// <see cref="QbXmlTrace"/> so the truncation rules can be unit-tested — the same split as
/// TxnBrowseSql / TxnBrowseService.
///
/// The trace exists because a request QuickBooks rejects at the parser comes back as one line
/// that names nothing:
///
///     QuickBooks found an error when parsing the provided XML text stream.
///
/// Without the request itself there is no way to tell which element it objected to. The last
/// attempt at diagnosing one of these read string constants out of the compiled binary and
/// concluded the CheckAdd template emitted bare, unwrapped element names — which is not what
/// the code does: the elements are assembled by a helper, so the binary only shows the tag
/// names passed to it as arguments. A trace would have shown the truth immediately.
/// </summary>
public static class QbXmlTraceFormatter
{
    /// <summary>
    /// Per-payload ceiling. A full-history SalesReceiptQuery response runs to megabytes and the
    /// trace is a diagnostic aid, not an archive — it must not be able to fill the disk on a
    /// server that already carries four company databases. Comfortably larger than any request
    /// this system builds, so the interesting direction is never cut.
    /// </summary>
    public const int MaxPayloadChars = 64 * 1024;

    private const string TimestampFormat = "yyyy-MM-dd HH:mm:ss.fff";

    /// <summary>
    /// One trace entry: a header line, the payload, and a blank line. Null or empty payloads
    /// are recorded as "(none)" rather than dropped — "QuickBooks answered with nothing" is
    /// itself the symptom of a timeout, and a silent gap in the trace would hide it.
    /// </summary>
    public static string Entry(DateTime at, string label, string? payload)
    {
        var stamp = at.ToString(TimestampFormat);

        if (string.IsNullOrEmpty(payload))
            return $"[{stamp}] {label}: (none)\n\n";

        if (payload.Length <= MaxPayloadChars)
            return $"[{stamp}] {label}:\n{payload}\n\n";

        // Keep the head: a malformed element is at the front of a request, and a QuickBooks
        // status code is at the front of a response.
        var head = payload.Substring(0, MaxPayloadChars);
        return $"[{stamp}] {label}: [truncated to {MaxPayloadChars} of {payload.Length} chars]\n"
             + $"{head}\n\n";
    }
}
