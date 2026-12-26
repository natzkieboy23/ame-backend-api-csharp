using System.Globalization;

namespace AmeSync.Ui;

public static class RelativeTime
{
    public static string Format(DateTime? then, DateTime now)
    {
        if (then is not DateTime t) return "Never";
        var age = now - t;
        if (age < TimeSpan.FromMinutes(1)) return "Just now";
        if (age < TimeSpan.FromHours(1)) return $"{(int)age.TotalMinutes} min ago";
        if (age < TimeSpan.FromDays(1)) return $"{(int)age.TotalHours} h ago";
        return t.ToString("MMM d, HH:mm", CultureInfo.InvariantCulture);
    }

    public static string FormatNext(DateTime? next, DateTime now)
    {
        if (next is not DateTime n) return "Manual only";
        if (n <= now) return "Due now";
        var wait = n - now;
        if (wait < TimeSpan.FromHours(1)) return $"in {Math.Max(1, (int)Math.Ceiling(wait.TotalMinutes))} min";
        if (n.Date == now.Date) return $"today {n:HH:mm}";
        return n.ToString("MMM d, HH:mm", CultureInfo.InvariantCulture);
    }
}
