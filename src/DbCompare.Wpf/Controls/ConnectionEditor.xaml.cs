using System.Windows;
using System.Windows.Controls;
using DbCompare.Application.Connections;
using DbCompare.Wpf.ViewModels;

namespace DbCompare.Wpf.Controls;

/// <summary>
/// Edits one connection. The PasswordBox cannot be data-bound (by design, to keep the password out of bindings),
/// so the password is passed to the ViewModel here.
/// </summary>
public partial class ConnectionEditor : UserControl
{
    private ConnectionEditorViewModel? _viewModel;
    private bool _settingPassword;

    public ConnectionEditor()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
            _viewModel.PasswordLoaded -= OnPasswordLoaded;
        _viewModel = e.NewValue as ConnectionEditorViewModel;
        if (_viewModel is null)
            return;
        _viewModel.PasswordLoaded += OnPasswordLoaded;
        Header.Background = (System.Windows.Media.Brush)FindResource(
            _viewModel.Role == DatabaseRole.Source ? "SourceHeaderBrush" : "TargetHeaderBrush");
        OnPasswordLoaded(this, EventArgs.Empty);
    }

    private void OnPasswordLoaded(object? sender, EventArgs e)
    {
        if (_viewModel is null)
            return;
        _settingPassword = true;
        PasswordInput.Password = _viewModel.Password;
        _settingPassword = false;
    }

    private void OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (!_settingPassword && _viewModel is not null)
            _viewModel.Password = PasswordInput.Password;
    }
}
