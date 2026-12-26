using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wpf.Ui.Controls;

namespace AmeSync.App.ViewModels;

public sealed partial class NavItem(string title, SymbolRegular symbol, object page) : ObservableObject
{
    public string Title => title;
    public SymbolRegular Symbol => symbol;
    public object Page => page;
    /// <summary>Small count next to the title; null hides it.</summary>
    [ObservableProperty] private string? _badge;
}

public sealed partial class ShellViewModel : ObservableObject
{
    public HomeViewModel Home { get; }
    public IReadOnlyList<NavItem> Nav { get; }
    [ObservableProperty] private NavItem _current;
    [ObservableProperty] private bool _railCollapsed;

    public ShellViewModel(AppHost host, bool openSettings)
    {
        Home = new HomeViewModel(host);
        var billsPage = new BillsViewModel(host);
        var bills = new NavItem("Bills", SymbolRegular.Receipt24, billsPage);
        var transfersPage = new TransfersViewModel(host);
        var transfers = new NavItem("Transfers", SymbolRegular.ArrowSwap24, transfersPage);
        Nav =
        [
            new("Home", SymbolRegular.Home24, Home),
            bills,
            transfers,
            new("Activity", SymbolRegular.History24, new ActivityViewModel(host)),
            new("Logs", SymbolRegular.DocumentText24, new LogsViewModel(host)),
            new("Settings", SymbolRegular.Settings24, new SettingsViewModel(host)),
        ];
        _current = openSettings ? Nav[^1] : Nav[0];
        Home.ReviewBills = () => Current = bills;
        Home.ReviewTransfers = () => Current = transfers;
        Home.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(HomeViewModel.PendingBills))
                bills.Badge = Home.PendingBills > 0 ? Home.PendingBills.ToString() : null;
            if (e.PropertyName == nameof(HomeViewModel.PendingTransfers))
                transfers.Badge = Home.PendingTransfers > 0 ? Home.PendingTransfers.ToString() : null;
        };
        billsPage.Changed += () => _ = Home.RefreshAsync();
        transfersPage.Changed += () => _ = Home.RefreshAsync();
    }

    partial void OnCurrentChanged(NavItem value)
    {
        if (value.Page is OutboxViewModel b) _ = b.LoadAsync();
        if (value.Page is LogsViewModel a) _ = a.LoadAsync();
        if (value.Page is SettingsViewModel s) s.Reload();
        if (value.Page is HomeViewModel h) _ = h.RefreshAsync();
    }

    [RelayCommand] private void ToggleRail() => RailCollapsed = !RailCollapsed;
}
