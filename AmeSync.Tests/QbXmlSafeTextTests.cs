using AmeSync.Qb;

namespace AmeSync.Tests;

/// <summary>
/// Everything QuickBooks rejects at the parser — rather than at the data layer — comes back as
/// the same opaque line: "QuickBooks found an error when parsing the provided XML text stream."
/// No reference is named, because the request never got as far as being interpreted.
///
/// SecurityElement.Escape, which the builder used on its own, handles the five markup
/// characters but passes control characters through untouched, and XML 1.0 forbids all of them
/// except tab, LF and CR. A single stray byte in an operator-typed Memo is therefore enough to
/// make an otherwise perfect CheckAdd unparseable, forever, on every retry.
///
/// Control characters are written as numeric escapes here on purpose — a literal one in the
/// source file is invisible in a diff and survives copy/paste into places it should not.
/// </summary>
public class QbXmlSafeTextTests
{
    [Theory]
    [InlineData("<", "&lt;")]
    [InlineData(">", "&gt;")]
    [InlineData("&", "&amp;")]
    public void Markup_characters_are_still_escaped(string raw, string expected)
    {
        Assert.Equal(expected, QbXmlSafeText.Escape(raw));
    }

    [Fact]
    public void Ordinary_text_is_left_alone()
    {
        Assert.Equal("BB GINGOOG Promo 08/24", QbXmlSafeText.Escape("BB GINGOOG Promo 08/24"));
    }

    [Fact]
    public void Null_becomes_empty()
    {
        Assert.Equal("", QbXmlSafeText.Escape(null));
    }

    // The three whitespace controls are legal XML 1.0 characters and carry meaning in a memo.
    [Theory]
    [InlineData('\t')]
    [InlineData('\n')]
    [InlineData('\r')]
    public void The_legal_whitespace_controls_survive(char c)
    {
        Assert.Equal(c.ToString(), QbXmlSafeText.Escape(c.ToString()));
    }

    // 0x00-0x1F except tab/LF/CR. Any one of them makes the whole request unparseable.
    [Theory]
    [InlineData((char)0x00)]
    [InlineData((char)0x01)]
    [InlineData((char)0x08)]
    [InlineData((char)0x0B)]
    [InlineData((char)0x0C)]
    [InlineData((char)0x1A)]
    [InlineData((char)0x1F)]
    public void An_illegal_control_character_is_dropped(char c)
    {
        Assert.Equal("AB", QbXmlSafeText.Escape($"A{c}B"));
    }

    [Fact]
    public void Several_illegal_controls_in_one_string_are_all_dropped()
    {
        var memo = "Petty" + (char)0x00 + " " + (char)0x0B + "Cash" + (char)0x1F;

        Assert.Equal("Petty Cash", QbXmlSafeText.Escape(memo));
    }

    // Unpaired surrogates are well-formed .NET strings but not well-formed XML characters,
    // and MySQL round-trips them happily, so they can reach here from a branch payload.
    [Fact]
    public void A_lone_high_surrogate_is_dropped()
    {
        Assert.Equal("AB", QbXmlSafeText.Escape("A\uD800B"));
    }

    [Fact]
    public void A_lone_low_surrogate_is_dropped()
    {
        Assert.Equal("AB", QbXmlSafeText.Escape("A\uDC00B"));
    }

    // A real emoji is a valid surrogate PAIR and must not be mistaken for a lone surrogate.
    // It survives as its single code point written as one numeric reference, not as the two
    // surrogate halves — those are not XML characters even when correctly paired.
    [Fact]
    public void A_valid_surrogate_pair_survives_as_one_numeric_reference()
    {
        Assert.Equal("A&#128512;B", QbXmlSafeText.Escape("A\U0001F600B"));
    }

    [Theory]
    [InlineData((char)0xFFFE)]
    [InlineData((char)0xFFFF)]
    public void The_noncharacters_at_the_end_of_the_bmp_are_dropped(char c)
    {
        Assert.Equal("AB", QbXmlSafeText.Escape($"A{c}B"));
    }

    // Escaping must not be applied twice — an already-escaped ampersand would become
    // &amp;amp; and silently corrupt the memo QuickBooks stores.
    [Fact]
    public void Escaping_happens_exactly_once()
    {
        Assert.Equal("&amp;", QbXmlSafeText.Escape("&"));
    }

    // The whole point: a memo QuickBooks would have refused to parse becomes one it accepts,
    // with the readable text preserved rather than the transaction being dropped.
    [Fact]
    public void A_memo_carrying_a_control_character_survives_as_readable_text()
    {
        Assert.Equal("Promo &amp; incentive", QbXmlSafeText.Escape("Promo &" + (char)0x0B + " incentive"));
    }

    // ── Everything above U+007F leaves as a numeric reference ─────────────────────
    //
    // The request declares encoding="utf-8", but it is handed to the SDK as a COM BSTR —
    // a UTF-16 string — by IRequestProcessor.ProcessRequest. The SDK narrows that wide
    // string to bytes through the Windows ANSI code page, so a character in U+0080-U+00FF
    // arrives as ONE byte >= 0x80. Read back as UTF-8 that byte is a truncated multi-byte
    // sequence, and the stream is rejected before any qbXML is interpreted — which is why
    // the failure names no field, no reference and no line, and why it repeats forever.
    //
    // Writing the character as "&#241;" keeps the serialized request pure ASCII. Every byte
    // then survives the narrowing unchanged whatever code page is in play, and QuickBooks
    // decodes the reference back into the real character, so the memo is stored correctly
    // rather than mangled or dropped.
    //
    // These are the two characters actually found in the checks stuck in production.

    [Fact]
    public void A_latin_letter_with_a_tilde_leaves_as_a_numeric_reference()
    {
        Assert.Equal("Caba&#241;as", QbXmlSafeText.Escape("Cabañas"));
    }

    [Fact]
    public void A_non_breaking_space_leaves_as_a_numeric_reference()
    {
        Assert.Equal("SEASON 4-&#160;1ST WEEKLY DRAW", QbXmlSafeText.Escape("SEASON 4- 1ST WEEKLY DRAW"));
    }

    [Fact]
    public void The_peso_sign_leaves_as_a_numeric_reference()
    {
        Assert.Equal("&#8369;12,000.00", QbXmlSafeText.Escape("₱12,000.00"));
    }

    // The boundary: U+007F is the last character that can be narrowed to a single ASCII byte
    // safely, so it stays literal; U+0080 is the first that cannot.
    [Fact]
    public void The_last_ascii_character_stays_literal()
    {
        Assert.Equal("AB", QbXmlSafeText.Escape("AB"));
    }

    [Fact]
    public void The_first_non_ascii_character_leaves_as_a_numeric_reference()
    {
        Assert.Equal("A&#128;B", QbXmlSafeText.Escape("AB"));
    }

    // Ordinary ASCII must not pay for this — the overwhelming majority of memos are ASCII.
    [Fact]
    public void Plain_ascii_is_returned_unchanged()
    {
        const string memo = "8/12/2026 Ms. Jun Ria Aguelo (DMC Office-Thrives) @58.15";

        Assert.Equal(memo, QbXmlSafeText.Escape(memo));
    }

    // Markup escaping runs first, so its output ("&#38;" would be wrong here) must not then be
    // re-encoded: the ampersand SecurityElement.Escape produces is ASCII and stays as it is.
    [Fact]
    public void Markup_escaping_and_numeric_references_compose()
    {
        Assert.Equal("Caba&#241;as &amp; Co", QbXmlSafeText.Escape("Cabañas & Co"));
    }

    // A dropped illegal control must not leave a numeric reference behind for the character
    // that XML forbids outright — those are removed, not encoded.
    [Fact]
    public void An_illegal_control_is_still_dropped_not_encoded()
    {
        Assert.Equal("Caba&#241;as", QbXmlSafeText.Escape("Cabañas" + (char)0x0B));
    }
}
