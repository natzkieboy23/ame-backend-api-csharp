using System.Globalization;
using System.Xml.Linq;

namespace AmeSync.Qb;

/// <summary>
/// QuickBooks Enterprise 12.0 (2012) speaks qbXML up to 11.0. Asking the host instead of
/// hard-coding lets an older install pick its own maximum; the cap keeps request shapes inside
/// what this code was verified against.
/// </summary>
public static class QbVersion
{
    public const string Cap = "11.0";
    public const string Fallback = "10.0";
    /// <summary>
    /// The version probe. 2.0, not 1.0: QuickBooks Enterprise 2012 lists 1.0 as supported but
    /// rejects a 1.0 header with "error when parsing the provided XML text stream" (seen live).
    /// </summary>
    public static readonly string HostQueryXml = HostQueryFor("2.0");

    public static string HostQueryFor(string version) =>
        $"<?xml version=\"1.0\" encoding=\"utf-8\"?><?qbxml version=\"{version}\"?>" +
        "<QBXML><QBXMLMsgsRq onError=\"continueOnError\"><HostQueryRq/></QBXMLMsgsRq></QBXML>";

    public static string Pick(string? hostQueryResponse)
    {
        try
        {
            var cap = decimal.Parse(Cap, CultureInfo.InvariantCulture);
            var best = XDocument.Parse(hostQueryResponse ?? "")
                .Descendants("SupportedQBXMLVersion")
                .Select(v => decimal.TryParse(v.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : 0m)
                .Where(d => d > 0 && d <= cap)
                .DefaultIfEmpty(0m).Max();
            return best == 0 ? Fallback : best.ToString("0.0", CultureInfo.InvariantCulture);
        }
        catch { return Fallback; }
    }
}
