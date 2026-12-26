using AmeSync.Runs;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AmeSync.App.ViewModels;

public sealed partial class ActivityViewModel : ObservableObject
{
    [ObservableProperty] private IReadOnlyList<RunRecord> _runs;

    public ActivityViewModel(AppHost host)
    {
        _runs = host.History.Items.ToList();
        host.HistoryChanged += () => Runs = host.History.Items.ToList();
    }
}
