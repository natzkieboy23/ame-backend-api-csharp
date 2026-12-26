using AmeSync.Qb;
namespace AmeSync.Bills;
public sealed record BillCheckResult(IReadOnlyList<string> Problems, IReadOnlyList<string> Warnings);
public static class BillCheck
{
    public static BillCheckResult Run(PendingBill b)
    {
        List<string> problems = [.. b.References.Problems], warnings = [.. b.References.Warnings];
        if (Blank(b.Bill.VendorRef_ListID) && Blank(b.Bill.VendorRef_FullName)) problems.Add("No vendor.");
        if (b.Lines.Count == 0) problems.Add("No line items.");
        for (var i = 0; i < b.Lines.Count; i++)
        {
            var line = b.Lines[i];
            if (Blank(line.ItemRef_ListID) && Blank(line.ItemRef_FullName)) problems.Add($"Line {i + 1} has no item.");
            if (QbXml.ParseDec(line.Cost) is null) warnings.Add($"Line {i + 1} has no valid cost. QuickBooks will use its own.");
            if (!line.HasSite) warnings.Add($"Line {i + 1} has no inventory site. Its stock may not be added to the right site.");
        }
        return new(problems, warnings);
    }
    private static bool Blank(string? s) => string.IsNullOrWhiteSpace(s);
}
