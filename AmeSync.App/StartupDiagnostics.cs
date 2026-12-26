using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Serilog;

namespace AmeSync.App;

/// <summary>
/// Evidence for "the window is only white" reports from PCs we cannot reach (VMs, RDP): what the
/// machine can render, how far startup got, and whether the UI thread stopped answering.
/// </summary>
public static class StartupDiagnostics
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();

    /// <summary>Software rendering and no Mica backdrop, for machines whose GPU/driver cannot draw WPF.</summary>
    public static bool SafeMode { get; private set; }

    /// <summary>Why safe mode is on: "--safe-mode", "Windows 10", or "off".</summary>
    public static string SafeModeReason { get; private set; } = "off";

    /// <summary>
    /// Windows 10 (build below 22000) has no Mica: there the window stayed completely white (seen on a
    /// Windows 10 22H2 VM, 2026-10-07) until safe mode was used, so Windows 10 always gets safe mode.
    /// </summary>
    public static void ReadArgs(string[] args)
    {
        SafeModeReason =
            args.Any(a => a.Equals("--safe-mode", StringComparison.OrdinalIgnoreCase)) ? "--safe-mode"
            : Environment.OSVersion.Version.Build < 22000 ? "Windows 10"
            : "off";
        SafeMode = SafeModeReason != "off";
    }

    /// <summary>Logs one startup step with the time since the process started.</summary>
    public static void Step(string what) => Log.Information("Startup {Ms,6} ms: {Step}", Clock.ElapsedMilliseconds, what);

    public static void LogEnvironment(string[] args)
    {
        static string Safe(Func<object?> read)
        {
            try { return read()?.ToString() ?? "?"; }
            catch (Exception ex) { return $"? ({ex.GetType().Name})"; }
        }

        Log.Information("===== AME Inventory Sync {Version} starting =====", AmeSync.Ui.AppVersion.Current);
        Log.Information("OS: {Os} ({Arch}, 64-bit OS {Os64}), process 64-bit {Proc64}, {Runtime}",
            RuntimeInformation.OSDescription, RuntimeInformation.OSArchitecture,
            Environment.Is64BitOperatingSystem, Environment.Is64BitProcess, RuntimeInformation.FrameworkDescription);
        Log.Information("User: {User} on {Machine}, args: [{Args}], data folder: {Data}",
            Environment.UserName, Environment.MachineName, string.Join(" ", args), AmeSync.Config.AppPaths.DataDir);
        // Tier 0 = no usable GPU, WPF draws in software; 2 = full hardware acceleration.
        Log.Information("Display: render tier {Tier}, remote session (RDP) {Remote}, screen {W}x{H}, safe mode {Safe}",
            Safe(() => RenderCapability.Tier >> 16), Safe(() => SystemParameters.IsRemoteSession),
            Safe(() => SystemParameters.PrimaryScreenWidth), Safe(() => SystemParameters.PrimaryScreenHeight), SafeModeReason);
        Log.Information("DEP: {Dep}", Safe(DescribeDep));
    }

    /// <summary>
    /// QuickBooks 2012's QBXMLRP2.dll runs old ATL window code that faults ("Attempted to read or write
    /// protected memory") when DEP is permanent with ATL thunk emulation off, which a NXCOMPAT exe gets.
    /// The installer build clears NXCOMPAT; this shows on the client which policy the process really has.
    /// </summary>
    private static string DescribeDep()
    {
        if (Environment.Is64BitProcess) return "always on (64-bit process)";
        if (!GetProcessDEPPolicy(Process.GetCurrentProcess().Handle, out var flags, out var permanent)) return "unknown";
        var on = (flags & 1) != 0;
        var atlEmulation = (flags & 2) == 0;
        return $"{(on ? "on" : "off")}, permanent {permanent}, ATL thunk emulation {(on ? atlEmulation : true)}";
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessDEPPolicy(IntPtr process, out uint flags, out bool permanent);

    /// <summary>Applies safe mode to the whole process. Must run before the first window is created.</summary>
    public static void ApplyRenderMode()
    {
        if (SafeMode) RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
    }

    /// <summary>
    /// Pings the UI thread every 2 s from a background thread and logs when it has not answered
    /// for 10 s (frozen window), and again when it answers.
    /// </summary>
    public static void StartUiWatchdog(Dispatcher ui)
    {
        var thread = new Thread(() =>
        {
            DateTime? blockedSince = null;
            while (!ui.HasShutdownStarted)
            {
                var answered = new ManualResetEventSlim();
                ui.BeginInvoke(DispatcherPriority.Send, () => answered.Set());
                if (!answered.Wait(TimeSpan.FromSeconds(10)))
                {
                    blockedSince = DateTime.Now.AddSeconds(-10);
                    Log.Warning("UI thread has not answered for 10 s: the window is frozen (busy or blocked)");
                    answered.Wait(); // once per freeze, then wait for the UI thread to come back
                }
                if (blockedSince is { } since)
                {
                    Log.Warning("UI thread answers again after {Seconds:0} s", (DateTime.Now - since).TotalSeconds);
                    blockedSince = null;
                }
                Thread.Sleep(2000);
            }
        }) { IsBackground = true, Name = "UI watchdog" };
        thread.Start();
    }
}
