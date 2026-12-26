using Serilog;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace AmeSync.Qb;

/// <summary>
/// The two ways to make QuickBooks let go of a company file that it will not release on its own,
/// plus the window enumeration both of them and QbDiagnostics rely on.
///
/// Separate from QbProcessGate because that file is source-linked into sync-hub.Tests, which
/// targets plain net8.0 and must stay free of Windows-only APIs. The escalation ORDER lives
/// there as a pure, tested function; the platform calls live here.
/// </summary>
public static class QbWindowControl
{
    private const uint WM_CLOSE = 0x0010;

    // QBW32.exe = 32-bit QuickBooks Desktop, QBW.exe = 64-bit (2022+).
    private static readonly string[] ProcessNames = ["QBW32", "QBW"];

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder text, int maxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    internal readonly record struct QbWindow(IntPtr Handle, bool Visible, string Title);

    /// <summary>
    /// Asks every QuickBooks window to close, hidden ones included.
    ///
    /// This is the part QbProcessGate cannot do: it posts only to Process.MainWindowHandle, and
    /// a QuickBooks the SDK started with localQBD runs without a main window, so the existing
    /// graceful close is a no-op against exactly the instance that blocks a company switch. A
    /// hidden instance can still own windows — including the modal error box that appears when
    /// it hits a damaged company file, which is what leaves it wedged with nobody able to click
    /// OK. Posting WM_CLOSE to those is what dismisses it.
    ///
    /// PostMessage, not SendMessage: a wedged window must not be able to block this thread.
    /// QuickBooks still performs its own shutdown and closes the .qbw itself — nothing here
    /// terminates anything.
    /// </summary>
    public static void CloseAllWindows()
    {
        ForEachQuickBooks(p =>
        {
            var windows = TopLevelWindows(p.Id);
            foreach (var w in windows) PostMessageW(w.Handle, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            Log.Information("[QB] asked pid {Pid} to close ({Count} window(s))", p.Id, windows.Count);
        });
    }

    /// <summary>
    /// Terminates QuickBooks instances that no person is using, and only those.
    ///
    /// The guard is a visible top-level window. A QuickBooks somebody is working in has one; the
    /// headless instance the SDK started for us does not. Killing the operator's session would
    /// discard their unsaved work, so a visible window is refused outright and logged — the
    /// company simply retries next rotation, which is the old behaviour.
    ///
    /// This is still TerminateProcess against a process holding a .qbw open, and QuickBooks may
    /// report the file as not shut down properly afterwards. It is the last rung of the ladder
    /// in QbProcessGate.EnsureReleasedAsync for that reason, reached only after minutes of
    /// waiting and an ignored close request.
    /// </summary>
    public static void ForceCloseHeadless()
    {
        ForEachQuickBooks(p =>
        {
            var windows = TopLevelWindows(p.Id);
            if (windows.Any(w => w.Visible))
            {
                Log.Warning("[QB] NOT terminating pid {Pid}: it has a visible window, so somebody is using it", p.Id);
                return;
            }

            try
            {
                Log.Warning("[QB] terminating headless QuickBooks pid {Pid} — it ignored the close request", p.Id);
                p.Kill();
                p.WaitForExit(10_000);
            }
            catch (Exception ex)
            {
                Log.Error("[QB] could not terminate pid {Pid}: {Err}", p.Id, ex.Message);
            }
        });
    }

    private static void ForEachQuickBooks(Action<Process> action)
    {
        foreach (var name in ProcessNames)
        {
            Process[] found;
            try { found = Process.GetProcessesByName(name); }
            catch (Exception) { continue; }

            try
            {
                foreach (var p in found)
                {
                    try { action(p); }
                    catch (Exception ex) { Log.Warning("[QB] {Name} pid {Pid}: {Err}", name, p.Id, ex.Message); }
                }
            }
            finally
            {
                foreach (var p in found) p.Dispose();
            }
        }
    }

    /// <summary>
    /// Every top-level window owned by a process, visible or not. Never throws — both callers
    /// treat an empty list as "nothing to close", which is the safe reading either way.
    /// </summary>
    internal static List<QbWindow> TopLevelWindows(int processId)
    {
        var result = new List<QbWindow>();
        try
        {
            EnumWindows((hWnd, _) =>
            {
                GetWindowThreadProcessId(hWnd, out var owner);
                if (owner == (uint)processId)
                {
                    var buffer = new StringBuilder(256);
                    var length = GetWindowTextW(hWnd, buffer, buffer.Capacity);
                    result.Add(new QbWindow(hWnd, IsWindowVisible(hWnd), length > 0 ? buffer.ToString() : ""));
                }
                return true;    // keep enumerating
            }, IntPtr.Zero);
        }
        catch (Exception) { /* a probe never breaks its caller */ }
        return result;
    }
}
