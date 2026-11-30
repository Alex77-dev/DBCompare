using System.Windows;
using DbCompare.Wpf.ViewModels;

namespace DbCompare.Wpf.Views;

public partial class MainWindow : Window
{
    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
