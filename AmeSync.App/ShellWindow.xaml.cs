using System.ComponentModel;
using System.Windows;
using AmeSync.App.ViewModels;
using AmeSync.Ui;
using WinForms = System.Windows.Forms;

namespace AmeSync.App;

public partial class ShellWindow
{
    private readonly AppHost _host;
    private readonly ShellViewModel _shell;
    private readonly WinForms.NotifyIcon _tray;
    private bool _exiting, _toldAboutTray;

    public ShellWindow(AppHost host, bool openSettings)
    {
        InitializeComponent();
        _host = host;
        AppTitle.Title = $"AME Inventory Sync {AppVersion.Current}";
        var shell = _shell = new ShellViewModel(host, openSettings);
        DataContext = shell;
        host.Snackbar.SetSnackbarPresenter(SnackbarHost);
        Loaded += (_, _) => { ThemeHelper.Watch(this, host.Config.Theme); shell.Home.Start(); };
        host.ConfigSaved += () => { ThemeHelper.Watch(this, host.Config.Theme); ThemeHelper.Apply(host.Config.Theme); };

        _tray = new WinForms.NotifyIcon
        {
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!),
            Text = $"AME Inventory Sync {AppVersion.Current}",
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
        // Windows is shutting down or signing out: do not hide, leave.
        Application.Current.SessionEnding += (_, _) => { _exiting = true; _tray.Visible = false; };
    }

    /// <summary>Closing only hides the window. Exit in the tray menu ends the app.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_exiting) return;
        e.Cancel = true;
        Hide();
        if (_toldAboutTray) return;
        _toldAboutTray = true;
        _tray.ShowBalloonTip(4000, "AME Inventory Sync is still running", "To open it, double-click this icon. To close it fully, right-click the icon and choose Exit.", WinForms.ToolTipIcon.Info);
    }

    public void ShowFromTray()
    {
        Show();
        _ = _shell.Home.RefreshAsync();   // nothing is refreshed while the window is hidden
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
