using CommunityToolkit.Mvvm.ComponentModel;
using DbCompare.Domain.Synchronization;

namespace DbCompare.Wpf.ViewModels;

/// <summary>
/// The synchronization preview. In View SQL mode it only shows the script. In Update mode it is also the
/// confirmation: it names Target, lists every change, shows the SQL, and for drops requires an extra tick.
/// </summary>
public sealed class SyncPreviewViewModel : ObservableObject
{
    private bool _destructiveConfirmed;

    public SyncPreviewViewModel(SyncScript script, bool allowUpdate)
    {
        Script = script;
        AllowUpdate = allowUpdate && !script.IsEmpty;
        Sql = script.ToSql();
        Steps = script.Steps.Select(s => new StepRow(s.Description, s.IsDestructive)).ToList();
        Skipped = script.Skipped.Select(s => $"{s.Difference.QualifiedName}: {s.Reason}").ToList();
    }

    public SyncScript Script { get; }

    public bool AllowUpdate { get; }

    public string CloseText => AllowUpdate ? "Cancel" : "Close";

    public string Title => AllowUpdate ? "Update Target" : "Synchronization SQL";

    public string TargetLabel => $"{Script.TargetServer} / {Script.TargetDatabase}";

    public string Summary => Script.IsEmpty
        ? "Nothing to synchronize."
        : AllowUpdate
            ? $"These {Script.Steps.Count} change(s) will be made to Target in one transaction. If any step fails, everything is rolled back."
            : $"{Script.Steps.Count} change(s). This window does not change any database.";

    public string Sql { get; }

    public IReadOnlyList<StepRow> Steps { get; }

    public IReadOnlyList<string> Skipped { get; }

    public bool HasSkipped => Skipped.Count > 0;

    public IReadOnlyList<string> Warnings => Script.Warnings;

    public bool HasWarnings => Warnings.Count > 0;

    public bool HasDestructiveSteps => Script.HasDestructiveSteps;

    public string DestructiveText =>
        $"I understand that {Script.Steps.Count(s => s.IsDestructive)} object(s) will be dropped from {TargetLabel}.";

    public bool DestructiveConfirmed
    {
        get => _destructiveConfirmed;
        set
        {
            if (SetProperty(ref _destructiveConfirmed, value))
                OnPropertyChanged(nameof(CanUpdate));
        }
    }

    /// <summary>The Update button is enabled only in Update mode, and for drops only after the extra confirmation.</summary>
    public bool CanUpdate => AllowUpdate && (!HasDestructiveSteps || DestructiveConfirmed);

    public string SuggestedFileName =>
        $"Sync_{Script.TargetDatabase}_{Script.GeneratedAt:yyyyMMdd_HHmmss}.sql";

    public sealed record StepRow(string Description, bool IsDestructive);
}
