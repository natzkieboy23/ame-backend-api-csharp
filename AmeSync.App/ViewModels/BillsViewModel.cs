using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using System.Windows.Threading;
using AmeSync.Bills;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace AmeSync.App.ViewModels;

public enum BillRowState { Ready, NeedsFixing, Unclear, Sending, Sent, Rejected }

public sealed partial class BillRowViewModel : ObservableObject
{
    public PendingBill Bill { get; }
    public BillCheckResult Check { get; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSelect), nameof(StateText), nameof(CanResolve))]
    private BillRowState _state;
    [ObservableProperty] private bool _selected;
    [ObservableProperty] private string _message = "";
    private bool _inQuickBooks;

    public string Id => Bill.Bill.TxnID;
    public string Vendor => Bill.Bill.VendorRef_FullName ?? "(no vendor)";
    public string Reference => string.IsNullOrWhiteSpace(Bill.Bill.RefNumber) ? "No reference" : Bill.Bill.RefNumber;
    public string Date => Bill.Bill.TxnDate?.ToString("MMM d, yyyy") ?? "No date";
    public decimal Total => Bill.Total;
    public bool CanSelect => State is BillRowState.Ready or BillRowState.Rejected;
    public bool CanResolve => State == BillRowState.Unclear && !_inQuickBooks;
    public string StateText => State switch
    {
        BillRowState.NeedsFixing => "Needs fixing",
        BillRowState.Unclear => "Check QuickBooks",
        BillRowState.Sending => "Sending...",
        var s => s.ToString(),
    };

    public BillRowViewModel(PendingBill bill, JournalEntry? unsettled)
    {
        (Bill, Check) = (bill, BillCheck.Run(bill));
        Settle(unsettled);
    }

    /// <summary>The state the journal and the checks give this bill.</summary>
    public void Settle(JournalEntry? unsettled)
    {
        _inQuickBooks = unsettled?.QbTxnId is not null;
        Message = unsettled switch
        {
            null => "",
            { QbTxnId: not null } => "This bill is in QuickBooks. The database is not updated yet: press Refresh to finish.",
            _ => $"Sent {unsettled.AttemptedAt:MMM d, HH:mm}, but the result is not known.",
        };
        State = unsettled is not null ? BillRowState.Unclear
              : Check.Problems.Count > 0 ? BillRowState.NeedsFixing : BillRowState.Ready;
        OnPropertyChanged(nameof(CanResolve));
    }

    public void Apply(BillSendResult r)
    {
        Selected = false;
        Message = r.Message;
        State = r.Outcome switch
        {
            BillOutcome.Accepted => BillRowState.Sent,
            BillOutcome.Rejected => BillRowState.Rejected,
            _ => BillRowState.Unclear,
        };
    }

    public bool Matches(string search) =>
        string.IsNullOrWhiteSpace(search)
        || Vendor.Contains(search, StringComparison.OrdinalIgnoreCase)
        || Reference.Contains(search, StringComparison.OrdinalIgnoreCase);
}

public sealed partial class BillsViewModel : ObservableObject
{
    private bool _sending;

    public AppHost Host { get; }
    public ObservableCollection<BillRowViewModel> Rows { get; } = [];
    public ListCollectionView View { get; }
    /// <summary>The waiting bills changed.</summary>
    public event Action? Changed;

    [ObservableProperty] private string _search = "";
    [ObservableProperty] private BillRowViewModel? _current;
    [ObservableProperty] private bool _loading;
    [ObservableProperty] private bool _empty;
    [ObservableProperty] private string? _error;
    [ObservableProperty] private string? _sendBlockedReason;
    [ObservableProperty] private string _footer = "";

    public BillsViewModel(AppHost host)
    {
        Host = host;
        View = new ListCollectionView(Rows) { Filter = o => ((BillRowViewModel)o).Matches(Search) };
        host.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(AppHost.Busy)) RefreshCommands(); };
        UpdateFooter();
    }

    partial void OnSearchChanged(string value) => View.Refresh();

    private void RefreshCommands()
    {
        SendCommand.NotifyCanExecuteChanged();
        RefreshCommand.NotifyCanExecuteChanged();
        SelectAllReadyCommand.NotifyCanExecuteChanged();
        ResolveCommand.NotifyCanExecuteChanged();
    }

    private List<BillRowViewModel> Ticked => Rows.Where(r => r is { Selected: true, CanSelect: true }).ToList();

    private void UpdateFooter()
    {
        var ticked = Ticked;
        Footer = ticked.Count == 0 ? "No bills selected" : $"{Bills(ticked.Count)} selected, total {ticked.Sum(r => r.Total):N2}";
        SendCommand.NotifyCanExecuteChanged();
    }

    private static string Bills(int n) => n == 1 ? "1 bill" : $"{n} bills";

    private bool CanRefresh => !_sending && !Loading;
    [RelayCommand(CanExecute = nameof(CanRefresh))] private Task Refresh() => LoadAsync();

    public async Task LoadAsync()
    {
        if (!CanRefresh) return;
        Loading = true;
        RefreshCommands();
        Error = null;
        try
        {
            BillJournal journal;
            try { journal = Host.Journal(); SendBlockedReason = null; }
            catch (Exception ex)
            {
                Log.Error(ex, "The bill journal cannot be read");
                SendBlockedReason = "Sending is off: the record of sent bills cannot be read, so a bill could be sent twice. " +
                                    $"Ask support to check {AmeSync.Config.AppPaths.JournalFile}. ({ex.Message})";
                Rows.Clear(); Current = null; Empty = false;
                return;
            }

            var store = new BillStore(Host.Config.ConnectionString);
            var bills = await Task.Run(async () =>
            {
                try { await new BillSender(store, journal).RecoverAsync(); }
                catch (Exception ex) { Log.Error(ex, "Finishing earlier bills failed"); }
                return await store.GetPendingAsync();
            });

            var (ticked, current) = (Ticked.Select(r => r.Id).ToHashSet(), Current?.Id);
            Rows.Clear();
            foreach (var bill in bills)
            {
                var row = new BillRowViewModel(bill, journal.Find(bill.Bill.TxnID));
                row.Selected = row.CanSelect && ticked.Contains(row.Id);
                row.PropertyChanged += OnRowChanged;
                Rows.Add(row);
            }
            Current = Rows.FirstOrDefault(r => r.Id == current) ?? Rows.FirstOrDefault();
            Empty = Rows.Count == 0;
            Changed?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Loading bills failed");
            Rows.Clear(); Current = null; Empty = false;
            Error = $"The bills could not be loaded. {ex.Message}";
        }
        finally { Loading = false; UpdateFooter(); RefreshCommands(); }
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(BillRowViewModel.Selected) or nameof(BillRowViewModel.State)) UpdateFooter();
    }

    private bool Idle => CanRefresh && !Host.Busy;

    [RelayCommand(CanExecute = nameof(Idle))]
    private void SelectAllReady()
    {
        foreach (BillRowViewModel row in View) if (row.State == BillRowState.Ready) row.Selected = true;
    }

    private bool CanSend => Idle && SendBlockedReason is null && Ticked.Count > 0;

    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task Send()
    {
        var rows = Ticked;
        if (!await AppHost.ConfirmAsync("Send to QuickBooks?",
                $"Send {Bills(rows.Count)}, total {rows.Sum(r => r.Total):N2}, to QuickBooks?", "Send")) return;
        if (!Idle) return;   // something else started while the question was open

        _sending = true;
        RefreshCommands();
        int sent = 0, other = 0;
        var journal = Host.Journal();
        try
        {
            foreach (var row in rows) row.State = BillRowState.Sending;
            var ids = rows.Select(r => r.Id).ToList();
            await Host.WithQuickBooksAsync((qb, cfg, ct) =>
                new BillSender(new BillStore(cfg.ConnectionString), journal).SendAsync(qb, ids, r => AppHost.Ui(() =>
                {
                    rows.First(x => x.Id == r.BillId).Apply(r);
                    if (r.Outcome == BillOutcome.Accepted) sent++; else other++;
                }), ct));
            await Dispatcher.Yield(DispatcherPriority.Background);   // let the last results arrive first
            var skipped = rows.Count - sent - other;
            if (other + skipped == 0) Host.Notify("Bills sent", $"{Bills(sent)} sent to QuickBooks.");
            else Host.Notify("Some bills were not sent", $"{sent} sent, {other} need attention, {skipped} not tried. Select a bill to see why.", error: true);
        }
        catch (OperationCanceledException) { Host.Notify("Cancelled", $"{Bills(sent)} sent before you cancelled."); }
        catch (Exception ex)
        {
            Log.Error(ex, "Sending bills stopped");
            Host.Notify("Sending stopped", ex.Message, error: true);
        }
        finally
        {
            await Dispatcher.Yield(DispatcherPriority.Background);
            // The journal knows whether an interrupted bill may have reached QuickBooks.
            foreach (var row in rows.Where(r => r.State == BillRowState.Sending)) row.Settle(journal.Find(row.Id));
            _sending = false;
            UpdateFooter();
            RefreshCommands();
            Changed?.Invoke();
        }
    }

    [RelayCommand] private void Cancel() => Host.Cancel();

    /// <param name="inQuickBooks">"True" when the operator found the bill in QuickBooks.</param>
    [RelayCommand(CanExecute = nameof(CanResolveNow))]
    private async Task Resolve(string inQuickBooks)
    {
        if (Current is not { CanResolve: true } row) return;
        var found = inQuickBooks == "True";
        var ok = found
            ? await AppHost.ConfirmAsync("The bill is in QuickBooks?", $"{row.Vendor}, {row.Reference}, {row.Total:N2} will be marked as synced and leave this list.", "Mark as synced")
            : await AppHost.ConfirmAsync("The bill is not in QuickBooks?", "It becomes ready to send again. If the bill is in QuickBooks, sending it again creates a duplicate.", "It is not there");
        if (!ok || !Idle) return;
        try
        {
            var sender = new BillSender(new BillStore(Host.Config.ConnectionString), Host.Journal());
            await Task.Run(() => sender.ResolveAsync(row.Id, found));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Settling bill {Id} failed", row.Id);
            Host.Notify("The bill was not changed", ex.Message, error: true);
        }
        await LoadAsync();
    }
    private bool CanResolveNow(string _) => Idle;
}
