using System.Xml.Linq;
namespace AmeSync.Qb;

public static class QbResponse
{
    public static XElement Read(string xml, string element)
    {
        var rs = XDocument.Parse(xml).Descendants(element).FirstOrDefault()
            ?? throw new QbException($"{element} was not found in the QuickBooks answer.");
        var code = (string?)rs.Attribute("statusCode") ?? "-1";
        if (code is "0" or "1") return rs;                                  // 1 = nothing found
        if ((string?)rs.Attribute("statusSeverity") == "Warn") return rs;   // rows are still valid
        throw new QbException(QbErrorMapper.DescribeStatus(code, (string?)rs.Attribute("statusMessage")), refused: true);
    }
}
