using System.Globalization;
using System.Xml.Linq;
namespace AmeSync.Qb;

internal static class QbXml
{
    public static string? Val(XElement el, string path)
    {
        XElement? cur = el;
        foreach (var part in path.Split('/')) cur = cur?.Element(part);
        return string.IsNullOrWhiteSpace(cur?.Value) ? null : cur.Value.Trim();
    }
    public static DateTime? ParseDt(string? s) => DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    public static decimal? ParseDec(string? s) => decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : null;
}
