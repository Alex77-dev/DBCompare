using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DbCompare.Application.Connections;
using DbCompare.Application.Filtering;
using DbCompare.Application.Interfaces;
using DbCompare.Domain.Comparison;
using DbCompare.Wpf.Services;
using Microsoft.Extensions.Logging;

namespace DbCompare.Wpf.ViewModels;

/// <summary>
/// The main window. Orchestrates the compare use case and holds view state (tree, filters, selection).
/// It never compares anything itself: <see cref="ISchemaComparisonService"/> does, and this class only displays the result.
/// </summary>
public sealed class MainViewModel : ObservableObject
{
    private const string AllSchemas = "(All schemas)";

    private readonly ISchemaComparisonService _comparisonService;
    private readonly IDialogService _dialogs;
    private readonly ILogger<MainViewModel> _logger;
    private readonly Dictionary<SchemaObjectType, CategoryNodeViewModel> _categories;
    private List<ObjectNodeViewModel> _objectNodes = [];

    private ConnectionSettings? _source;
    private ConnectionSettings? _target;
    private SchemaComparisonResult? _result;
    private TreeNodeViewModel? _selectedNode;
    private string _status = "Connect to a Source and a Target database to start.";
    private string? _sourceProgress;
    private string? _targetProgress;
    private string _searchText = string.Empty;
    private string _selectedSchema = AllSchemas;
    private bool _suspendFilter;

    public MainViewModel(
        ISchemaComparisonService comparisonService,
        IDialogService dialogs,
        DetailsViewModel details,
        ILogger<MainViewModel> logger)
    {
        _comparisonService = comparisonService;
        _dialogs = dialogs;
        _logger = logger;
        Details = details;

        _categories = DifferenceFilter.TopLevelTypes.ToDictionary(t => t, t => new CategoryNodeViewModel(t, Labels.Category(t)));
        Categories = new ObservableCollection<CategoryNodeViewModel>(
            new[] { SchemaObjectType.Table, SchemaObjectType.View, SchemaObjectType.StoredProcedure, SchemaObjectType.Function, SchemaObjectType.Trigger }
                .Select(t => _categories[t]));

        TypeFilters = Categories.Select(c => new FilterOption<SchemaObjectType>(c.ObjectType, c.DisplayName, true, ApplyFilter)).ToList();
        StatusFilters =
        [
            new(DifferenceStatus.Modified, Labels.Status(DifferenceStatus.Modified), true, ApplyFilter),
            new(DifferenceStatus.SourceOnly, Labels.Status(DifferenceStatus.SourceOnly), true, ApplyFilter),
            new(DifferenceStatus.TargetOnly, Labels.Status(DifferenceStatus.TargetOnly), true, ApplyFilter),
            new(DifferenceStatus.Error, Labels.Status(DifferenceStatus.Error), true, ApplyFilter),
            new(DifferenceStatus.Equal, Labels.Status(DifferenceStatus.Equal), false, ApplyFilter),
        ];
        Schemas.Add(AllSchemas);

        ConnectCommand = new RelayCommand(EditConnections, () => !IsComparing);
        CompareCommand = new AsyncRelayCommand(CompareAsync, () => CanCompare);
        CancelCommand = CompareCommand.CreateCancelCommand();
        CheckAllCommand = new RelayCommand(() => SetVisibleChecks(true), () => HasResult);
        UncheckAllCommand = new RelayCommand(() => SetVisibleChecks(false), () => HasResult);
        ClearFiltersCommand = new RelayCommand(ClearFilters);
        ExpandAllCommand = new RelayCommand(() => SetExpanded(true));
        CollapseAllCommand = new RelayCommand(() => SetExpanded(false));
        CompareCommand.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AsyncRelayCommand.IsRunning))
            {
                OnPropertyChanged(nameof(IsComparing));
                ConnectCommand.NotifyCanExecuteChanged();
            }
        };
    }

    public string Title => "DB Compare";

    public DetailsViewModel Details { get; }

    public ComparisonOptionsViewModel Options { get; } = new();

    public ObservableCollection<CategoryNodeViewModel> Categories { get; }

    public IReadOnlyList<FilterOption<SchemaObjectType>> TypeFilters { get; }

    public IReadOnlyList<FilterOption<DifferenceStatus>> StatusFilters { get; }

    public ObservableCollection<string> Schemas { get; } = [];

    public ObservableCollection<string> EnvironmentWarnings { get; } = [];

    public RelayCommand ConnectCommand { get; }
    public AsyncRelayCommand CompareCommand { get; }
    public ICommand CancelCommand { get; }
    public RelayCommand CheckAllCommand { get; }
    public RelayCommand UncheckAllCommand { get; }
    public RelayCommand ClearFiltersCommand { get; }
    public RelayCommand ExpandAllCommand { get; }
    public RelayCommand CollapseAllCommand { get; }

    public bool IsComparing => CompareCommand.IsRunning;

    public bool CanCompare => _source is not null && _target is not null;

    public bool HasResult => _result is not null;

    public string SourceLabel => _source is null ? "Not connected" : $"{_source.Server} / {_source.Database}";

    public string TargetLabel => _target is null ? "Not connected" : $"{_target.Server} / {_target.Database}";

    public string? SourceDetail => _result?.Source is { } s ? $"SQL Server {s.ProductVersion}, compatibility {s.CompatibilityLevel}" : null;

    public string? TargetDetail => _result?.Target is { } t ? $"SQL Server {t.ProductVersion}, compatibility {t.CompatibilityLevel}" : null;

    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    public string? SourceProgress
    {
        get => _sourceProgress;
        private set => SetProperty(ref _sourceProgress, value);
    }

    public string? TargetProgress
    {
        get => _targetProgress;
        private set => SetProperty(ref _targetProgress, value);
    }

    public int ModifiedCount => _result?.Count(DifferenceStatus.Modified) ?? 0;
    public int SourceOnlyCount => _result?.Count(DifferenceStatus.SourceOnly) ?? 0;
    public int TargetOnlyCount => _result?.Count(DifferenceStatus.TargetOnly) ?? 0;
    public int EqualCount => _result?.Count(DifferenceStatus.Equal) ?? 0;
    public int ErrorCount => _result?.Count(DifferenceStatus.Error) ?? 0;

    public int CheckedCount => _objectNodes.Count(n => n.IsChecked == true);

    public string SelectionSummary => CheckedCount == 1 ? "1 object selected for synchronization" : $"{CheckedCount} objects selected for synchronization";

    public string SearchText
    {
        get => _searchText;
        set { if (SetProperty(ref _searchText, value)) ApplyFilter(); }
    }

    public string SelectedSchema
    {
        get => _selectedSchema;
        set { if (SetProperty(ref _selectedSchema, value ?? AllSchemas)) ApplyFilter(); }
    }

    public TreeNodeViewModel? SelectedNode
    {
        get => _selectedNode;
        set
        {
            if (SetProperty(ref _selectedNode, value))
                Details.Show(value?.Difference);
        }
    }

    public DifferenceFilter CurrentFilter => new()
    {
        ObjectTypes = TypeFilters.Where(f => f.IsChecked).Select(f => f.Value).ToHashSet(),
        Statuses = StatusFilters.Where(f => f.IsChecked).Select(f => f.Value).ToHashSet(),
        Schema = SelectedSchema == AllSchemas ? null : SelectedSchema,
        NameContains = SearchText,
    };

    /// <summary>Called by the window once it is shown: the app opens on the connection screen.</summary>
    public void OnStartup() => EditConnections();

    private void EditConnections()
    {
        var result = _dialogs.EditConnections(_source, _target);
        if (result is not { } connections)
            return;

        _source = connections.Source;
        _target = connections.Target;
        _logger.LogInformation("Connections set. Source {Source}, Target {Target}", _source.Describe(), _target.Describe());
        OnPropertyChanged(nameof(SourceLabel));
        OnPropertyChanged(nameof(TargetLabel));
        OnPropertyChanged(nameof(CanCompare));
        CompareCommand.NotifyCanExecuteChanged();

        // The spec: after connecting, load metadata from both databases.
        if (CompareCommand.CanExecute(null))
            CompareCommand.Execute(null);
    }

    private async Task CompareAsync(CancellationToken cancellationToken)
    {
        if (_source is null || _target is null)
            return;

        var stopwatch = Stopwatch.StartNew();
        Status = "Comparing...";
        SourceProgress = "Starting";
        TargetProgress = "Starting";
        var progress = new Progress<ComparisonProgress>(p =>
        {
            switch (p.Side)
            {
                case DatabaseRole.Source: SourceProgress = p.Message; break;
                case DatabaseRole.Target: TargetProgress = p.Message; break;
                default: SourceProgress = TargetProgress = p.Message; break;
            }
        });

        try
        {
            // The service runs the catalog queries asynchronously; Task.Run keeps the CPU-bound comparison off the UI thread too.
            var options = Options.ToOptions();
            var result = await Task.Run(
                () => _comparisonService.CompareAsync(_source, _target, options, progress, cancellationToken),
                cancellationToken);
            ShowResult(result);
            Status = result.AreIdentical
                ? $"The databases are identical. Compared in {stopwatch.Elapsed.TotalSeconds:0.0} s."
                : $"Compared in {stopwatch.Elapsed.TotalSeconds:0.0} s.";
        }
        catch (OperationCanceledException)
        {
            Status = "Comparison cancelled. The previous result, if any, is still shown.";
        }
        catch (DatabaseAccessException ex)
        {
            Status = "Comparison failed.";
            _dialogs.ShowError("Comparison failed", ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Comparison failed unexpectedly");
            Status = "Comparison failed.";
            _dialogs.ShowError("Comparison failed", $"An unexpected error occurred: {ex.Message}\n\nSee the log for details.");
        }
        finally
        {
            SourceProgress = null;
            TargetProgress = null;
        }
    }

    private void ShowResult(SchemaComparisonResult result)
    {
        foreach (var node in _objectNodes)
            node.CheckChanged -= OnNodeCheckChanged;

        _result = result;
        _objectNodes = result.Objects.Select(o => new ObjectNodeViewModel(o)).ToList();
        foreach (var node in _objectNodes)
        {
            node.CheckChanged += OnNodeCheckChanged;
            if (_categories.TryGetValue(node.Difference.ObjectType, out var category))
                node.Category = category;
        }

        EnvironmentWarnings.Clear();
        foreach (var warning in result.Warnings)
            EnvironmentWarnings.Add(warning);

        _suspendFilter = true;
        var previousSchema = SelectedSchema;
        Schemas.Clear();
        Schemas.Add(AllSchemas);
        foreach (var schema in DifferenceFilter.SchemasIn(result.Objects))
            Schemas.Add(schema);
        SelectedSchema = Schemas.Contains(previousSchema) ? previousSchema : AllSchemas;
        _suspendFilter = false;

        SelectedNode = null;
        ApplyFilter();
        foreach (var category in Categories)
            category.IsExpanded = category.Children.Count > 0;

        OnPropertyChanged(nameof(HasResult));
        OnPropertyChanged(nameof(SourceDetail));
        OnPropertyChanged(nameof(TargetDetail));
        OnPropertyChanged(nameof(ModifiedCount));
        OnPropertyChanged(nameof(SourceOnlyCount));
        OnPropertyChanged(nameof(TargetOnlyCount));
        OnPropertyChanged(nameof(EqualCount));
        OnPropertyChanged(nameof(ErrorCount));
        OnCheckedChanged();
        CheckAllCommand.NotifyCanExecuteChanged();
        UncheckAllCommand.NotifyCanExecuteChanged();
    }

    private void ApplyFilter()
    {
        if (_suspendFilter)
            return;
        var filter = CurrentFilter;
        foreach (var (type, category) in _categories)
        {
            var all = _objectNodes.Where(n => n.Difference.ObjectType == type).ToList();
            var visible = all.Where(n => filter.Matches(n.Difference)).ToList();
            foreach (var node in visible)
                node.ApplyChildFilter(filter);
            category.SetObjects(visible, all.Count);
        }
        OnPropertyChanged(nameof(CurrentFilter));
    }

    private void ClearFilters()
    {
        _suspendFilter = true;
        SearchText = string.Empty;
        SelectedSchema = AllSchemas;
        foreach (var f in TypeFilters) f.IsChecked = true;
        foreach (var f in StatusFilters) f.IsChecked = f.Value != DifferenceStatus.Equal;
        _suspendFilter = false;
        ApplyFilter();
    }

    private void SetVisibleChecks(bool check)
    {
        foreach (var category in Categories)
            category.IsChecked = check;
    }

    private void SetExpanded(bool expanded)
    {
        foreach (var category in Categories)
        {
            category.IsExpanded = expanded;
            foreach (var node in category.Children)
                node.IsExpanded = expanded;
        }
    }

    private void OnNodeCheckChanged(object? sender, EventArgs e) => OnCheckedChanged();

    private void OnCheckedChanged()
    {
        OnPropertyChanged(nameof(CheckedCount));
        OnPropertyChanged(nameof(SelectionSummary));
    }
}

/// <summary>One checkbox in the filter panel.</summary>
public sealed class FilterOption<T>(T value, string label, bool isChecked, Action changed) : ObservableObject
{
    private bool _isChecked = isChecked;

    public T Value { get; } = value;

    public string Label { get; } = label;

    public bool IsChecked
    {
        get => _isChecked;
        set { if (SetProperty(ref _isChecked, value)) changed(); }
    }
}

/// <summary>The comparison options a user is most likely to change. Everything else keeps the engine's defaults.</summary>
public sealed class ComparisonOptionsViewModel : ObservableObject
{
    private bool _ignoreWhitespace = true;
    private bool _ignoreComments;
    private bool _compareColumnOrder = true;
    private bool _compareCollation = true;
    private bool _ignoreSystemNames = true;
    private bool _compareTriggers = true;

    public bool IgnoreWhitespace { get => _ignoreWhitespace; set => SetProperty(ref _ignoreWhitespace, value); }
    public bool IgnoreComments { get => _ignoreComments; set => SetProperty(ref _ignoreComments, value); }
    public bool CompareColumnOrder { get => _compareColumnOrder; set => SetProperty(ref _compareColumnOrder, value); }
    public bool CompareCollation { get => _compareCollation; set => SetProperty(ref _compareCollation, value); }
    public bool IgnoreSystemNames { get => _ignoreSystemNames; set => SetProperty(ref _ignoreSystemNames, value); }
    public bool CompareTriggers { get => _compareTriggers; set => SetProperty(ref _compareTriggers, value); }

    public ComparisonOptions ToOptions() => ComparisonOptions.Default with
    {
        CompareColumnOrder = CompareColumnOrder,
        CompareCollation = CompareCollation,
        IgnoreSystemGeneratedNames = IgnoreSystemNames,
        CompareTriggers = CompareTriggers,
        Normalization = ComparisonOptions.Default.Normalization with
        {
            IgnoreWhitespace = IgnoreWhitespace,
            IgnoreComments = IgnoreComments,
        },
    };
}
