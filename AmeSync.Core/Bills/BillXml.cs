using System.Text;
using AmeSync.Qb;

namespace AmeSync.Bills;

/// <summary>Builds the BillAdd request. Element order matters: QuickBooks rejects a wrong order with a vague parse error.</summary>
public static class BillXml
{
    public static string Build(PendingBill bill, string version)
    {
        var sb = new StringBuilder();
        sb.AppendLine("""<?xml version="1.0"?>""");
        sb.AppendLine($"""<?qbxml version="{version}"?>""");
        sb.AppendLine("""<QBXML>""");
        sb.AppendLine("""  <QBXMLMsgsRq onError="continueOnError">""");
        AppendBillAddRq(sb, bill.Bill, bill.Lines, 1);
        sb.AppendLine("""  </QBXMLMsgsRq>""");
        sb.AppendLine("""</QBXML>""");
        return sb.ToString();
    }

    private static void AppendBillAddRq(
        StringBuilder sb,
        BillSummary bill,
        IReadOnlyList<LineRow> lines,
        int requestId)
    {
        sb.AppendLine($"""    <BillAddRq requestID="{requestId}">""");
        sb.AppendLine("""      <BillAdd>""");

        if (!string.IsNullOrWhiteSpace(bill.VendorRef_ListID))
        {
            sb.AppendLine("""        <VendorRef>""");
            sb.AppendLine($"""          <ListID>{QbXmlSafeText.Escape(bill.VendorRef_ListID)}</ListID>""");
            sb.AppendLine("""        </VendorRef>""");
        }
        else if (!string.IsNullOrWhiteSpace(bill.VendorRef_FullName))
        {
            sb.AppendLine("""        <VendorRef>""");
            sb.AppendLine($"""          <FullName>{QbXmlSafeText.Escape(bill.VendorRef_FullName)}</FullName>""");
            sb.AppendLine("""        </VendorRef>""");
        }

        if (!string.IsNullOrWhiteSpace(bill.APAccountRef_ListID))
        {
            sb.AppendLine("""        <APAccountRef>""");
            sb.AppendLine($"""          <ListID>{QbXmlSafeText.Escape(bill.APAccountRef_ListID)}</ListID>""");
            sb.AppendLine("""        </APAccountRef>""");
        }

        if (bill.TxnDate.HasValue)
            sb.AppendLine($"""        <TxnDate>{bill.TxnDate.Value:yyyy-MM-dd}</TxnDate>""");

        if (bill.DueDate.HasValue)
            sb.AppendLine($"""        <DueDate>{bill.DueDate.Value:yyyy-MM-dd}</DueDate>""");

        if (!string.IsNullOrWhiteSpace(bill.RefNumber))
            sb.AppendLine($"""        <RefNumber>{QbXmlSafeText.Escape(bill.RefNumber)}</RefNumber>""");

        if (!string.IsNullOrWhiteSpace(bill.TermsRef_ListID))
        {
            sb.AppendLine("""        <TermsRef>""");
            sb.AppendLine($"""          <ListID>{QbXmlSafeText.Escape(bill.TermsRef_ListID)}</ListID>""");
            sb.AppendLine("""        </TermsRef>""");
        }

        if (!string.IsNullOrWhiteSpace(bill.Memo))
            sb.AppendLine($"""        <Memo>{QbXmlSafeText.Escape(bill.Memo)}</Memo>""");

        foreach (var line in lines)
        {
            sb.AppendLine("""        <ItemLineAdd>""");

            if (!string.IsNullOrWhiteSpace(line.ItemRef_ListID))
            {
                sb.AppendLine("""          <ItemRef>""");
                sb.AppendLine($"""            <ListID>{QbXmlSafeText.Escape(line.ItemRef_ListID)}</ListID>""");
                sb.AppendLine("""          </ItemRef>""");
            }
            else if (!string.IsNullOrWhiteSpace(line.ItemRef_FullName))
            {
                sb.AppendLine("""          <ItemRef>""");
                sb.AppendLine($"""            <FullName>{QbXmlSafeText.Escape(line.ItemRef_FullName)}</FullName>""");
                sb.AppendLine("""          </ItemRef>""");
            }

            // Without a site QuickBooks does not put the stock where it was received.
            if (line.HasSite)
            {
                var (tag, value) = string.IsNullOrWhiteSpace(line.InventorySiteRef_ListID)
                    ? ("FullName", line.InventorySiteRef_FullName) : ("ListID", line.InventorySiteRef_ListID);
                sb.AppendLine("""          <InventorySiteRef>""");
                sb.AppendLine($"""            <{tag}>{QbXmlSafeText.Escape(value)}</{tag}>""");
                sb.AppendLine("""          </InventorySiteRef>""");
            }

            if (!string.IsNullOrWhiteSpace(line.Description))
                sb.AppendLine($"""          <Desc>{QbXmlSafeText.Escape(line.Description)}</Desc>""");

            if (line.Quantity.HasValue)
                sb.AppendLine($"""          <Quantity>{line.Quantity.Value.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture)}</Quantity>""");

            // Use the unit resolved from the item's own UOM set (via GetLinesAsync COALESCE join).
            // OverrideUOMSetRef is not valid in BillAdd > ItemLineAdd (causes QB parse error).
            if (!string.IsNullOrWhiteSpace(line.UnitOfMeasure))
                sb.AppendLine($"""          <UnitOfMeasure>{QbXmlSafeText.Escape(line.UnitOfMeasure)}</UnitOfMeasure>""");

            // Amount is omitted — QB computes it from Quantity × Cost automatically
            if (!string.IsNullOrWhiteSpace(line.Cost) &&
                decimal.TryParse(line.Cost, System.Globalization.NumberStyles.Any,
                                 System.Globalization.CultureInfo.InvariantCulture, out var costVal))
                sb.AppendLine($"""          <Cost>{costVal.ToString(System.Globalization.CultureInfo.InvariantCulture)}</Cost>""");

            if (!string.IsNullOrWhiteSpace(line.ClassRef_ListID))
            {
                sb.AppendLine("""          <ClassRef>""");
                sb.AppendLine($"""            <ListID>{QbXmlSafeText.Escape(line.ClassRef_ListID)}</ListID>""");
                sb.AppendLine("""          </ClassRef>""");
            }

            if (!string.IsNullOrWhiteSpace(line.SerialNumber))
                sb.AppendLine($"""          <SerialNumber>{QbXmlSafeText.Escape(line.SerialNumber)}</SerialNumber>""");

            if (!string.IsNullOrWhiteSpace(line.LotNumber))
                sb.AppendLine($"""          <LotNumber>{QbXmlSafeText.Escape(line.LotNumber)}</LotNumber>""");

            sb.AppendLine("""        </ItemLineAdd>""");
        }

        sb.AppendLine("""      </BillAdd>""");
        sb.AppendLine("""    </BillAddRq>""");
    }
}
