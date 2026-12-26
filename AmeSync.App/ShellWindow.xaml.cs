using System.ComponentModel;
using System.Windows;
using AmeSync.App.ViewModels;
using WinForms = System.Windows.Forms;

namespace AmeSync.App;

public partial class ShellWindow
{
    private readonly AppHost _host;
    private readonly WinForms.NotifyIcon _tray;
    private bool _exiting, _toldAboutTray;

    public ShellWindow(AppHost host, bool openSettings)
    {
        InitializeComponent();
        _host = host;
        var shell = new ShellViewModel(host, openSettings);
        DataContext = shell;
        host.Snackbar.SetSnackbarPresenter(SnackbarHost);
        Loaded += (_, _) => { ThemeHelper.Watch(this, host.Config.Theme); shell.Home.Start(); };
        host.ConfigSaved += () => { ThemeHelper.Watch(this, host.Config.Theme); ThemeHelper.Apply(host.Config.Theme); };

        _tray = new WinForms.NotifyIcon
        {
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!),
            Text = "AME Inventory Sync",
            Visible = true,
            ContextMenuStrip = new WinForms.ContextMenuStrip(),
        };
        var menu = _tray.ContextMenuStrip.Items;
        menu.Add("Open", null, (_, _) => ShowFromTray());
        var sync = menu.Add("Sync all", null, (_, _) => shell.Home.SyncAllCommand.Execute(null));
        _tray.ContextMenuStrip.Opening += (_, _) => sync.Enabled = shell.Home.SyncAllCommand.CanExecute(null);
        menu.Add(new WinForms.ToolStripSeparator());
        menu.Add("Exit", null, async (_, _) => await ExitAsync());
        _tray.DoubleClick += (_, _) => ShowFromTray();
    }

    /// <summary>Closing exits, unless QuickBooks work is running: then the window hides and the work continues.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_exiting) return;
        e.Cancel = true;
        if (!_host.Busy) { Exit(); return; }
        Hide();
        if (_toldAboutTray) return;
        _toldAboutTray = true;
        _tray.ShowBalloonTip(4000, "Still syncing", "The work continues in the background. Use the tray icon to open or exit.", WinForms.ToolTipIcon.Info);
    }

    private void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    private async Task ExitAsync()
    {
        if (_host.Busy)
        {
            ShowFromTray();
            if (!await AppHost.ConfirmAsync("Exit while QuickBooks is working?",
                "A list that is being saved is undone. A bill that is being sent must be checked in QuickBooks afterwards.", "Exit")) return;
        }
        Exit();
    }

    private void Exit()
    {
        _exiting = true;
        _tray.Visible = false;
        _tray.Dispose();
        Application.Current.Shutdown();
    }
}
