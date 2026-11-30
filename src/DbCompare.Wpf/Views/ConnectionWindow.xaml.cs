using System.Windows;
using DbCompare.Wpf.ViewModels;

namespace DbCompare.Wpf.Views;

public partial class ConnectionWindow : Window
{
    public ConnectionWindow(ConnectionDialogViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        viewModel.CloseRequested += (_, confirmed) => DialogResult = confirmed;
    }
}
