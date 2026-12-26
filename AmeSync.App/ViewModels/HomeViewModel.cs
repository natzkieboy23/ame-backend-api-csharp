using System.Net.Http;
using System.Windows.Threading;
using AmeSync.Api;
using AmeSync.Bills;
using AmeSync.Pulls;
using AmeSync.Runs;
using AmeSync.Transfers;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dapper;
using MySqlConnector;
using Serilog;

namespace AmeSync.App.ViewModels;

public sealed partial class PullRowViewModel(PullInfo info, RunRecord? last) : ObservableObject
{
    public PullInfo Info { get; } = info;
    [ObservableProperty] private string _count = "-";
    [ObservableProperty] private string _text = last?.Text ?? "Never synced";
    [ObservableProperty] private DateTime? _at = last?.At;
    [ObservableProperty] private bool _failed = last is { Ok: false };
    [ObservableProperty] private bool _running;
    [ObservableProperty] private bool _indeterminate;
    [ObservableProperty] private double _percent;

    public void Apply(PullUpdate u)
    {
        Running = u.State == PullState.Running;
        Failed = u.State == PullState.Failed;
        Indeterminate = Running && u.Total == 0;
        Percent = u.Total == 0 ? 0 : 100.0 * u.Done / u.Total;
        Text = Running && u.Total > 0 ? $"{u.Text} {u.Done:N0} of {u.Total:N0}" : u.Text;
        At = Running ? null : DateTime.Now;
    }

    /// <summary>Redraws "5 min ago".</summary>
    public void RefreshAge() => OnPropertyChanged(nameof(At));
}

public sealed partial class HomeViewModel : ObservableObject
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(30) };
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(3) };
    private bool _refreshing;

    public AppHost Host { get; }
    public IReadOnlyList<PullRowViewModel> Rows { get; }
    public Action? ReviewBills { get; set; }
    public Action? ReviewTransfers { get; set; }

    [ObservableProperty] private bool? _databaseOk;
    [ObservableProperty] private string _databaseText = "Checking...";
    [ObservableProperty] private bool? _apiOk;
    [ObservableProperty] private string _apiText = "Checking...";
    [ObservableProperty] private int _pendingBills;
    [ObservableProperty] private string? _billsText;
    [ObservableProperty] private int _pendingTransfers;
    [ObservableProperty] private string? _transfersText;

    public HomeViewModel(AppHost host)
    {
        Host = host;
        Rows = PullCatalog.All.Select(p => new PullRowViewModel(p, host.History.Last(p.Key))).ToList();
        host.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(AppHost.Busy)) return;
            SyncAllCommand.NotifyCanExecuteChanged();
            SyncOneCommand.NotifyCanExecuteChanged();
            TestQuickBooksCommand.NotifyCanExecuteChanged();
        };
        host.ConfigSaved += () => { DatabaseOk = null; DatabaseText = "Checking..."; ApiOk = null; ApiText = "Checking..."; _ = RefreshAsync(); };
        _timer.Tick += async (_, _) =>
        {
            if (System.Windows.Application.Current.MainWindow is { IsVisible: true }) await RefreshAsync();
        };
    }

    public void Start() { _timer.Start(); _ = RefreshAsync(); }

    /// <summary>Row counts and waiting bills. Never throws.</summary>
    public async Task RefreshAsync()
    {
        foreach (var row in Rows) row.RefreshAge();
        Host.RefreshAge();
        _ = RefreshApiAsync();
        if (_refreshing) return;
        _refreshing = true;
        var config = Host.Config;
        try
        {
            var (counts, bills, transfers) = await Task.Run(async () =>
            {
                await using var conn = new MySqlConnection(config.ConnectionString);
                await conn.OpenAsync();
                var found = new List<long>();
                // Table names are constants from PullCatalog, never user input.
                foreach (var p in PullCatalog.All) found.Add(await conn.ExecuteScalarAsync<long>($"SELECT COUNT(*) FROM {p.Table}"));
                var waiting = await new BillStore(config.ConnectionString).GetPendingAsync();
                // An older database has no transfer tables. The Transfers page tells; the rest must keep working.
                IReadOnlyList<PendingTransfer> moves = [];
                try { moves = await new TransferStore(config.ConnectionString).GetPendingAsync(); }
                catch (MySqlException ex) when (ex.ErrorCode == MySqlErrorCode.NoSuchTable) { }
                return (found, waiting, moves);
            });
            for (var i = 0; i < Rows.Count; i++) Rows[i].Count = counts[i].ToString("N0");
            (DatabaseOk, DatabaseText) = (true, $"{config.Database} on {config.Server}");
            PendingBills = bills.Count;
            BillsText = Describe(bills.Select(b => (b.Bill.TxnID, BillCheck.Run(b).Problems.Count > 0)).ToList(), Host.Journal);
            PendingTransfers = transfers.Count;
            TransfersText = Describe(transfers.Select(t => (t.Transfer.TxnID, TransferCheck.Run(t).Problems.Count > 0)).ToList(), Host.TransferJournal);
        }
        catch (Exception ex)
        {
            if (DatabaseOk != false) Log.Warning("Database check failed: {Error}", ex.Message);
            (DatabaseOk, DatabaseText) = (false, ex.Message);
            PendingBills = 0;
            BillsText = null;
            PendingTransfers = 0;
            TransfersText = null;
        }
        finally { _refreshing = false; }
        if (config != Host.Config) await RefreshAsync();   // the settings changed meanwhile
    }

    private async Task RefreshApiAsync()
    {
        var url = Host.Config.ApiUrl;
        var state = await ApiCheck.RunAsync(Http, url);
        if (url == Host.Config.ApiUrl) (ApiOk, ApiText) = (state.Ok, state.Text);   // else the settings changed meanwhile
    }

    private static string? Describe(IReadOnlyList<(string Id, bool Broken)> waiting, Func<BillJournal> open)
    {
        if (waiting.Count == 0) return null;
        try
        {
            var journal = open();
            var unclear = waiting.Count(w => journal.Find(w.Id) is not null);
            var broken = waiting.Count(w => w.Broken && journal.Find(w.Id) is null);
            var parts = new List<string> { $"{waiting.Count - unclear - broken} ready to send" };
            if (broken > 0) parts.Add(broken == 1 ? "1 needs fixing" : $"{broken} need fixing");
            if (unclear > 0) parts.Add($"{unclear} to check in QuickBooks");
            return string.Join(", ", parts);
        }
        catch (Exception) { return $"{waiting.Count} waiting"; }   // the page itself explains the damaged journal
    }

    private bool Free => !Host.Busy;
    [RelayCommand(CanExecute = nameof(Free))] private Task SyncAll() => RunAsync(PullCatalog.All);
    [RelayCommand(CanExecute = nameof(Free))] private Task SyncOne(PullRowViewModel row) => RunAsync([row.Info]);
    [RelayCommand] private void Cancel() => Host.Cancel();
    [RelayCommand] private void Review() => ReviewBills?.Invoke();
    [RelayCommand] private void ReviewMoves() => ReviewTransfers?.Invoke();

    private async Task RunAsync(IReadOnlyList<PullInfo> pulls)
    {
        int ok = 0, failed = 0;
        void OnUpdate(PullUpdate u)
        {
            var row = Rows.First(r => r.Info.Key == u.Key);
            row.Apply(u);
            if (u.State == PullState.Running) return;
            if (u.State == PullState.Done) ok++; else failed++;
            Host.Record(new(u.Key, row.Info.Label, DateTime.Now, u.State == PullState.Done, u.Text, u.Seconds));
        }
        Log.Information("Sync started: {Lists} into {Database}", string.Join(", ", pulls.Select(p => p.Label)), Host.Config.Database);
        try
        {
            if (!await Host.WithQuickBooksAsync((qb, cfg, ct) =>
                    SyncRunner.RunAsync(qb, cfg.ConnectionString, pulls, u => AppHost.Ui(() => OnUpdate(u)), ct))) return;
            await Dispatcher.Yield(DispatcherPriority.Background);   // let the last updates arrive first
            if (failed > 0) Host.Notify("Sync finished with problems", $"{ok} lists synced, {failed} failed. See the rows for details.", error: true);
            else Host.Notify("Sync finished", pulls.Count == 1 ? $"{pulls[0].Label} is up to date." : "All lists are up to date.");
        }
        catch (OperationCanceledException) { Log.Warning("Sync cancelled"); Host.Notify("Cancelled", "Lists that had already finished are saved."); }
        catch (Exception ex) { Host.Notify("QuickBooks sync could not start", ex.Message, error: true); }
        await RefreshAsync();
    }

    [RelayCommand(CanExecute = nameof(Free))]
    private async Task TestQuickBooks()
    {
        try
        {
            if (await Host.WithQuickBooksAsync((_, _, _) => Task.CompletedTask))
                Host.Notify("QuickBooks is connected", Host.QuickBooksText);
        }
        catch (Exception ex) { Host.Notify("QuickBooks is not connected", ex.Message, error: true); }
    }
}
