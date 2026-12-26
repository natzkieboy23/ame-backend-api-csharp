using System.Windows;
using AmeSync.Bills;
using AmeSync.Config;
using AmeSync.Qb;
using AmeSync.Runs;
using CommunityToolkit.Mvvm.ComponentModel;
using Serilog;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace AmeSync.App;

/// <summary>Shared state. Runs every QuickBooks job, one at a time. Use from the UI thread.</summary>
public sealed partial class AppHost(SyncConfig config) : ObservableObject
{
    private CancellationTokenSource? _cts;
    private BillJournal? _journal;
    private string? _journalDatabase;
    private BillJournal? _transferJournal;
    private string? _transferJournalDatabase;

    public SyncConfig Config { get; private set; } = config;
    public RunHistory History { get; } = new(AppPaths.HistoryFile);
    public SnackbarService Snackbar { get; } = new();

    [ObservableProperty] private bool _busy;
    [ObservableProperty] private bool _cancelling;
    [ObservableProperty] private string _quickBooksText = "Not checked yet";
    [ObservableProperty] private bool? _quickBooksOk;
    [ObservableProperty] private DateTime? _quickBooksAt;

    public event Action? ConfigSaved;
    public event Action? HistoryChanged;

    public void Cancel()
    {
        if (_cts is null) return;
        Cancelling = true;
        _cts.Cancel();
    }

    public void Save(SyncConfig config)
    {
        config.Save(AppPaths.ConfigFile);
        Config = config;
        Log.Information("Settings saved: {Database} on {Server}:{Port} as {User}, company file {File}", config.Database, config.Server, config.Port, config.User,
            config.CompanyFile.Length > 0 ? config.CompanyFile : "(the one open in QuickBooks)");
        ConfigSaved?.Invoke();
    }

    public void Record(RunRecord run)
    {
        try { History.Add(run); }
        catch (Exception ex) { Log.Error(ex, "The run history could not be saved"); }
        HistoryChanged?.Invoke();
    }

    /// <summary>One shared journal, so nothing reads the file while a bill is being recorded. Throws when it is damaged.</summary>
    public BillJournal Journal()
    {
        if (_journal is null || _journalDatabase != Config.Database)
            (_journal, _journalDatabase) = (new BillJournal(AppPaths.JournalFile, Config.Database), Config.Database);
        return _journal;
    }

    /// <summary>The same for transfers, in a file of its own.</summary>
    public BillJournal TransferJournal()
    {
        if (_transferJournal is null || _transferJournalDatabase != Config.Database)
            (_transferJournal, _transferJournalDatabase) = (new BillJournal(AppPaths.TransferJournalFile, Config.Database), Config.Database);
        return _transferJournal;
    }

    /// <summary>Redraws "5 min ago".</summary>
    public void RefreshAge() => OnPropertyChanged(nameof(QuickBooksAt));

    public static void Ui(Action action) => Application.Current?.Dispatcher.BeginInvoke(action);

    /// <summary>Runs one job off the UI thread and rethrows its error. Returns false when another job is running.</summary>
    public async Task<bool> WithQuickBooksAsync(Func<IQbClient, SyncConfig, CancellationToken, Task> job, SyncConfig? use = null)
    {
        if (Busy) return false;
        using var cts = _cts = new CancellationTokenSource();
        var config = use ?? Config;
        Busy = true;
        try
        {
            await Task.Run(async () =>
            {
                QbClient qb;
                try { qb = QbClient.Open(config.CompanyFile, config.RequestTimeoutSeconds); }
                catch (Exception ex)
                {
                    Log.Error(ex, "QuickBooks session failed");
                    Ui(() => SetQuickBooks(false, ex.Message));
                    throw;
                }
                using (qb)
                {
                    Ui(() => SetQuickBooks(true, qb.Info!.CompanyName));
                    await job(qb, config, cts.Token);
                }
            });
            return true;
        }
        finally { _cts = null; Cancelling = false; Busy = false; }
    }

    private void SetQuickBooks(bool ok, string text) => (QuickBooksOk, QuickBooksText, QuickBooksAt) = (ok, text, DateTime.Now);

    public void Notify(string title, string message, bool error = false) =>
        Snackbar.Show(title, message, error ? ControlAppearance.Danger : ControlAppearance.Success,
            new SymbolIcon(error ? SymbolRegular.ErrorCircle24 : SymbolRegular.CheckmarkCircle24),
            TimeSpan.FromSeconds(error ? 10 : 4));

    public static async Task<bool> ConfirmAsync(string title, string message, string confirmText)
    {
        var box = new Wpf.Ui.Controls.MessageBox
        {
            Title = title,
            Content = new System.Windows.Controls.TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 },
            PrimaryButtonText = confirmText, CloseButtonText = "Cancel",
        };
        return await box.ShowDialogAsync() == Wpf.Ui.Controls.MessageBoxResult.Primary;
    }
}
