using AmeSync.Config;
using AmeSync.Qb;

namespace AmeSync.Tests;

public class QbConnectionCheckTests
{
    private const string Host =
        "<?xml version=\"1.0\" ?><QBXML><QBXMLMsgsRs><HostQueryRs statusCode=\"0\" statusSeverity=\"Info\" statusMessage=\"Status OK\"><HostRet>" +
        "<ProductName>QuickBooks Enterprise Solutions: Wholesale Edition 12.0</ProductName><MajorVersion>22</MajorVersion><MinorVersion>0</MinorVersion>" +
        "<Country>US</Country><SupportedQBXMLVersion>1.0</SupportedQBXMLVersion><SupportedQBXMLVersion>10.0</SupportedQBXMLVersion>" +
        "<SupportedQBXMLVersion>11.0</SupportedQBXMLVersion><IsAutomaticLogin>false</IsAutomaticLogin><QBFileMode>MultiUser</QBFileMode>" +
        "</HostRet></HostQueryRs></QBXMLMsgsRs></QBXML>";

    private const string Company =
        "<?xml version=\"1.0\" ?><QBXML><QBXMLMsgsRs><CompanyQueryRs statusCode=\"0\" statusSeverity=\"Info\" statusMessage=\"Status OK\"><CompanyRet>" +
        "<IsSampleCompany>false</IsSampleCompany><CompanyName>Alona Marietta Enterprises</CompanyName><LegalCompanyName>AME Inc.</LegalCompanyName>" +
        "</CompanyRet></CompanyQueryRs></QBXMLMsgsRs></QBXML>";

    [Fact]
    public void Reads_product_company_file_mode_and_qbxml_version()
    {
        var info = QbConnectionCheck.Parse(Host, Company);
        Assert.Equal("QuickBooks Enterprise Solutions: Wholesale Edition 12.0", info.ProductName);
        Assert.Equal("Alona Marietta Enterprises", info.CompanyName);
        Assert.Equal("Multi-user", info.FileMode);
        Assert.Equal("11.0", info.QbXmlVersion);
    }

    [Fact]
    public void Missing_parts_read_as_unknown_instead_of_throwing()
    {
        var info = QbConnectionCheck.Parse("<QBXML/>", null);
        Assert.Equal("Unknown", info.ProductName);
        Assert.Equal("Unknown", info.CompanyName);
        Assert.Equal("Unknown", info.FileMode);
        Assert.Equal(QbVersion.Fallback, info.QbXmlVersion);
    }

    [Fact]
    public void Summary_names_everything_the_operator_needs()
    {
        var s = QbConnectionCheck.Parse(Host, Company).Summary;
        Assert.Contains("Alona Marietta Enterprises", s);
        Assert.Contains("Wholesale Edition 12.0", s);
        Assert.Contains("Multi-user", s);
        Assert.Contains("qbXML 11.0", s);
    }

    // Live finding (QB Enterprise 2012): it lists 1.0 as supported yet answers a 1.0 header with
    // "QuickBooks found an error when parsing the provided XML text stream". 2.0 is accepted.
    [Fact]
    public void Version_probe_never_uses_a_qbxml_1_0_header()
    {
        Assert.DoesNotContain("<?qbxml version=\"1.0\"?>", QbVersion.HostQueryXml);
        Assert.Contains("<?qbxml version=\"2.0\"?>", QbVersion.HostQueryXml);
    }

    [Fact]
    public void Follow_up_queries_use_the_picked_version()
    {
        Assert.Contains("<?qbxml version=\"11.0\"?>", QbVersion.HostQueryFor("11.0"));
        Assert.Contains("<HostQueryRq/>", QbVersion.HostQueryFor("11.0"));
        Assert.Contains("<?qbxml version=\"10.0\"?>", QbConnectionCheck.CompanyQueryFor("10.0"));
        Assert.Contains("<CompanyQueryRq/>", QbConnectionCheck.CompanyQueryFor("10.0"));
    }

    [Fact]
    public void The_app_introduces_itself_to_QuickBooks_as_AME_Inventory() =>
        Assert.Equal("AME Inventory", QbConnectionCheck.AppName);
}
