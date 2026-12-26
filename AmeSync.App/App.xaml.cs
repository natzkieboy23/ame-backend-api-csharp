using System.Runtime.InteropServices;
using System.Windows;
using AmeSync.Config;
using Serilog;

namespace AmeSync.App;

public partial class App : Application
{
    private const string Name = "AME Inventory Sync";
    // Local: another Windows user cannot be shown a window that is on someone else's desktop.
    private const string ShowSignal = @"Local\AmeSync.Show";
    private Mutex? _single;
    private EventWaitHandle? _show;
    private bool _firstFrameDrawn, _toldAboutUiError;

    /// <summary>The folder really written to: ProgramData, or the user's AppData when that is locked.</summary>
    public static string LogDir { get; private set; } = AppPaths.LogDir;

    protected override void OnStartup(StartupEventArgs e)
    {
        StartupDiagnostics.ReadArgs(e.Args);
        ConfigureLogging();
        AppDomain.CurrentDomain.UnhandledException += (_, a) =>
        {
            Log.Fatal(a.ExceptionObject as Exception, "Crash (terminating {Terminating})", a.IsTerminating);
            Log.CloseAndFlush();
        };
        TaskScheduler.UnobservedTaskException += (_, a) => { Log.Error(a.Exception, "Background task failed"); a.SetObserved(); };
        DispatcherUnhandledException += (_, a) =>
        {
            Log.Error(a.Exception, "UI exception");
            a.Handled = true;
            // Before the first frame a swallowed error leaves an empty window: say so instead.
            if (_firstFrameDrawn || _toldAboutUiError) return;
            _toldAboutUiError = true;
            Tell($"The window could not be opened:\n\n{a.Exception.Message}\n\nDetails are in {LogDir}.", MessageBoxImage.Error);
        };
        StartupDiagnostics.LogEnvironment(e.Args);

        // Two copies would fight over one QuickBooks session and one bill journal.
        _single = new Mutex(true, @"Global\AmeSync.SingleInstance", out var first);
        if (!first)
        {
            if (!ShowRunningCopy()) Tell($"{Name} is already running.", MessageBoxImage.Information);
            Shutdown();
            return;
        }

        base.OnStartup(e);
        StartupDiagnostics.ApplyRenderMode();
        StartupDiagnostics.StartUiWatchdog(Dispatcher);

        // ShutdownMode is explicit: a failure here must not leave a process without a window.
        try
        {
            if (LoadConfig(out var firstRun) is not { } config) { Shutdown(); return; }
            var host = new AppHost(config);
            ThemeHelper.Apply(config.Theme);
            var shell = new ShellWindow(host, openSettings: firstRun);
            if (StartupDiagnostics.SafeMode) shell.WindowBackdropType = Wpf.Ui.Controls.WindowBackdropType.None;
            shell.ContentRendered += (_, _) => { _firstFrameDrawn = true; StartupDiagnostics.Step("window drawn"); };
            MainWindow = shell;
            shell.Show();
            // A second start opens this window again, which is usually hidden in the tray.
            _show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignal);
            ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => Dispatcher.BeginInvoke(shell.ShowFromTray), null, Timeout.Infinite, executeOnlyOnce: false);
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Startup failed");
            Tell($"{Name} could not start:\n\n{ex.Message}\n\nDetails are in {LogDir}.", MessageBoxImage.Error);
            Shutdown();
        }
    }

    /// <summary>
    /// First run imports the API's settings, or starts blank on the Settings page. Null = the user chose to exit.
    /// </summary>
    private static SyncConfig? LoadConfig(out bool openSettings)
    {
        openSettings = false;
        if (File.Exists(AppPaths.ConfigFile))
        {
            try { return SyncConfig.Load(AppPaths.ConfigFile); }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidDataException)
            {
                Log.Error(ex, "The settings file cannot be read");
                var answer = System.Windows.MessageBox.Show(
                    $"The settings file cannot be read:\n{AppPaths.ConfigFile}\n\n{ex.Message}\n\n" +
                    "Yes = keep it as a backup and enter the settings again.\nNo = exit so you can fix the file.",
                    Name, MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (answer != MessageBoxResult.Yes) return null;
                File.Move(AppPaths.ConfigFile, $"{AppPaths.ConfigFile}.broken-{DateTime.Now:yyyyMMddHHmmss}");
            }
        }
        else if (File.Exists(AppPaths.ApiSettingsFile))
        {
            try
            {
                var imported = ApiSettings.Parse(File.ReadAllText(AppPaths.ApiSettingsFile));
                imported.Save(AppPaths.ConfigFile);
                Log.Information("Settings imported from the API");
                return imported;
            }
            catch (Exception ex) { Log.Error(ex, "The API settings could not be imported"); }
        }
        openSettings = true;
        return new SyncConfig();
    }

    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int processId);

    /// <summary>False when the running copy belongs to another Windows user or cannot be reached.</summary>
    private static bool ShowRunningCopy()
    {
        try
        {
            using var signal = EventWaitHandle.OpenExisting(ShowSignal);
            AllowSetForegroundWindow(-1);   // lets the running copy come to the front
            return signal.Set();
        }
        catch (Exception ex) when (ex is WaitHandleCannotBeOpenedException or UnauthorizedAccessException) { return false; }
    }

    private static void Tell(string text, MessageBoxImage icon) =>
        System.Windows.MessageBox.Show(text, Name, MessageBoxButton.OK, icon);

    private static void ConfigureLogging()
    {
        var fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AME Inventory", "logs");
        foreach (var dir in new[] { AppPaths.LogDir, fallback })
        {
            try
            {
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, ".write-test"), "");
                LogDir = dir;
                break;
            }
            catch (Exception) { /* try the next folder */ }
        }
        Log.Logger = new LoggerConfiguration()
            .WriteTo.File(Path.Combine(LogDir, "sync-app-.log"), rollingInterval: RollingInterval.Day, retainedFileCountLimit: 30, shared: true)
            .CreateLogger();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Log.CloseAndFlush();
        _single?.Dispose();
        base.OnExit(e);
    }
}
