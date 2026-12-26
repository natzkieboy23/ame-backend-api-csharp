using AmeSync.Bills;
namespace AmeSync.Transfers;
public static class TransferCheck
{
    public static BillCheckResult Run(PendingTransfer t)
    {
        List<string> problems = [.. t.References.Problems], warnings = [.. t.References.Warnings];
        var h = t.Transfer;
        var noFrom = Blank(h.FromSite_ListID) && Blank(h.FromSite_FullName);
        var noTo = Blank(h.ToSite_ListID) && Blank(h.ToSite_FullName);
        if (noFrom) problems.Add("No From site.");
        if (noTo) problems.Add("No To site.");
        if (Same(h.FromSite_ListID, h.ToSite_ListID) || Same(h.FromSite_FullName, h.ToSite_FullName))
            problems.Add("The From and To sites are the same.");
        if (t.Lines.Count == 0) problems.Add("No items.");
        for (var i = 0; i < t.Lines.Count; i++)
        {
            var line = t.Lines[i];
            if (Blank(line.ItemRef_ListID) && Blank(line.ItemRef_FullName)) problems.Add($"Line {i + 1} has no item.");
            if (line.Quantity is not > 0) problems.Add($"Line {i + 1} needs a quantity above zero.");
            else if (line.OnHand < line.Quantity)
                warnings.Add($"Line {i + 1} moves {line.Quantity:0.######}, but the From site had {line.OnHand:0.######} at the last Item sites sync. Its stock may become negative.");
        }
        if (TransferXml.RefIsTooLong(h.RefNumber))
            warnings.Add($"QuickBooks allows {TransferXml.MaxRefNumber} characters in a reference number. \"{h.RefNumber}\" will be written in the memo instead.");
        return new(problems, warnings);
    }
    private static bool Blank(string? s) => string.IsNullOrWhiteSpace(s);
    private static bool Same(string? a, string? b) => !Blank(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
