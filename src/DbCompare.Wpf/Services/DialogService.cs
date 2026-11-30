using System.Windows;
using DbCompare.Application.Connections;
using DbCompare.Domain.Synchronization;
using DbCompare.Wpf.ViewModels;
using DbCompare.Wpf.Views;
using Microsoft.Extensions.DependencyInjection;

namespace DbCompare.Wpf.Services;

public sealed class DialogService(IServiceProvider services) : IDialogService
{
    public (ConnectionSettings Source, ConnectionSettings Target)? EditConnections(ConnectionSettings? source, ConnectionSettings? target)
    {
        var viewModel = services.GetRequiredService<ConnectionDialogViewModel>();
        viewModel.Initialize(source, target);
        var window = new ConnectionWindow(viewModel) { Owner = ActiveWindow() };
        return window.ShowDialog() == true && viewModel.Result is { } result ? result : null;
    }

    public void ShowError(string title, string message) =>
        Show(title, message, MessageBoxButton.OK, MessageBoxImage.Error);

    public void ShowInfo(string title, string message) =>
        Show(title, message, MessageBoxButton.OK, MessageBoxImage.Information);

    public bool Confirm(string title, string message) =>
        Show(title, message, MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;

    public bool ShowSyncPreview(SyncScript script, bool allowUpdate)
    {
        var window = new SyncPreviewWindow(new SyncPreviewViewModel(script, allowUpdate)) { Owner = ActiveWindow() };
        return window.ShowDialog() == true && allowUpdate;
    }

    private static MessageBoxResult Show(string title, string message, MessageBoxButton buttons, MessageBoxImage image)
    {
        var owner = ActiveWindow();
        return owner is null
            ? MessageBox.Show(message, title, buttons, image)
            : MessageBox.Show(owner, message, title, buttons, image);
    }

    private static Window? ActiveWindow() =>
        System.Windows.Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive)
        ?? System.Windows.Application.Current?.MainWindow;
}
