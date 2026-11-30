using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DbCompare.Application.Connections;
using DbCompare.Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace DbCompare.Wpf.ViewModels;

/// <summary>The connection screen: Source and Target side by side, with shared saved profiles.</summary>
public sealed class ConnectionDialogViewModel : ObservableObject
{
    private readonly IConnectionProfileStore _profiles;
    private readonly ILogger<ConnectionDialogViewModel> _logger;
    private string? _error;

    public ConnectionDialogViewModel(
        IDatabaseConnectionFactory connections,
        IConnectionProfileStore profiles,
        ILogger<ConnectionDialogViewModel> logger)
    {
        _profiles = profiles;
        _logger = logger;
        var shared = new ObservableCollection<ConnectionProfile>();
        Source = new ConnectionEditorViewModel(DatabaseRole.Source, shared, connections, profiles, logger);
        Target = new ConnectionEditorViewModel(DatabaseRole.Target, shared, connections, profiles, logger);
        Source.ProfilesReloaded += (_, _) => Target.RestoreSelection(Target.SelectedProfile?.Name);
        Target.ProfilesReloaded += (_, _) => Source.RestoreSelection(Source.SelectedProfile?.Name);
        Profiles = shared;
        ConnectCommand = new RelayCommand(Connect);
        SwapCommand = new RelayCommand(Swap);
    }

    public ConnectionEditorViewModel Source { get; }
    public ConnectionEditorViewModel Target { get; }
    public ObservableCollection<ConnectionProfile> Profiles { get; }

    public RelayCommand ConnectCommand { get; }
    public RelayCommand SwapCommand { get; }

    public string? Error
    {
        get => _error;
        private set => SetProperty(ref _error, value);
    }

    public (ConnectionSettings Source, ConnectionSettings Target)? Result { get; private set; }

    /// <summary>Raised with true when the user confirmed valid connections.</summary>
    public event EventHandler<bool>? CloseRequested;

    public void Initialize(ConnectionSettings? source, ConnectionSettings? target)
    {
        if (source is not null) Source.Load(source);
        if (target is not null) Target.Load(target);
        _ = LoadProfilesAsync();
    }

    private async Task LoadProfilesAsync()
    {
        try
        {
            foreach (var p in await _profiles.LoadAsync(CancellationToken.None))
                Profiles.Add(p);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Loading connection profiles failed");
            Error = "Saved profiles could not be loaded. You can still enter connections by hand.";
        }
    }

    private void Connect()
    {
        Error = Source.ValidationError ?? Target.ValidationError;
        if (Error is not null)
            return;

        var source = Source.ToSettings();
        var target = Target.ToSettings();
        if (string.Equals(source.Server, target.Server, StringComparison.OrdinalIgnoreCase)
            && string.Equals(source.Database, target.Database, StringComparison.OrdinalIgnoreCase))
        {
            Error = "Source and Target point at the same database. Choose two different databases.";
            return;
        }

        Result = (source, target);
        CloseRequested?.Invoke(this, true);
    }

    private void Swap()
    {
        var source = Source.ToSettings();
        var target = Target.ToSettings();
        Source.Load(target);
        Target.Load(source);
        Error = null;
    }
}
