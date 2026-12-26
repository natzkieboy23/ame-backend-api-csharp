using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace AmeSync.Qb;

/// <summary>
/// Read-only snapshot of the QuickBooks processes on this machine, written to the log around
/// session teardown and company-file switches.
///
/// It exists to settle one question the log could not answer: when QuickBooks keeps a company
/// file after EndSession, is it because we still hold a COM reference, or because QuickBooks
/// itself will not exit? The answer decides the fix, so it is measured rather than assumed.
///
/// The window inventory matters specifically because QbProcessGate's graceful close only posts
/// WM_CLOSE to <see cref="Process.MainWindowHandle"/>, and a QuickBooks started by the SDK with
/// localQBD has no main window. If such an instance still owns hidden top-level windows, a
/// graceful close can be made to work; if it owns none, WM_CLOSE has nothing to target.
///
/// This class NEVER posts a message or terminates anything — it only reads.
/// Deliberately not source-linked into sync-hub.Tests: it is user32 P/Invoke, Windows-only.
/// </summary>
public static class QbDiagnostics
{
    private static readonly string[] ProcessNames = ["QBW32", "QBW"];

    /// <summary>
    /// One line describing every QuickBooks process, or "none running". Never throws — a
    /// diagnostic must not be able to break the sync path it is observing.
    /// </summary>
    public static string Describe()
    {
        try
        {
            var parts = new List<string>();

            foreach (var name in ProcessNames)
            {
                Process[] found;
                try { found = Process.GetProcessesByName(name); }
                catch (Exception) { continue; }

                try
                {
                    foreach (var p in found) parts.Add(DescribeOne(p));
                }
                finally
                {
                    foreach (var p in found) p.Dispose();
                }
            }

            return parts.Count == 0 ? "none running" : string.Join(" | ", parts);
        }
        catch (Exception ex)
        {
            return $"probe failed: {ex.Message}";
        }
    }

    private static string DescribeOne(Process p)
    {
        var sb = new StringBuilder();
        sb.Append(p.ProcessName).Append(" pid=").Append(p.Id);

        try { sb.Append(" started=").Append(p.StartTime.ToString("HH:mm:ss")); }
        catch (Exception) { sb.Append(" started=?"); }

        try { sb.Append(" responding=").Append(p.Responding); }
        catch (Exception) { sb.Append(" responding=?"); }

        // An SDK caller can only reach a QuickBooks in the same Windows session at the same
        // elevation. Otherwise the SDK starts a hidden second QuickBooks and the connect hangs.
        try { sb.Append(" session=").Append(p.SessionId); }
        catch (Exception) { sb.Append(" session=?"); }
        sb.Append(" elevated=").Append(Elevation(p.Id));

        try { sb.Append(" mainWindow=").Append(p.MainWindowHandle == IntPtr.Zero ? "none" : "yes"); }
        catch (Exception) { sb.Append(" mainWindow=?"); }

        var windows = QbWindowControl.TopLevelWindows(p.Id);
        sb.Append(" topLevelWindows=").Append(windows.Count);
        sb.Append(" visible=").Append(windows.Count(w => w.Visible));

        // Titles are what tell an operator's QuickBooks apart from an SDK-launched one, and a
        // modal dialog title explains a process that will not exit.
        var titled = windows.Where(w => !string.IsNullOrWhiteSpace(w.Title)).Take(4).Select(w => w.Title);
        var joined = string.Join(", ", titled);
        if (joined.Length > 0) sb.Append(" titles=[").Append(joined).Append(']');

        return sb.ToString();
    }

    /// <summary>
    /// True when a QuickBooks with a window is running: one a person opened. Unlike a QuickBooks the SDK
    /// started in the background, it does not exit by itself, so waiting for it to release a file is pointless.
    /// </summary>
    public static bool AnyVisibleQuickBooks()
    {
        foreach (var name in ProcessNames)
        {
            Process[] found;
            try { found = Process.GetProcessesByName(name); }
            catch (Exception) { continue; }
            try
            {
                if (found.Any(p => { try { return p.MainWindowHandle != IntPtr.Zero; } catch (Exception) { return false; } }))
                    return true;
            }
            finally
            {
                foreach (var p in found) p.Dispose();
            }
        }
        return false;
    }

    /// <summary>AME Inventory itself, to compare with the QuickBooks processes from <see cref="Describe"/>.</summary>
    public static string DescribeSelf()
    {
        try
        {
            using var me = Process.GetCurrentProcess();
            return $"AME Inventory pid={me.Id} session={me.SessionId} elevated={(Environment.IsPrivilegedProcess ? "yes" : "no")} " +
                   $"user={Environment.UserDomainName}\\{Environment.UserName}";
        }
        catch (Exception ex)
        {
            return $"probe failed: {ex.Message}";
        }
    }

    /// <summary>
    /// "yes", "no", or "denied". A non-elevated process may not read the token of an elevated one
    /// (or of another user's), so "denied" seen from a non-elevated AME Inventory means QuickBooks
    /// runs as administrator or as another user.
    /// </summary>
    private static string Elevation(int pid)
    {
        var process = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (process == IntPtr.Zero) return "denied";
        try
        {
            if (!OpenProcessToken(process, TokenQuery, out var token)) return "denied";
            try
            {
                return GetTokenInformation(token, TokenElevation, out var elevated, sizeof(int), out _)
                    ? (elevated != 0 ? "yes" : "no")
                    : "?";
            }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(process); }
    }

    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint TokenQuery = 0x0008;
    private const int TokenElevation = 20;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(IntPtr token, int infoClass, out int info, int length, out int returned);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
}
