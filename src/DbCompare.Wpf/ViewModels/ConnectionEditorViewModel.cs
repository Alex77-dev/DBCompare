using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DbCompare.Application.Connections;
using DbCompare.Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace DbCompare.Wpf.ViewModels;

/// <summary>One side (Source or Target) of the connection screen.</summary>
public sealed partial class ConnectionEditorViewModel : ObservableObject
{
    private readonly IDatabaseConnectionFactory _connections;
    private readonly IConnectionProfileStore _profiles;
    private readonly ILogger _logger;

    private string _server = string.Empty;
    private string _database = string.Empty;
    private bool _useSqlAuthentication;
    private string _userName = string.Empty;
    private string _password = string.Empty;
    private bool _encrypt = true;
    private bool _trustServerCertificate;
    private ConnectionProfile? _selectedProfile;
    private string _profileName = string.Empty;
    private string? _testMessage;
    private bool? _testSucceeded;

    public ConnectionEditorViewModel(
        DatabaseRole role,
        ObservableCollection<ConnectionProfile> sharedProfiles,
        IDatabaseConnectionFactory connections,
        IConnectionProfileStore profiles,
        ILogger logger)
    {
        Role = role;
        Profiles = sharedProfiles;
        _connections = connections;
        _profiles = profiles;
        _logger = logger;
        TestConnectionCommand = new AsyncRelayCommand(TestConnectionAsync, () => IsComplete);
        SaveProfileCommand = new AsyncRelayCommand(SaveProfileAsync, () => IsComplete && !string.IsNullOrWhiteSpace(ProfileName));
        DeleteProfileCommand = new AsyncRelayCommand(DeleteProfileAsync, () => SelectedProfile is not null);
    }

    public DatabaseRole Role { get; }

    public string Title => Role == DatabaseRole.Source ? "Source" : "Target";

    public string Subtitle => Role == DatabaseRole.Source
        ? "Read only. The reference database."
        : "Read only while comparing. Only later sync steps you confirm will change it.";

    public ObservableCollection<ConnectionProfile> Profiles { get; }

    /// <summary>Raised when the password changes from code (a profile was loaded), so the view can update its PasswordBox.</summary>
    public event EventHandler? PasswordLoaded;

    public AsyncRelayCommand TestConnectionCommand { get; }
    public AsyncRelayCommand SaveProfileCommand { get; }
    public AsyncRelayCommand DeleteProfileCommand { get; }

    public string Server
    {
        get => _server;
        set { if (SetProperty(ref _server, value)) InputChanged(); }
    }

    public string Database
    {
        get => _database;
        set { if (SetProperty(ref _database, value)) InputChanged(); }
    }

    public bool UseWindowsAuthentication
    {
        get => !_useSqlAuthentication;
        set => UseSqlAuthentication = !value;
    }

    public bool UseSqlAuthentication
    {
        get => _useSqlAuthentication;
        set
        {
            if (SetProperty(ref _useSqlAuthentication, value))
            {
                OnPropertyChanged(nameof(UseWindowsAuthentication));
                InputChanged();
            }
        }
    }

    public string UserName
    {
        get => _userName;
        set { if (SetProperty(ref _userName, value)) InputChanged(); }
    }

    /// <summary>Set from the PasswordBox. Kept in memory only and never logged.</summary>
    public string Password
    {
        get => _password;
        set { if (SetProperty(ref _password, value)) InputChanged(); }
    }

    public bool Encrypt
    {
        get => _encrypt;
        set { if (SetProperty(ref _encrypt, value)) InputChanged(); }
    }

    public bool TrustServerCertificate
    {
        get => _trustServerCertificate;
        set { if (SetProperty(ref _trustServerCertificate, value)) InputChanged(); }
    }

    public ConnectionProfile? SelectedProfile
    {
        get => _selectedProfile;
        set
        {
            if (!SetProperty(ref _selectedProfile, value))
                return;
            DeleteProfileCommand.NotifyCanExecuteChanged();
            if (value is not null)
                LoadProfile(value);
        }
    }

    public string ProfileName
    {
        get => _profileName;
        set { if (SetProperty(ref _profileName, value)) SaveProfileCommand.NotifyCanExecuteChanged(); }
    }

    public string? TestMessage
    {
        get => _testMessage;
        private set => SetProperty(ref _testMessage, value);
    }

    /// <summary>Null when not tested since the last change, otherwise the outcome of the last test.</summary>
    public bool? TestSucceeded
    {
        get => _testSucceeded;
        private set => SetProperty(ref _testSucceeded, value);
    }

    public bool IsComplete =>
        !string.IsNullOrWhiteSpace(Server)
        && !string.IsNullOrWhiteSpace(Database)
        && (!UseSqlAuthentication || !string.IsNullOrWhiteSpace(UserName));

    /// <summary>Why the settings cannot be used yet, or null when they can.</summary>
    public string? ValidationError =>
        string.IsNullOrWhiteSpace(Server) ? $"Enter the {Title} server name."
        : string.IsNullOrWhiteSpace(Database) ? $"Enter the {Title} database name."
        : UseSqlAuthentication && string.IsNullOrWhiteSpace(UserName) ? $"Enter the {Title} login name for SQL Server authentication."
        : null;

    public ConnectionSettings ToSettings() => new()
    {
        Server = Server.Trim(),
        Database = Database.Trim(),
        Authentication = UseSqlAuthentication ? AuthenticationMode.SqlServer : AuthenticationMode.Windows,
        UserName = UseSqlAuthentication ? UserName.Trim() : null,
        Password = UseSqlAuthentication ? Password : null,
        Encrypt = Encrypt,
        TrustServerCertificate = TrustServerCertificate,
    };

    public void Load(ConnectionSettings settings)
    {
        Server = settings.Server;
        Database = settings.Database;
        UseSqlAuthentication = settings.Authentication == AuthenticationMode.SqlServer;
        UserName = settings.UserName ?? string.Empty;
        Password = settings.Password ?? string.Empty;
        Encrypt = settings.Encrypt;
        TrustServerCertificate = settings.TrustServerCertificate;
        PasswordLoaded?.Invoke(this, EventArgs.Empty);
    }

    private void LoadProfile(ConnectionProfile profile)
    {
        ConnectionSettings settings;
        try
        {
            settings = _profiles.ToSettings(profile);
        }
        catch (Exception ex)
        {
            // DPAPI fails when the profile was saved by another Windows user or machine.
            _logger.LogWarning("Could not decrypt the saved password of profile {Profile}: {Error}", profile.Name, ex.GetType().Name);
            settings = new ConnectionSettings
            {
                Server = profile.Server,
                Database = profile.Database,
                Authentication = profile.Authentication,
                UserName = profile.UserName,
                Encrypt = profile.Encrypt,
                TrustServerCertificate = profile.TrustServerCertificate,
            };
            TestMessage = "The saved password could not be decrypted on this account. Enter it again.";
            TestSucceeded = false;
        }
        Load(settings);
        ProfileName = profile.Name;
    }

    private void InputChanged()
    {
        TestSucceeded = null;
        TestMessage = null;
        OnPropertyChanged(nameof(IsComplete));
        OnPropertyChanged(nameof(ValidationError));
        TestConnectionCommand.NotifyCanExecuteChanged();
        SaveProfileCommand.NotifyCanExecuteChanged();
    }

    private async Task TestConnectionAsync()
    {
        TestSucceeded = null;
        TestMessage = "Connecting...";
        try
        {
            var result = await _connections.TestAsync(ToSettings(), CancellationToken.None);
            TestSucceeded = result.Success;
            TestMessage = result.Success ? $"Connected. SQL Server {result.ServerVersion}." : result.Message;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Connection test for {Role} failed unexpectedly", Role);
            TestSucceeded = false;
            TestMessage = ex.Message;
        }
    }

    private async Task SaveProfileAsync()
    {
        var name = ProfileName.Trim();
        var settings = ToSettings();
        var profile = new ConnectionProfile
        {
            Name = name,
            Server = settings.Server,
            Database = settings.Database,
            Authentication = settings.Authentication,
            UserName = settings.UserName,
            Encrypt = settings.Encrypt,
            TrustServerCertificate = settings.TrustServerCertificate,
        };
        try
        {
            await _profiles.SaveAsync(profile, settings.Password, CancellationToken.None);
            await ReloadProfilesAsync(name);
            TestMessage = settings.Authentication == AuthenticationMode.SqlServer
                ? $"Saved profile \"{name}\". The password is encrypted for your Windows account."
                : $"Saved profile \"{name}\".";
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Saving profile failed");
            TestSucceeded = false;
            TestMessage = $"Could not save the profile: {ex.Message}";
        }
    }

    private async Task DeleteProfileAsync()
    {
        if (SelectedProfile is not { } profile)
            return;
        try
        {
            await _profiles.DeleteAsync(profile.Name, CancellationToken.None);
            await ReloadProfilesAsync(select: null);
            TestMessage = $"Deleted profile \"{profile.Name}\".";
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Deleting profile failed");
            TestMessage = $"Could not delete the profile: {ex.Message}";
        }
    }

    private async Task ReloadProfilesAsync(string? select)
    {
        var loaded = await _profiles.LoadAsync(CancellationToken.None);
        // Both editors share this collection; keep each editor's selection by name.
        Profiles.Clear();
        foreach (var p in loaded)
            Profiles.Add(p);
        _selectedProfile = select is null ? null : Profiles.FirstOrDefault(p => string.Equals(p.Name, select, StringComparison.OrdinalIgnoreCase));
        OnPropertyChanged(nameof(SelectedProfile));
        DeleteProfileCommand.NotifyCanExecuteChanged();
        ProfilesReloaded?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Raised after this editor rewrote the shared profile list, so the other side can restore its selection.</summary>
    public event EventHandler? ProfilesReloaded;

    internal void RestoreSelection(string? name)
    {
        _selectedProfile = name is null ? null : Profiles.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        OnPropertyChanged(nameof(SelectedProfile));
        DeleteProfileCommand.NotifyCanExecuteChanged();
    }
}
