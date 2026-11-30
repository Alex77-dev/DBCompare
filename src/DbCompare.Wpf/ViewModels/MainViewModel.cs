using DbCompare.Application.Interfaces;

namespace DbCompare.Wpf.ViewModels;

/// <summary>
/// Talks only to application services. Comparison logic stays in the Domain engine so it can be tested without the UI.
/// </summary>
public sealed class MainViewModel(ISchemaComparisonService comparisonService) : ObservableObject
{
    private string _status = "Phase 1: the comparison engine is ready. The UI arrives in phase 2.";

    // Kept so phase 2 can wire the Compare command without changing the constructor.
    internal ISchemaComparisonService ComparisonService { get; } = comparisonService;

    public string Title => "DB Compare";

    public string Status
    {
        get => _status;
        set => SetProperty(ref _status, value);
    }
}
