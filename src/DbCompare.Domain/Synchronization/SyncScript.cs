using System.Text;
using DbCompare.Domain.Comparison;

namespace DbCompare.Domain.Synchronization;

public enum SyncAction
{
    Create,
    Alter,
    Drop,
    SetState,
}

/// <summary>One object's change: one or more T-SQL batches that run in order.</summary>
public sealed class SyncStep
{
    public required ObjectDifference Difference { get; init; }
    public required SyncAction Action { get; init; }

    /// <summary>One line for the preview, e.g. "Alter procedure dbo.GetUser".</summary>
    public required string Description { get; init; }

    /// <summary>Batches, each sent separately (the equivalent of GO between them). CREATE/ALTER must start its own batch.</summary>
    public required IReadOnlyList<string> Batches { get; init; }

    /// <summary>Drops, or anything else that discards something only Target has.</summary>
    public bool IsDestructive { get; init; }

    /// <summary>False for statements SQL Server refuses inside a transaction. All phase 1 steps can run in one.</summary>
    public bool CanRunInTransaction { get; init; } = true;

    /// <summary>
    /// Target's definition when it was compared. Execution re-reads it and stops if Target changed since,
    /// so a stale comparison can never overwrite someone else's newer change. Null when the object did not exist.
    /// </summary>
    public string? ExpectedTargetDefinition { get; init; }

    /// <summary>The object as Target will see it, for the staleness check: [schema].[name].</summary>
    public required string TargetObjectName { get; init; }

    /// <summary>True for database (DDL) triggers, which live outside sys.objects.</summary>
    public bool IsDatabaseTrigger { get; init; }
}

/// <summary>An object the user selected that cannot be synchronized, and why.</summary>
public sealed record SkippedObject(ObjectDifference Difference, string Reason);

/// <summary>A synchronization plan for one Target. Nothing runs until the user confirms it.</summary>
public sealed class SyncScript
{
    public required string TargetServer { get; init; }
    public required string TargetDatabase { get; init; }
    public IReadOnlyList<SyncStep> Steps { get; init; } = [];
    public IReadOnlyList<SkippedObject> Skipped { get; init; } = [];
    public IReadOnlyList<string> Warnings { get; init; } = [];
    public DateTimeOffset GeneratedAt { get; init; } = DateTimeOffset.Now;

    public bool IsEmpty => Steps.Count == 0;
    public bool HasDestructiveSteps => Steps.Any(s => s.IsDestructive);
    public bool CanRunInSingleTransaction => Steps.All(s => s.CanRunInTransaction);

    /// <summary>
    /// The full script as text, ready to copy, save as .sql, or run in SSMS. It runs in one transaction and stops at
    /// the first error: a failed batch rolls everything back, and SET NOEXEC ON makes the remaining batches compile only.
    /// </summary>
    public string ToSql()
    {
        var sb = new StringBuilder();
        sb.AppendLine("-- DB Compare synchronization script");
        sb.AppendLine($"-- Target:    [{TargetServer}].[{TargetDatabase}]");
        sb.AppendLine($"-- Generated: {GeneratedAt:yyyy-MM-dd HH:mm:ss zzz}");
        sb.AppendLine($"-- Changes:   {Steps.Count}{(HasDestructiveSteps ? $" ({Steps.Count(s => s.IsDestructive)} destructive)" : "")}");
        foreach (var step in Steps)
            sb.AppendLine($"--   {(step.IsDestructive ? "[DESTRUCTIVE] " : "")}{step.Description}");
        foreach (var skipped in Skipped)
            sb.AppendLine($"--   Skipped {skipped.Difference.QualifiedName}: {skipped.Reason}");
        foreach (var warning in Warnings)
            sb.AppendLine($"-- Warning: {warning}");
        sb.AppendLine("--");
        sb.AppendLine("-- Runs as one transaction. If any batch fails, everything is rolled back and nothing changes.");
        sb.AppendLine();
        sb.AppendLine($"USE [{TargetDatabase.Replace("]", "]]")}];");
        sb.AppendLine("GO");
        sb.AppendLine("SET XACT_ABORT ON;");
        sb.AppendLine("SET NOEXEC OFF;");
        sb.AppendLine("BEGIN TRANSACTION;");
        sb.AppendLine("GO");

        foreach (var step in Steps)
        {
            sb.AppendLine();
            sb.AppendLine($"-- {step.Description}");
            foreach (var batch in step.Batches)
            {
                sb.AppendLine(batch.TrimEnd());
                sb.AppendLine("GO");
                sb.AppendLine(StopOnError);
                sb.AppendLine("GO");
            }
        }

        sb.AppendLine();
        sb.AppendLine("IF @@TRANCOUNT > 0 COMMIT TRANSACTION;");
        sb.AppendLine("GO");
        sb.AppendLine("SET NOEXEC OFF;");
        sb.AppendLine("GO");
        return sb.ToString();
    }

    private const string StopOnError =
        "IF @@ERROR <> 0 AND @@TRANCOUNT > 0 ROLLBACK TRANSACTION;\n" +
        "IF @@TRANCOUNT = 0 BEGIN PRINT N'A step failed. The transaction was rolled back; Target is unchanged.'; SET NOEXEC ON; END";
}
