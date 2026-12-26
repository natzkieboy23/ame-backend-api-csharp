using System.Text;

namespace AmeSync.Qb;

/// <summary>
/// Turns arbitrary operator-typed text into something that can legally sit inside a qbXML
/// element.
///
/// The builder previously used <see cref="System.Security.SecurityElement.Escape"/> alone.
/// That escapes the five markup characters but passes every control character straight
/// through, and XML 1.0 permits none of them except tab, LF and CR. A single stray byte in a
/// Memo — a paste out of a spreadsheet is the usual source — makes the entire request
/// unparseable, and QuickBooks answers with one opaque line that names nothing:
///
///     QuickBooks found an error when parsing the provided XML text stream.
///
/// Because the request never reaches interpretation, no reference, field or line is reported,
/// so the row looks structurally fine in the database while failing on every single retry.
/// Dropping the offending characters keeps the readable text and lets the transaction through,
/// which is strictly better than losing it to a byte nobody can see.
///
/// The second half of the same problem is every character ABOVE plain ASCII. The request
/// declares encoding="utf-8", but it never travels as UTF-8: QbSessionService hands it to
/// IRequestProcessor.ProcessRequest, which marshals a .NET string into a COM BSTR — UTF-16 —
/// and the SDK narrows that wide string back to bytes through the Windows ANSI code page. A
/// character in U+0080-U+00FF therefore arrives as ONE byte >= 0x80, which as UTF-8 is a
/// truncated multi-byte sequence, and the stream is rejected with the same opaque line. Writing
/// those characters as numeric references ("&amp;#241;") keeps the serialized request pure
/// ASCII, so every byte survives the narrowing whatever code page is configured, and QuickBooks
/// decodes the reference back into the real character — the memo is stored correctly rather
/// than mangled or dropped. An "n with a tilde" in a payee name and a non-breaking space pasted
/// out of a spreadsheet are what this actually cost in production.
///
/// Kept free of dependencies so it can be source-linked into sync-hub.Tests.
/// </summary>
public static class QbXmlSafeText
{
    // XML 1.0 Char, restricted to the BMP: #x20-#xD7FF and #xE000-#xFFFD, plus tab/LF/CR.
    // #xFFFE and #xFFFF are noncharacters and fall outside the production on purpose.
    private const char LastBeforeSurrogates = (char)0xD7FF;
    private const char FirstAfterSurrogates = (char)0xE000;
    private const char LastLegal = (char)0xFFFD;

    // The last character that narrows to a single byte identically under every code page the
    // SDK might pick. Everything past it has to leave as a numeric reference.
    private const char LastAscii = (char)0x7F;

    /// <summary>
    /// Strip characters XML 1.0 forbids, escape the markup characters, then reduce whatever is
    /// left to pure ASCII by writing non-ASCII as numeric references. Null becomes "".
    /// </summary>
    public static string Escape(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var cleaned = StripIllegal(s);
        var escaped = System.Security.SecurityElement.Escape(cleaned) ?? cleaned;
        return ToAscii(escaped);
    }

    /// <summary>
    /// Replace every character above U+007F with a decimal numeric reference. Runs after markup
    /// escaping, which only ever emits ASCII, so an already-escaped "&amp;amp;" is left alone.
    /// Decimal rather than hex because it is the form every qbXML version has accepted.
    /// Allocates nothing when the input is already ASCII, which is the overwhelming majority.
    /// </summary>
    private static string ToAscii(string s)
    {
        StringBuilder? sb = null;

        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (c <= LastAscii)
            {
                sb?.Append(c);
                continue;
            }

            // First character encoded — copy everything kept so far, then encode this one.
            sb ??= new StringBuilder(s.Length + 8).Append(s, 0, i);

            // StripIllegal has already dropped every lone surrogate, so a high surrogate here
            // is always followed by its low half and the pair is one code point.
            var codePoint = char.IsHighSurrogate(c) ? char.ConvertToUtf32(c, s[++i]) : c;
            sb.Append("&#").Append(codePoint).Append(';');
        }

        return sb?.ToString() ?? s;
    }

    /// <summary>
    /// Remove every character outside the XML 1.0 Char production. Surrogates are only kept as
    /// a well-formed pair: a lone half is a valid .NET char and round-trips through MySQL, but
    /// it is not a valid XML character, so an emoji must survive while a truncated one must not.
    /// Allocates nothing when the input is already clean, which is the overwhelming majority.
    /// </summary>
    private static string StripIllegal(string s)
    {
        StringBuilder? sb = null;

        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            var keep = true;
            var width = 1;

            if (char.IsHighSurrogate(c))
            {
                if (i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) width = 2;
                else keep = false;
            }
            else if (char.IsLowSurrogate(c) || !IsLegal(c))
            {
                keep = false;
            }

            if (keep)
            {
                sb?.Append(s, i, width);
                i += width - 1;
                continue;
            }

            // First character dropped — copy everything kept so far, then skip this one.
            sb ??= new StringBuilder(s.Length).Append(s, 0, i);
        }

        return sb?.ToString() ?? s;
    }

    private static bool IsLegal(char c) =>
        c == '\t' || c == '\n' || c == '\r' ||
        (c >= ' ' && c <= LastBeforeSurrogates) ||
        (c >= FirstAfterSurrogates && c <= LastLegal);
}
