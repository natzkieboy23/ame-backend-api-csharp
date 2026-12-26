using AmeSync.Qb;

namespace AmeSync.Tests;

/// <summary>
/// There is no way to see what sync-hub actually sends QuickBooks. When a request is rejected
/// at the parser, the reply names nothing:
///
///     QuickBooks found an error when parsing the provided XML text stream.
///
/// With no request log, the only way anyone has diagnosed one of these was to extract string
/// constants out of the compiled binary — which produced a confident but wrong conclusion,
/// because the builder assembles its elements through a helper and the tag names appear in the
/// binary as bare arguments. A trace of the real request would have settled it in a minute.
///
/// Responses to a full-history query run to megabytes, so entries are truncated: the trace is a
/// diagnostic aid, not an archive, and it must not be able to fill the server's disk.
/// </summary>
public class QbXmlTraceFormatterTests
{
    private static readonly DateTime At = new(2026, 8, 25, 14, 33, 42, 123);

    [Fact]
    public void An_entry_carries_the_timestamp_to_the_millisecond()
    {
        Assert.Contains("2026-08-25 14:33:42.123", QbXmlTraceFormatter.Entry(At, "request", "<QBXML/>"));
    }

    [Fact]
    public void An_entry_carries_the_label()
    {
        Assert.Contains("request", QbXmlTraceFormatter.Entry(At, "request", "<QBXML/>"));
    }

    [Fact]
    public void A_short_payload_is_written_verbatim()
    {
        var xml = "<QBXML><QBXMLMsgsRq><CheckAddRq/></QBXMLMsgsRq></QBXML>";

        Assert.Contains(xml, QbXmlTraceFormatter.Entry(At, "request", xml));
    }

    [Fact]
    public void An_entry_ends_with_a_newline_so_entries_do_not_run_together()
    {
        Assert.EndsWith("\n", QbXmlTraceFormatter.Entry(At, "request", "<QBXML/>"));
    }

    [Fact]
    public void A_null_payload_is_recorded_rather_than_dropped()
    {
        var entry = QbXmlTraceFormatter.Entry(At, "response", null);

        Assert.Contains("response", entry);
        Assert.Contains("(none)", entry);
    }

    [Fact]
    public void An_empty_payload_is_recorded_rather_than_dropped()
    {
        Assert.Contains("(none)", QbXmlTraceFormatter.Entry(At, "response", ""));
    }

    // A single full-history SalesReceiptQuery response has run to megabytes in this system.
    [Fact]
    public void An_oversized_payload_is_cut_to_the_cap()
    {
        var huge = new string('x', QbXmlTraceFormatter.MaxPayloadChars * 3);

        var entry = QbXmlTraceFormatter.Entry(At, "response", huge);

        Assert.True(entry.Length < huge.Length,
            $"entry was {entry.Length} chars for a {huge.Length}-char payload");
    }

    [Fact]
    public void A_truncated_entry_says_so_and_reports_both_sizes()
    {
        var huge = new string('x', QbXmlTraceFormatter.MaxPayloadChars + 500);

        var entry = QbXmlTraceFormatter.Entry(At, "response", huge);

        Assert.Contains("truncated", entry);
        Assert.Contains(QbXmlTraceFormatter.MaxPayloadChars.ToString(), entry);
        Assert.Contains(huge.Length.ToString(), entry);
    }

    // The head of a request is where the malformed element would be, so keep the front.
    [Fact]
    public void Truncation_keeps_the_start_of_the_payload()
    {
        var payload = "<QBXML>" + new string('x', QbXmlTraceFormatter.MaxPayloadChars * 2);

        Assert.Contains("<QBXML>", QbXmlTraceFormatter.Entry(At, "request", payload));
    }

    [Fact]
    public void A_payload_exactly_at_the_cap_is_not_marked_truncated()
    {
        var exact = new string('x', QbXmlTraceFormatter.MaxPayloadChars);

        Assert.DoesNotContain("truncated", QbXmlTraceFormatter.Entry(At, "request", exact));
    }

    // Big enough to hold a realistic CheckAdd whole, small enough that a runaway trace cannot
    // quietly consume the disk on a server that already stores four company databases.
    [Fact]
    public void The_cap_is_a_sane_size()
    {
        Assert.InRange(QbXmlTraceFormatter.MaxPayloadChars, 8 * 1024, 1024 * 1024);
    }
}
