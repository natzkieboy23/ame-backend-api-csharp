using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using System.Windows.Threading;
using AmeSync.Bills;
using AmeSync.Config;
using AmeSync.Sending;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace AmeSync.App.ViewModels;

public enum BillRowState { Ready, NeedsFixing, Unclear, Sending, Sent, Rejected }

/// <summary>One bill or transfer that waits for QuickBooks.</summary>
public abstract partial class OutboxRowViewModel(string noun, BillCheckResult check) : ObservableObject
{
    public BillCheckResult Check { get; } = check;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSelect), nameof(StateText), nameof(CanResolve))]
    private BillRowState _state;
    [ObservableProperty] private bool _selected;
    [ObservableProperty] private string _message = "";
    private bool _inQuickBooks;

    public abstract string Id { get; }
    /// <summary>Names the record in a question, such as "Vendor, reference, total".</summary>
    public abstract string Description { get; }
    public abstract bool Matches(string search);

    public bool CanSelect => State is BillRowState.Ready or BillRowState.Rejected;
    public bool CanResolve => State == BillRowState.Unclear && !_inQuickBooks;
    public string StateText => State switch
    {
        BillRowState.NeedsFixing => "Needs fixing",
        BillRowState.Unclear => "Check QuickBooks",
        BillRowState.Sending => "Sending...",
        var s => s.ToString(),
    };

    /// <summary>The state the journal and the checks give this record.</summary>
    public void Settle(JournalEntry? unsettled)
    {
        _inQuickBooks = unsettled?.QbTxnId is not null;
        Message = unsettled switch
        {
            null => "",
            { QbTxnId: not null } => $"This {noun} is in QuickBooks. The database is not updated yet: press Refresh to finish.",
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

    protected static bool Contains(string text, string search) => text.Contains(search, StringComparison.OrdinalIgnoreCase);
}

/// <summary>A page that lists records waiting for QuickBooks, sends them and settles unclear ones.</summary>
public abstract partial class OutboxViewModel : ObservableObject
{
    private readonly string _noun;
    private bool _sending;

    public AppHost Host { get; }
    public ObservableCollection<OutboxRowViewModel> Rows { get; } = [];
    public ListCollectionView View { get; }
    /// <summary>The waiting records changed.</summary>
    public event Action? Changed;

    [ObservableProperty] private string _search = "";
    [ObservableProperty] private OutboxRowViewModel? _current;
    [ObservableProperty] private bool _loading;
    [ObservableProperty] private bool _empty;
    [ObservableProperty] private string? _error;
    [ObservableProperty] private string? _sendBlockedReason;
    [ObservableProperty] private string _footer = "";

    protected OutboxViewModel(AppHost host, string noun)
    {
        (Host, _noun) = (host, noun);
        View = new ListCollectionView(Rows) { Filter = o => ((OutboxRowViewModel)o).Matches(Search) };
        host.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(AppHost.Busy)) RefreshCommands(); };
        UpdateFooter();
    }

    protected abstract string JournalFile { get; }
    /// <summary>Throws when the journal is damaged.</summary>
    protected abstract BillJournal Journal();
    protected abstract JournalledSender Sender(SyncConfig config, BillJournal journal);
    protected abstract Task<IReadOnlyList<OutboxRowViewModel>> LoadRowsAsync(SyncConfig config);
    /// <summary>What the rows add up to, such as "total 26.00".</summary>
    protected abstract string Sum(IReadOnlyList<OutboxRowViewModel> rows);

    partial void OnSearchChanged(string value) => View.Refresh();

    private void RefreshCommands()
    {
        SendCommand.NotifyCanExecuteChanged();
        RefreshCommand.NotifyCanExecuteChanged();
        SelectAllReadyCommand.NotifyCanExecuteChanged();
        ResolveCommand.NotifyCanExecuteChanged();
    }

    private List<OutboxRowViewModel> Ticked => Rows.Where(r => r is { Selected: true, CanSelect: true }).ToList();
    private string Count(int n) => n == 1 ? $"1 {_noun}" : $"{n} {_noun}s";

    private void UpdateFooter()
    {
        var ticked = Ticked;
        Footer = ticked.Count == 0 ? $"No {_noun}s selected" : $"{Count(ticked.Count)} selected, {Sum(ticked)}";
        SendCommand.NotifyCanExecuteChanged();
    }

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
            try { journal = Journal(); SendBlockedReason = null; }
            catch (Exception ex)
            {
                Log.Error(ex, "The {Kind} journal cannot be read", _noun);
                SendBlockedReason = $"Sending is off: the record of sent {_noun}s cannot be read, so a {_noun} could be sent twice. " +
                                    $"Ask support to check {JournalFile}. ({ex.Message})";
                Rows.Clear(); Current = null; Empty = false;
                return;
            }

            var config = Host.Config;
            var loaded = await Task.Run(async () =>
            {
                try { await Sender(config, journal).RecoverAsync(); }
                catch (Exception ex) { Log.Error(ex, "Finishing earlier {Kind}s failed", _noun); }
                return await LoadRowsAsync(config);
            });

            var (ticked, current) = (Ticked.Select(r => r.Id).ToHashSet(), Current?.Id);
            Rows.Clear();
            foreach (var row in loaded)
            {
                row.Settle(journal.Find(row.Id));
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
            Log.Error(ex, "Loading {Kind}s failed", _noun);
            Rows.Clear(); Current = null; Empty = false;
            Error = $"The {_noun}s could not be loaded. {ex.Message}";
        }
        finally { Loading = false; UpdateFooter(); RefreshCommands(); }
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(OutboxRowViewModel.Selected) or nameof(OutboxRowViewModel.State)) UpdateFooter();
    }

    private bool Idle => CanRefresh && !Host.Busy;

    [RelayCommand(CanExecute = nameof(Idle))]
    private void SelectAllReady()
    {
        foreach (OutboxRowViewModel row in View) if (row.State == BillRowState.Ready) row.Selected = true;
    }

    private bool CanSend => Idle && SendBlockedReason is null && Ticked.Count > 0;

    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task Send()
    {
        var rows = Ticked;
        if (!await AppHost.ConfirmAsync("Send to QuickBooks?", $"Send {Count(rows.Count)}, {Sum(rows)}, to QuickBooks?", "Send")) return;
        if (!Idle) return;   // something else started while the question was open

        _sending = true;
        RefreshCommands();
        int sent = 0, other = 0;
        var journal = Journal();
        try
        {
            foreach (var row in rows) row.State = BillRowState.Sending;
            var ids = rows.Select(r => r.Id).ToList();
            Log.Information("Sending {Records} to QuickBooks from {Database}", Count(ids.Count), Host.Config.Database);
            await Host.WithQuickBooksAsync((qb, cfg, ct) =>
                Sender(cfg, journal).SendAsync(qb, ids, r => AppHost.Ui(() =>
                {
                    rows.First(x => x.Id == r.BillId).Apply(r);
                    if (r.Outcome == BillOutcome.Accepted) sent++; else other++;
                }), ct));
            await Dispatcher.Yield(DispatcherPriority.Background);   // let the last results arrive first
            var skipped = rows.Count - sent - other;
            if (other + skipped == 0) Host.Notify("Sent", $"{Count(sent)} sent to QuickBooks.");
            else Host.Notify($"Some {_noun}s were not sent", $"{sent} sent, {other} need attention, {skipped} not tried. Select a {_noun} to see why.", error: true);
        }
        catch (OperationCanceledException) { Host.Notify("Cancelled", $"{Count(sent)} sent before you cancelled."); }
        catch (Exception ex)
        {
            Log.Error(ex, "Sending {Kind}s stopped", _noun);
            Host.Notify("Sending stopped", ex.Message, error: true);
        }
        finally
        {
            await Dispatcher.Yield(DispatcherPriority.Background);
            // The journal knows whether an interrupted record may have reached QuickBooks.
            foreach (var row in rows.Where(r => r.State == BillRowState.Sending)) row.Settle(journal.Find(row.Id));
            _sending = false;
            UpdateFooter();
            RefreshCommands();
            Changed?.Invoke();
        }
    }

    [RelayCommand] private void Cancel() => Host.Cancel();

    /// <param name="inQuickBooks">"True" when the operator found the record in QuickBooks.</param>
    [RelayCommand(CanExecute = nameof(CanResolveNow))]
    private async Task Resolve(string inQuickBooks)
    {
        if (Current is not { CanResolve: true } row) return;
        var found = inQuickBooks == "True";
        var ok = found
            ? await AppHost.ConfirmAsync($"The {_noun} is in QuickBooks?", $"{row.Description} will be marked as synced and leave this list.", "Mark as synced")
            : await AppHost.ConfirmAsync($"The {_noun} is not in QuickBooks?", $"It becomes ready to send again. If the {_noun} is in QuickBooks, sending it again creates a duplicate.", "It is not there");
        if (!ok || !Idle) return;
        try
        {
            var sender = Sender(Host.Config, Journal());
            await Task.Run(() => sender.ResolveAsync(row.Id, found));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Settling {Kind} {Id} failed", _noun, row.Id);
            Host.Notify($"The {_noun} was not changed", ex.Message, error: true);
        }
        await LoadAsync();
    }
    private bool CanResolveNow(string _) => Idle;
}
