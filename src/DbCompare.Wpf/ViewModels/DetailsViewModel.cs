using CommunityToolkit.Mvvm.ComponentModel;
using DbCompare.Application.Connections;
using DbCompare.Application.Diff;
using DbCompare.Application.Presentation;
using DbCompare.Domain.Comparison;

namespace DbCompare.Wpf.ViewModels;

/// <summary>The right-hand pane: what differs for the selected object, and its Source and Target text side by side.</summary>
public sealed class DetailsViewModel : ObservableObject
{
    private readonly ITextDiffService _diffService;
    private readonly IObjectDefinitionFormatter _formatter;
    private ObjectDifference? _difference;
    private SideBySideDiff _diff = SideBySideDiff.Empty;
    private bool _ignoreWhitespace = true;
    private int _version;

    public DetailsViewModel(ITextDiffService diffService, IObjectDefinitionFormatter formatter)
    {
        _diffService = diffService;
        _formatter = formatter;
    }

    public ObjectDifference? Difference => _difference;

    public bool HasSelection => _difference is not null;

    public string Title => _difference?.QualifiedName ?? string.Empty;

    public string ObjectTypeText => _difference is null ? string.Empty : Labels.ObjectType(_difference.ObjectType);

    public DifferenceStatus? Status => _difference?.Status;

    public string StatusText => _difference is null ? string.Empty : Labels.Status(_difference.Status);

    public IReadOnlyList<PropertyDifference> Properties => _difference?.Differences ?? (IReadOnlyList<PropertyDifference>)[];

    public bool HasProperties => Properties.Count > 0;

    /// <summary>Warnings and the error message, if any, in the order the user should read them.</summary>
    public IReadOnlyList<string> Notes =>
        _difference is null ? [] : new[] { _difference.ErrorMessage }.Where(m => !string.IsNullOrEmpty(m)).Cast<string>().Concat(_difference.Warnings).ToList();

    public bool HasNotes => Notes.Count > 0;

    public SideBySideDiff Diff
    {
        get => _diff;
        private set
        {
            if (SetProperty(ref _diff, value))
                OnPropertyChanged(nameof(DiffSummary));
        }
    }

    public string SourceHeader => _difference is null ? "Source"
        : ObjectDefinitionFormatter.ExistsOn(_difference, DatabaseRole.Source) ? "Source" : "Source (does not exist)";

    public string TargetHeader => _difference is null ? "Target"
        : ObjectDefinitionFormatter.ExistsOn(_difference, DatabaseRole.Target) ? "Target" : "Target (does not exist)";

    public string DiffSummary => _difference is null ? string.Empty
        : !Diff.HasChanges ? (_difference.Status == DifferenceStatus.Modified && Properties.All(p => p.Property != "Definition")
            ? "Text is identical; see the property differences above."
            : "No text differences.")
        : Diff.ChangedLineCount == 1 ? "1 changed line" : $"{Diff.ChangedLineCount} changed lines";

    /// <summary>
    /// Whether the diff view ignores whitespace. The comparison engine already ignores formatting by default,
    /// so this keeps the view consistent with the status shown in the tree.
    /// </summary>
    public bool IgnoreWhitespace
    {
        get => _ignoreWhitespace;
        set
        {
            if (SetProperty(ref _ignoreWhitespace, value))
                _ = RefreshDiffAsync();
        }
    }

    public void Show(ObjectDifference? difference)
    {
        _difference = difference;
        OnPropertyChanged(string.Empty);
        _ = RefreshDiffAsync();
    }

    private async Task RefreshDiffAsync()
    {
        var version = ++_version;
        var difference = _difference;
        if (difference is null)
        {
            Diff = SideBySideDiff.Empty;
            return;
        }

        var ignoreWhitespace = IgnoreWhitespace;
        var source = _formatter.Format(difference, DatabaseRole.Source);
        var target = _formatter.Format(difference, DatabaseRole.Target);
        // Large procedures can take a moment to diff; keep the UI thread free.
        var diff = await Task.Run(() => _diffService.Compute(source, target, ignoreWhitespace));
        if (version == _version)
            Diff = diff;
    }
}

/// <summary>User-facing names for engine enums. Uses the spec's wording: "Missing in Target", "Extra in Target".</summary>
public static class Labels
{
    public static string Status(DifferenceStatus status) => status switch
    {
        DifferenceStatus.Equal => "Equal",
        DifferenceStatus.SourceOnly => "Missing in Target",
        DifferenceStatus.TargetOnly => "Extra in Target",
        DifferenceStatus.Modified => "Modified",
        DifferenceStatus.Error => "Error",
        _ => status.ToString(),
    };

    public static string ObjectType(SchemaObjectType type) => type switch
    {
        SchemaObjectType.StoredProcedure => "Stored procedure",
        SchemaObjectType.PrimaryKey => "Primary key",
        SchemaObjectType.ForeignKey => "Foreign key",
        SchemaObjectType.UniqueConstraint => "Unique constraint",
        SchemaObjectType.CheckConstraint => "Check constraint",
        SchemaObjectType.DefaultConstraint => "Default constraint",
        _ => type.ToString(),
    };

    public static string Category(SchemaObjectType type) => type switch
    {
        SchemaObjectType.Table => "Tables",
        SchemaObjectType.View => "Views",
        SchemaObjectType.StoredProcedure => "Stored procedures",
        SchemaObjectType.Function => "Functions",
        SchemaObjectType.Trigger => "Database triggers",
        _ => type.ToString(),
    };

    public static string Impact(ChangeImpact impact) => impact switch
    {
        ChangeImpact.Alter => "ALTER",
        ChangeImpact.DropAndRecreate => "Drop and recreate",
        ChangeImpact.TableRebuild => "Table rebuild",
        _ => impact.ToString(),
    };
}
