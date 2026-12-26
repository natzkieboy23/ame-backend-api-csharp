using AmeSync.Qb;
namespace AmeSync.Tests;

public class QbResponseTests
{
    private static string Rs(string attrs, string body = "") =>
        $"<QBXML><QBXMLMsgsRs><VendorQueryRs {attrs}>{body}</VendorQueryRs></QBXMLMsgsRs></QBXML>";

    [Fact] public void Success_returns_rows() =>
        Assert.Single(QbResponse.Read(Rs("statusCode=\"0\"", "<VendorRet/>"), "VendorQueryRs").Elements("VendorRet"));

    [Fact] public void Nothing_found_is_empty_not_an_error() =>
        Assert.Empty(QbResponse.Read(Rs("statusCode=\"1\" statusSeverity=\"Info\""), "VendorQueryRs").Elements());

    [Fact] public void Error_status_throws_with_code()
    {
        var ex = Assert.Throws<QbException>(() =>
            QbResponse.Read(Rs("statusCode=\"3260\" statusSeverity=\"Error\" statusMessage=\"No access\""), "VendorQueryRs"));
        Assert.Contains("3260", ex.Message);
    }

    [Fact] public void Missing_element_throws() =>
        Assert.Throws<QbException>(() => QbResponse.Read("<QBXML/>", "VendorQueryRs"));
}
