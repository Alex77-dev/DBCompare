using DbCompare.Application.Connections;

namespace DbCompare.Wpf.Services;

/// <summary>Keeps windows and message boxes out of the ViewModels so they stay testable.</summary>
public interface IDialogService
{
    /// <summary>Shows the connection screen. Returns null when the user cancels.</summary>
    (ConnectionSettings Source, ConnectionSettings Target)? EditConnections(ConnectionSettings? source, ConnectionSettings? target);

    void ShowError(string title, string message);

    void ShowInfo(string title, string message);

    bool Confirm(string title, string message);
}
