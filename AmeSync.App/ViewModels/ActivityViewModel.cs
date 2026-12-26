using System.Diagnostics;
using System.Windows;
using System.Windows.Data;
using AmeSync.Runs;
using AmeSync.Ui;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AmeSync.App.ViewModels;

public sealed partial class ActivityViewModel : ObservableObject
{
    private readonly AppHost _host;
    private bool _loading;
    public IReadOnlyList<string> LevelOptions { get; } = ["All messages", "Warnings and errors", "Errors only"];

    [ObservableProperty] private IReadOnlyList<RunRecord> _runs = [];
    [ObservableProperty] private ListCollectionView _log = new(Array.Empty<LogLine>());
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private int _levelIndex;

    public ActivityViewModel(AppHost host)
    {
        _host = host;
        Runs = host.History.Items.ToList();
        host.HistoryChanged += () => Runs = host.History.Items.ToList();
    }

    partial void OnSearchChanged(string value) => Log.Refresh();
    partial void OnLevelIndexChanged(int value) => Log.Refresh();

    [RelayCommand] private Task Refresh() => LoadAsync();

    public async Task LoadAsync()
    {
        if (_loading) return;
        _loading = true;
        try
        {
            // Newest first, so the latest problem is on screen without scrolling.
            var lines = await Task.Run(() => LogReader.ReadDay(App.LogDir, DateTime.Today).Reverse().ToList());
            Log = new ListCollectionView(lines) { Filter = o => ((LogLine)o).Matches(Search, (LogLevelKind)LevelIndex) };
        }
        catch (Exception ex) { _host.Notify("The log could not be read", ex.Message, error: true); }
        finally { _loading = false; }
    }

    [RelayCommand]
    private void Copy()
    {
        try
        {
            Clipboard.SetText(string.Join(Environment.NewLine, Log.Cast<LogLine>().Select(l => $"{l.At:yyyy-MM-dd HH:mm:ss} {l.Level,-7} {l.Text}")) + Environment.NewLine);
            _host.Notify("Copied", "The visible log lines are on the clipboard.");
        }
        catch (System.Runtime.InteropServices.COMException ex) { _host.Notify("Could not copy", ex.Message, error: true); }
    }

    [RelayCommand]
    private void OpenFolder() => Process.Start(new ProcessStartInfo("explorer.exe", $"\"{App.LogDir}\"") { UseShellExecute = true });
}
