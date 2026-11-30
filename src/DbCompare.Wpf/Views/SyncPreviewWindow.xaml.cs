using System.IO;
using System.Windows;
using DbCompare.Wpf.ViewModels;
using Microsoft.Win32;

namespace DbCompare.Wpf.Views;

public partial class SyncPreviewWindow : Window
{
    private readonly SyncPreviewViewModel _viewModel;

    public SyncPreviewWindow(SyncPreviewViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
    }

    private void OnCopy(object sender, RoutedEventArgs e) => Clipboard.SetText(_viewModel.Sql);

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            FileName = _viewModel.SuggestedFileName,
            DefaultExt = ".sql",
            Filter = "SQL script (*.sql)|*.sql|All files (*.*)|*.*",
        };
        if (dialog.ShowDialog(this) == true)
            File.WriteAllText(dialog.FileName, _viewModel.Sql);
    }

    private void OnUpdate(object sender, RoutedEventArgs e)
    {
        if (_viewModel.CanUpdate)
            DialogResult = true;
    }
}
