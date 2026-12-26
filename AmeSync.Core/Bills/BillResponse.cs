using System.Xml;
using System.Xml.Linq;
using AmeSync.Qb;
namespace AmeSync.Bills;
public enum BillOutcome { Accepted, Rejected, Unclear }
public sealed record BillAnswer(BillOutcome Outcome, string? QbTxnId, string Message);
public static class BillResponse
{
    public static BillAnswer Parse(string xml) => Parse(xml, "BillAddRs", "BillRet", "bill");

    /// <param name="answer">The result element, such as BillAddRs.</param>
    /// <param name="record">The saved record inside it, such as BillRet.</param>
    public static BillAnswer Parse(string xml, string answer, string record, string noun)
    {
        XElement? rs;
        try { rs = XDocument.Parse(xml).Descendants(answer).FirstOrDefault(); }
        catch (XmlException ex) { return new(BillOutcome.Unclear, null, $"The answer could not be read: {ex.Message}"); }
        if (rs is null) return new(BillOutcome.Unclear, null, $"The answer had no result for this {noun}.");

        var code = (string?)rs.Attribute("statusCode") ?? "-1";
        var text = (string?)rs.Attribute("statusMessage");
        var id = QbXml.Val(rs, $"{record}/TxnID");
        if (id is not null) return new(BillOutcome.Accepted, id, code == "0" ? "Sent." : $"Sent with a warning. QB {code}: {text}");
        return (string?)rs.Attribute("statusSeverity") == "Error"
            ? new(BillOutcome.Rejected, null, QbErrorMapper.DescribeStatus(code, text))
            : new(BillOutcome.Unclear, null, $"QuickBooks returned no {noun} number. QB {code}: {text}");
    }
}
