using AmeSync.Api;
using AmeSync.Config;
using AmeSync.Ui;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MySqlConnector;
using Serilog;

namespace AmeSync.App.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly AppHost _host;

    [ObservableProperty] private string _server = "";
    [ObservableProperty] private double? _port;
    [ObservableProperty] private string _database = "";
    [ObservableProperty] private string _user = "";
    [ObservableProperty] private string _password = "";
    [ObservableProperty] private string _companyFile = "";
    [ObservableProperty] private double? _timeout;
    [ObservableProperty] private string _apiUrl = "";
    [ObservableProperty] private string _theme = "System";
    [ObservableProperty] private string? _error;
    [ObservableProperty] private string? _apiWarning;

    public IReadOnlyList<string> ThemeOptions => ThemeHelper.Options;
    public string VersionText { get; } = $"Version {AppVersion.Current}";

    public SettingsViewModel(AppHost host)
    {
        _host = host;
        host.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(AppHost.Busy)) return;
            SaveCommand.NotifyCanExecuteChanged();
            TestQuickBooksCommand.NotifyCanExecuteChanged();
        };
        Reload();
    }

    /// <summary>Shows the saved settings. The password is never shown: blank keeps the saved one.</summary>
    public void Reload()
    {
        var c = _host.Config;
        (Server, Port, Database, User, Password) = (c.Server, c.Port, c.Database, c.User, "");
        (CompanyFile, Timeout, ApiUrl, Theme, Error) = (c.CompanyFile, c.RequestTimeoutSeconds, c.ApiUrl, c.Theme, null);
        CompareWithApi();
    }

    private void CompareWithApi()
    {
        ApiWarning = null;
        if (!File.Exists(AppPaths.ApiSettingsFile)) return;
        try
        {
            var names = ApiSettings.Differences(_host.Config, ApiSettings.Parse(File.ReadAllText(AppPaths.ApiSettingsFile)));
            if (names.Count > 0)
                ApiWarning = $"The API uses different database settings: {string.Join(", ", names)}. Bills from the scanner app may not appear here.";
        }
        catch (Exception ex) { Log.Warning(ex, "The API settings could not be compared"); }
    }

    /// <summary>The settings on screen, or null after showing what is wrong.</summary>
    private SyncConfig? Read()
    {
        var file = CompanyFile.Trim().Trim('"');
        Error = string.IsNullOrWhiteSpace(Server) ? "Enter the database server."
              : Port is not (>= 1 and <= 65535) ? "The port must be between 1 and 65535."
              : string.IsNullOrWhiteSpace(Database) ? "Enter the database name."
              : string.IsNullOrWhiteSpace(User) ? "Enter the database user."
              : Timeout is not (>= 30 and <= 1800) ? "The request timeout must be between 30 and 1800 seconds."
              : ApiCheck.Clean(ApiUrl) is null ? $"Enter the API address like {ApiCheck.DefaultUrl}."
              : file.Length > 0 && !File.Exists(file) ? "The company file was not found. Leave it blank to use the file open in QuickBooks."
              : null;
        if (Error is not null) return null;
        var config = new SyncConfig
        {
            Server = Server.Trim(), Port = (uint)Port!.Value, Database = Database.Trim(), User = User.Trim(),
            CompanyFile = file, RequestTimeoutSeconds = (int)Timeout!.Value, ApiUrl = ApiCheck.Clean(ApiUrl)!, Theme = Theme,
        };
        if (Password.Length > 0) config.Password = Password;
        else config.ProtectedPassword = _host.Config.ProtectedPassword;
        return config;
    }

    private bool Free => !_host.Busy;

    [RelayCommand(CanExecute = nameof(Free))]
    private void Save()
    {
        if (Read() is not { } config) return;
        try { _host.Save(config); }
        catch (Exception ex) { Log.Error(ex, "Saving settings failed"); _host.Notify("Settings were not saved", ex.Message, error: true); return; }
        Reload();
        _host.Notify("Settings saved", "They are used from now on.");
    }

    [RelayCommand]
    private void Browse()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Choose the QuickBooks company file", Filter = "QuickBooks company files (*.qbw)|*.qbw" };
        if (dialog.ShowDialog() == true) CompanyFile = dialog.FileName;
    }

    [RelayCommand]
    private async Task TestDatabase()
    {
        if (Read() is not { } config) return;
        try
        {
            var version = await Task.Run(async () =>
            {
                await using var conn = new MySqlConnection(config.ConnectionString);
                await conn.OpenAsync();
                return conn.ServerVersion;
            });
            Log.Information("Database test: connected to {Database} on {Server}:{Port} as {User}", config.Database, config.Server, config.Port, config.User);
            _host.Notify("Database connected", $"{config.Database} on {config.Server}, MySQL {version}.");
        }
        catch (Exception ex)
        {
            Log.Warning("Database test failed for {Database} on {Server}:{Port} as {User}: {Error}", config.Database, config.Server, config.Port, config.User, ex.Message);
            _host.Notify("Database not connected", ex.Message, error: true);
        }
    }

    [RelayCommand(CanExecute = nameof(Free))]
    private async Task TestQuickBooks()
    {
        if (Read() is not { } config) return;
        try
        {
            if (await _host.WithQuickBooksAsync((_, _, _) => Task.CompletedTask, config))
                _host.Notify("QuickBooks is connected", _host.QuickBooksText);
        }
        catch (Exception ex) { _host.Notify("QuickBooks is not connected", ex.Message, error: true); }
    }
}
