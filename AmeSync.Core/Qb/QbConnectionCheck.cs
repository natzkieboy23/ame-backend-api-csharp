using System.Xml.Linq;

namespace AmeSync.Qb;

/// <summary>What QuickBooks reported when the operator clicked Connect to QuickBooks.</summary>
public sealed record QbConnectionInfo(string ProductName, string CompanyName, string FileMode, string QbXmlVersion)
{
    public string Summary =>
        $"Connected to \"{CompanyName}\" in {ProductName} ({FileMode}, qbXML {QbXmlVersion}). AME Inventory is allowed to use this company file.";
}

public sealed record QbCheckResult(bool Ok, string Message, QbConnectionInfo? Info);

/// <summary>
/// Read-only handshake used by Connect to QuickBooks: open a session (which makes QuickBooks ask
/// the administrator to allow AME Inventory the first time), then HostQuery + CompanyQuery.
/// </summary>
public static class QbConnectionCheck
{
    /// <summary>The name QuickBooks shows in its permission dialog and under Integrated Applications.</summary>
    public const string AppName = "AME Inventory";

    public static string CompanyQueryFor(string version) =>
        $"<?xml version=\"1.0\" encoding=\"utf-8\"?><?qbxml version=\"{version}\"?>" +
        "<QBXML><QBXMLMsgsRq onError=\"continueOnError\"><CompanyQueryRq/></QBXMLMsgsRq></QBXML>";

    private const string Unknown = "Unknown";

    public static QbConnectionInfo Parse(string? hostResponse, string? companyResponse)
    {
        var host = TryParse(hostResponse);
        var company = TryParse(companyResponse);
        var mode = Value(host, "QBFileMode") switch
        {
            "SingleUser" => "Single-user",
            "MultiUser" => "Multi-user",
            null => Unknown,
            var other => other,
        };
        return new QbConnectionInfo(
            Value(host, "ProductName") ?? Unknown,
            Value(company, "CompanyName") ?? Unknown,
            mode,
            QbVersion.Pick(hostResponse));
    }

    private static XDocument? TryParse(string? xml)
    {
        if (string.IsNullOrWhiteSpace(xml)) return null;
        try { return XDocument.Parse(xml); }
        catch { return null; }
    }

    private static string? Value(XDocument? doc, string element)
    {
        var v = doc?.Descendants(element).FirstOrDefault()?.Value.Trim();
        return string.IsNullOrEmpty(v) ? null : v;
    }
}
