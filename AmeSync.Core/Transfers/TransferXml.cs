using System.Globalization;
using System.Text;
using AmeSync.Qb;
namespace AmeSync.Transfers;

/// <summary>
/// Builds the TransferInventoryAdd request. Element order and the 11 character reference limit were read from
/// Intuit's QBFC10 library (qbXML 10.0). QuickBooks rejects a wrong order with a vague parse error.
/// </summary>
public static class TransferXml
{
    public const int MaxRefNumber = 11;
    private const int MaxMemo = 4095;

    public static bool RefIsTooLong(string? reference) => reference?.Trim().Length > MaxRefNumber;

    public static string Build(PendingTransfer t, string version)
    {
        var h = t.Transfer;
        var reference = h.RefNumber?.Trim() ?? "";
        var memo = h.Memo?.Trim() ?? "";
        if (RefIsTooLong(reference))
        {
            memo = memo.Length == 0 ? $"Ref {reference}" : $"Ref {reference}. {memo}";
            reference = "";
        }
        if (memo.Length > MaxMemo) memo = memo[..MaxMemo];

        var sb = new StringBuilder();
        sb.AppendLine("""<?xml version="1.0"?>""");
        sb.AppendLine($"""<?qbxml version="{version}"?>""");
        sb.AppendLine("""<QBXML><QBXMLMsgsRq onError="continueOnError"><TransferInventoryAddRq requestID="1"><TransferInventoryAdd>""");
        if (h.TxnDate is { } date) sb.AppendLine($"<TxnDate>{date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}</TxnDate>");
        if (reference.Length > 0) sb.AppendLine($"<RefNumber>{QbXmlSafeText.Escape(reference)}</RefNumber>");
        Ref(sb, "FromInventorySiteRef", h.FromSite_ListID, h.FromSite_FullName);
        Ref(sb, "ToInventorySiteRef", h.ToSite_ListID, h.ToSite_FullName);
        if (memo.Length > 0) sb.AppendLine($"<Memo>{QbXmlSafeText.Escape(memo)}</Memo>");
        foreach (var line in t.Lines)
        {
            sb.AppendLine("<TransferInventoryLineAdd>");
            Ref(sb, "ItemRef", line.ItemRef_ListID, line.ItemRef_FullName);
            sb.AppendLine($"<QuantityToTransfer>{line.Quantity!.Value.ToString("0.######", CultureInfo.InvariantCulture)}</QuantityToTransfer>");
            sb.AppendLine("</TransferInventoryLineAdd>");
        }
        sb.AppendLine("</TransferInventoryAdd></TransferInventoryAddRq></QBXMLMsgsRq></QBXML>");
        return sb.ToString();
    }

    private static void Ref(StringBuilder sb, string element, string? listId, string? fullName)
    {
        var (tag, value) = string.IsNullOrWhiteSpace(listId) ? ("FullName", fullName) : ("ListID", listId);
        sb.AppendLine($"<{element}><{tag}>{QbXmlSafeText.Escape(value)}</{tag}></{element}>");
    }
}
