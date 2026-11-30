using System.Windows.Input;

namespace DbCompare.Wpf.ViewModels;

/// <summary>View-only commands (focus moves) that the window handles itself.</summary>
public static class FocusCommands
{
    public static RoutedCommand FocusSearch { get; } = new(nameof(FocusSearch), typeof(FocusCommands));
}
