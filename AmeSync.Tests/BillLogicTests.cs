using AmeSync.Bills;
namespace AmeSync.Tests;

public class BillLogicTests
{
    internal static PendingBill Bill(string id = "B1", string? vendor = "V1", LineRow? line = null) =>
        new(new BillSummary { TxnID = id, VendorRef_ListID = vendor, Status = "ADD" },
            [line ?? new LineRow { ItemRef_ListID = "I1", Quantity = 2, Cost = "10.5", InventorySiteRef_ListID = "S1", InventorySiteRef_FullName = "Warehouse" }]);

    private static string Rs(string attrs, string body = "") =>
        $"<QBXML><QBXMLMsgsRs><BillAddRs {attrs}>{body}</BillAddRs></QBXMLMsgsRs></QBXML>";
    private const string Ret = "<BillRet><TxnID>QB-1</TxnID></BillRet>";

    [Fact] public void Good_bill_has_no_problems()
    {
        var c = BillCheck.Run(Bill());
        Assert.Empty(c.Problems); Assert.Empty(c.Warnings); Assert.Equal(21m, Bill().Total);
    }
    [Fact] public void Missing_vendor_blocks() => Assert.Single(BillCheck.Run(Bill(vendor: null)).Problems);
    [Fact] public void Missing_lines_block() =>
        Assert.Single(BillCheck.Run(new(new BillSummary { VendorRef_ListID = "V" }, [])).Problems);
    [Fact] public void Missing_item_blocks() =>
        Assert.Single(BillCheck.Run(Bill(line: new LineRow { Quantity = 1, Cost = "1" })).Problems);
    [Fact] public void Missing_site_only_warns()
    {
        var c = BillCheck.Run(Bill(line: new LineRow { ItemRef_ListID = "I", Cost = "1" }));
        Assert.Empty(c.Problems); Assert.Single(c.Warnings);
    }

    private static System.Xml.Linq.XElement SentLine(LineRow? line = null) =>
        System.Xml.Linq.XDocument.Parse(BillXml.Build(Bill(line: line), "11.0")).Descendants("ItemLineAdd").Single();

    [Fact] public void Site_is_sent_right_after_the_item()
    {
        var line = SentLine();
        Assert.Equal(["ItemRef", "InventorySiteRef", "Quantity", "Cost"], line.Elements().Select(e => e.Name.LocalName));
        Assert.Equal("S1", line.Element("InventorySiteRef")!.Element("ListID")!.Value);
    }
    [Fact] public void Site_without_an_id_is_sent_by_name() =>
        Assert.Equal("Main", SentLine(new() { ItemRef_ListID = "I", InventorySiteRef_FullName = "Main" }).Element("InventorySiteRef")!.Element("FullName")!.Value);
    [Fact] public void No_site_sends_no_site_element() =>
        Assert.Null(SentLine(new() { ItemRef_ListID = "I" }).Element("InventorySiteRef"));

    [Theory]
    [InlineData("statusCode=\"0\"", Ret, BillOutcome.Accepted)]
    [InlineData("statusCode=\"530\" statusSeverity=\"Warn\"", Ret, BillOutcome.Accepted)]
    [InlineData("statusCode=\"3140\" statusSeverity=\"Error\"", "", BillOutcome.Rejected)]
    [InlineData("statusCode=\"0\"", "", BillOutcome.Unclear)]
    public void Answer_decides_outcome(string attrs, string body, BillOutcome expected) =>
        Assert.Equal(expected, BillResponse.Parse(Rs(attrs, body)).Outcome);

    [Fact] public void Unreadable_answer_is_unclear() => Assert.Equal(BillOutcome.Unclear, BillResponse.Parse("<oops").Outcome);

    [Fact] public void Non_ascii_is_sent_as_references()
    {
        var bill = Bill(); bill.Bill.Memo = "PEÑA";
        var xml = BillXml.Build(bill, "11.0");
        Assert.Contains("PE&#209;A", xml);
        Assert.All(xml, ch => Assert.True(ch < 128));
    }
}
