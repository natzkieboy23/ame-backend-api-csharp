using System.Runtime.InteropServices;
using System.Text;

namespace AmeSync.Qb;

/// <summary>
/// QuickBooks compares company file paths as text: Z:\Company.QBW and \\SERVER\QB\Company.QBW are
/// "a different file" to it even when Z: is mapped to \\SERVER\QB. This tells whether two paths are
/// the same file by turning mapped drive letters into their network path first.
/// </summary>
public static class QbFilePath
{
    public static bool SameFile(string? a, string? b) => SameFile(a, b, NetworkShareOf);

    /// <param name="driveToShare">"Z:" → "\\SERVER\QB", or null for a local drive.</param>
    public static bool SameFile(string? a, string? b, Func<string, string?> driveToShare)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        return string.Equals(Normalize(a, driveToShare), Normalize(b, driveToShare), StringComparison.OrdinalIgnoreCase);
    }

    private static string Normalize(string path, Func<string, string?> driveToShare)
    {
        path = path.Trim().Replace('/', '\\');
        if (path.Length >= 2 && path[1] == ':' && char.IsLetter(path[0]))
        {
            var share = driveToShare(path[..2].ToUpperInvariant());
            if (!string.IsNullOrEmpty(share)) path = share.TrimEnd('\\') + path[2..];
        }
        return path.TrimEnd('\\');
    }

    /// <summary>The network path a mapped drive letter points to, or null for a local or unknown drive.</summary>
    private static string? NetworkShareOf(string drive)
    {
        try
        {
            var buffer = new StringBuilder(512);
            var length = buffer.Capacity;
            return WNetGetConnection(drive, buffer, ref length) == 0 ? buffer.ToString() : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
    private static extern int WNetGetConnection(string localName, StringBuilder remoteName, ref int length);
}
