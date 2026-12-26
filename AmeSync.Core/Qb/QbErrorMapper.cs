namespace AmeSync.Qb;

/// <summary>
/// Turns raw QuickBooks COM failures into wording an operator can act on. QuickBooks
/// Desktop holds one company file per instance, so the most common failure on a
/// multi-company server is a session request for a file other than the one loaded —
/// which surfaces as HRESULT 0x80040420 or as prose that varies by QuickBooks version.
/// Unrecognised errors pass through verbatim so no diagnostic detail is lost.
/// </summary>
public static class QbErrorMapper
{
    public const string AnotherCompanyOpen =
        "QuickBooks currently has another company file open. Wait for the running sync to finish, "
        + "or close QuickBooks, then retry.";

    private static readonly string[] AnotherCompanyMarkers =
    [
        "0x80040420",
        "different company",
        "already open",
    ];

    /// <summary>
    /// True when the failure means "QuickBooks has a DIFFERENT company file loaded".
    /// That is the one failure worth waiting on — every other error is terminal for the
    /// cycle. The session opener uses this to decide between retrying after a file switch
    /// and giving up immediately.
    /// </summary>
    public static bool IsAnotherCompanyOpen(string? rawError)
    {
        if (string.IsNullOrWhiteSpace(rawError)) return false;

        foreach (var marker in AnotherCompanyMarkers)
        {
            if (rawError.Contains(marker, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    /// <summary>
    /// True when QuickBooks could not read one request ("error when parsing the provided XML text stream").
    /// It rejects that request as a whole and creates nothing; the session stays open for the next one.
    /// </summary>
    public static bool IsParseError(string? rawError) =>
        rawError?.Contains("error when parsing the provided XML", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>
    /// Matched on QuickBooks' own wording, which is stable across versions; the raw text is kept
    /// after the advice so nothing is lost for support.
    /// </summary>
    private static readonly (string Marker, string Advice)[] KnownFailures =
    [
        ("has not accessed this QuickBooks company data file before",
         "QuickBooks has not allowed AME Inventory on this company file yet. Open the file in QuickBooks as Admin, click Connect to "
         + "QuickBooks again, and in the QuickBooks dialog choose \"Yes, always; allow access even if QuickBooks is not running\"."),
        // QuickBooks was closed and AME Inventory was never allowed: closed QuickBooks cannot show its prompt.
        ("not allowed to log into this QuickBooks company data file automatically",
         "QuickBooks has not allowed AME Inventory to open this file while QuickBooks is closed. Open this company file in QuickBooks "
         + "and log in as Admin, click Connect to QuickBooks again, and in the QuickBooks dialog choose "
         + "\"Yes, always; allow access even if QuickBooks is not running\"."),
        ("does not have permission to access",
         "QuickBooks is blocking AME Inventory. In QuickBooks open Edit > Preferences > Integrated Applications > Company Preferences, "
         + "allow AME Inventory, then try again."),
        ("denied access",
         "QuickBooks is blocking AME Inventory. In QuickBooks open Edit > Preferences > Integrated Applications > Company Preferences, "
         + "allow AME Inventory, then try again."),
        ("modal dialog box",
         "QuickBooks is showing a dialog box. Close the dialog in QuickBooks, then try again."),
        ("Could not start QuickBooks",
         "QuickBooks could not be started. Open QuickBooks on this PC once, then try again."),
        // Not an install problem: QuickBooks 2012 has run out of memory (it keeps ~32 MB of every full item sites
        // load). Seen at a 7-terminal client after two hours of 5-minute runs; only a restart clears it.
        ("qbXML components have not been installed",
         "QuickBooks on this PC is out of memory. Close QuickBooks completely and open it again, then run the task again. "
         + "If it keeps happening, sync Item sites less often."),
    ];

    /// <summary>
    /// Connect to QuickBooks wording: when QuickBooks has a genuinely different file open, say which one
    /// (QbSessionService puts its path after <see cref="QbSessionService.OpenFileMarker"/>).
    /// </summary>
    public static string DescribeForConnect(string? rawError, string requestedFile)
    {
        var at = rawError?.IndexOf(QbSessionService.OpenFileMarker, StringComparison.Ordinal) ?? -1;
        if (at < 0) return Describe(rawError);
        var open = rawError![(at + QbSessionService.OpenFileMarker.Length)..].Trim();
        return $"QuickBooks has another company file open: {open}. This company is set to {requestedFile}. "
             + "If they are the same file, change the company file here to exactly the path QuickBooks shows; "
             + "otherwise open this company's file in QuickBooks (File > Open or Restore Company). Then click Connect to QuickBooks again.";
    }

    /// <summary>A failed qbXML status on one request, with advice for the codes an operator can fix.</summary>
    public static string DescribeStatus(string code, string? message)
    {
        var text = $"QB {code}: {message}";
        // Seen live on salestaxcode, inventorysite, othername: AME Inventory logs in as a QuickBooks user without access to them.
        if (code == "3120")
            return text + " A vendor, item or site of this record was probably deleted in QuickBooks. Sync Vendors, Items and Inventory sites, then try again.";
        return code == "3260"
            ? text + " The QuickBooks user AME Inventory logs in as is not allowed to read this. In QuickBooks, logged in as Admin, open "
                   + "Edit > Preferences > Integrated Applications > Company Preferences, select AME Inventory, click Properties and set "
                   + "\"Login as\" to Admin (or give that user full access), then run the task again."
            : text;
    }

    public static string Describe(string? rawError)
    {
        if (string.IsNullOrWhiteSpace(rawError)) return "";

        foreach (var (marker, advice) in KnownFailures)
        {
            if (rawError.Contains(marker, StringComparison.OrdinalIgnoreCase))
                return $"{advice}\n\nQuickBooks said: {rawError}";
        }

        return IsAnotherCompanyOpen(rawError) ? AnotherCompanyOpen : rawError;
    }
}
