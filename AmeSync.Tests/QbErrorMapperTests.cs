using AmeSync.Qb;

namespace AmeSync.Tests;

public class QbErrorMapperTests
{
    [Fact]
    public void Maps_hresult_80040420_to_operator_message()
    {
        var raw = "Exception from HRESULT: 0x80040420";
        Assert.Equal(QbErrorMapper.AnotherCompanyOpen, QbErrorMapper.Describe(raw));
    }

    [Fact]
    public void Maps_different_company_text_case_insensitively()
    {
        var raw = "The Company Data File specified is a Different Company than the one open.";
        Assert.Equal(QbErrorMapper.AnotherCompanyOpen, QbErrorMapper.Describe(raw));
    }

    [Fact]
    public void Maps_already_open_text()
    {
        var raw = "A company file is already open in QuickBooks.";
        Assert.Equal(QbErrorMapper.AnotherCompanyOpen, QbErrorMapper.Describe(raw));
    }

    [Fact]
    public void Another_file_open_names_the_file_QuickBooks_has_open()
    {
        var raw = "A QuickBooks company data file is already open and it is different from the one requested or there are "
                + "multiple company files open. " + QbSessionService.OpenFileMarker + @"\\SERVER\QB\Other Company.QBW";
        var text = QbErrorMapper.DescribeForConnect(raw, @"Z:\Alona.QBW");
        Assert.Contains(@"\\SERVER\QB\Other Company.QBW", text);
        Assert.Contains(@"Z:\Alona.QBW", text);
        Assert.True(QbErrorMapper.IsAnotherCompanyOpen(raw));
    }

    [Fact]
    public void Connect_message_without_an_open_path_is_the_usual_one()
    {
        var raw = "Exception from HRESULT: 0x80040420";
        Assert.Equal(QbErrorMapper.Describe(raw), QbErrorMapper.DescribeForConnect(raw, @"Z:\Alona.QBW"));
    }

    [Fact]
    public void Not_allowed_to_log_in_automatically_says_to_open_QuickBooks_as_Admin()
    {
        // Seen 2026-10-07 when Connect to QuickBooks ran with QuickBooks closed, before AME Inventory was ever allowed.
        var raw = "This application is not allowed to log into this QuickBooks company data file automatically. "
                + "The QuickBooks administrator can grant permission for an automatic login through the Integrated Application preferences.";
        var text = QbErrorMapper.Describe(raw);
        Assert.StartsWith("QuickBooks has not allowed AME Inventory", text);
        Assert.Contains("as Admin", text);
        Assert.False(QbErrorMapper.IsAnotherCompanyOpen(raw));
    }

    [Fact]
    public void Components_not_installed_is_explained_as_QuickBooks_out_of_memory()
    {
        var d = QbErrorMapper.Describe("qbXML components have not been installed.");
        Assert.StartsWith("QuickBooks on this PC is out of memory. Close QuickBooks completely and open it again", d);
        Assert.EndsWith("QuickBooks said: qbXML components have not been installed.", d);
    }

    [Fact]
    public void Unknown_errors_pass_through_unchanged()
    {
        var raw = "QBXMLRP2 not registered — QuickBooks not installed?";
        Assert.Equal(raw, QbErrorMapper.Describe(raw));
    }

    [Theory]
    [InlineData("This application has not accessed this QuickBooks company data file before. Only the QuickBooks administrator can grant an application permission to access a QuickBooks company data file for the first time.", "Yes, always")]
    [InlineData("This application does not have permission to access this QuickBooks company data file. The QuickBooks administrator can grant access permission through the Integrated Application preferences.", "Integrated Applications")]
    [InlineData("The QuickBooks user has denied access.", "Integrated Applications")]
    [InlineData("A modal dialog box is showing in the QuickBooks user interface. Your application cannot access QuickBooks until the user dismisses the dialog box.", "dialog")]
    [InlineData("Could not start QuickBooks.", "Open QuickBooks")]
    public void Authorization_and_startup_errors_say_what_to_do_and_keep_the_raw_text(string raw, string hint)
    {
        var d = QbErrorMapper.Describe(raw);
        Assert.Contains(hint, d);
        Assert.Contains(raw, d);
    }

    [Fact]
    public void Authorization_errors_are_never_waited_on_as_a_company_switch()
    {
        Assert.False(QbErrorMapper.IsAnotherCompanyOpen("This application has not accessed this QuickBooks company data file before."));
        Assert.False(QbErrorMapper.IsAnotherCompanyOpen("This application does not have permission to access this QuickBooks company data file."));
    }

    [Fact]
    public void Null_or_blank_returns_empty_string()
    {
        Assert.Equal("", QbErrorMapper.Describe(null));
        Assert.Equal("", QbErrorMapper.Describe("   "));
    }

    // The session opener waits for a company-file switch on exactly this predicate, so a
    // false positive would make it wait out an error that no wait can fix.
    [Fact]
    public void IsAnotherCompanyOpen_is_true_for_every_known_marker()
    {
        Assert.True(QbErrorMapper.IsAnotherCompanyOpen("Exception from HRESULT: 0x80040420"));
        Assert.True(QbErrorMapper.IsAnotherCompanyOpen("The Company Data File specified is a Different Company than the one open."));
        Assert.True(QbErrorMapper.IsAnotherCompanyOpen("A company file is already open in QuickBooks."));
    }

    // 3260 on a list pull = the QuickBooks user AME Inventory logs in as may not see that list (seen live on
    // salestaxcode, inventorysite, othername). The operator must change the login user in QuickBooks.
    [Fact]
    public void Status_3260_explains_the_login_user_permission()
    {
        var text = QbErrorMapper.DescribeStatus("3260", "Insufficient permission level to perform this action.");
        Assert.StartsWith("QB 3260: Insufficient permission level", text);
        Assert.Contains("Integrated Applications", text);
        Assert.Contains("Login as", text);
    }

    [Fact]
    public void Other_status_codes_keep_the_plain_wording() =>
        Assert.Equal("QB 3170: boom", QbErrorMapper.DescribeStatus("3170", "boom"));

    [Fact]
    public void Missing_record_tells_which_lists_to_sync() =>
        Assert.StartsWith("QB 3120: boom A vendor, item or site", QbErrorMapper.DescribeStatus("3120", "boom"));

    [Fact]
    public void IsAnotherCompanyOpen_is_false_for_unrelated_and_blank_errors()
    {
        Assert.False(QbErrorMapper.IsAnotherCompanyOpen("QBXMLRP2 not registered — QuickBooks not installed?"));
        Assert.False(QbErrorMapper.IsAnotherCompanyOpen(null));
        Assert.False(QbErrorMapper.IsAnotherCompanyOpen("   "));
    }
}
