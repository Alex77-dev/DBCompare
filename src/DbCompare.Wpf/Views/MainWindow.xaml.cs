using System.Windows;
using System.Windows.Input;
using DbCompare.Wpf.ViewModels;

namespace DbCompare.Wpf.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
        CommandBindings.Add(new CommandBinding(FocusCommands.FocusSearch, (_, _) => { SearchBox.Focus(); SearchBox.SelectAll(); }));
        InputBindings.Add(new KeyBinding(new RelayKeyCommand(DiffView.GoToNextDifference), Key.F8, ModifierKeys.None));
        InputBindings.Add(new KeyBinding(new RelayKeyCommand(DiffView.GoToPreviousDifference), Key.F8, ModifierKeys.Shift));
        // Open on the connection screen once the main window is visible behind it.
        ContentRendered += (_, _) => Dispatcher.BeginInvoke(_viewModel.OnStartup);
    }

    // TreeView.SelectedItem is read-only, so selection is forwarded here instead of bound.
    private void OnTreeSelectionChanged(object sender, RoutedPropertyChangedEventArgs<object> e) =>
        _viewModel.SelectedNode = e.NewValue as TreeNodeViewModel;

    private void OnNextDifference(object sender, RoutedEventArgs e) => DiffView.GoToNextDifference();

    private void OnPreviousDifference(object sender, RoutedEventArgs e) => DiffView.GoToPreviousDifference();

    private sealed class RelayKeyCommand(Action action) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => action();
    }
}
