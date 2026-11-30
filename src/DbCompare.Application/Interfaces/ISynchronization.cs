using DbCompare.Application.Connections;
using DbCompare.Domain.Comparison;
using DbCompare.Domain.Synchronization;

namespace DbCompare.Application.Interfaces;

/// <summary>Builds the SQL that makes Target match Source for the selected differences. Never touches a database.</summary>
public interface ISqlScriptGenerator
{
    /// <summary>Whether this object type and status can be synchronized, and if not, why (for tooltips).</summary>
    bool CanSynchronize(ObjectDifference difference, out string? reason);

    /// <summary>Builds a script for the selected differences, ordered so dependencies exist before what uses them.</summary>
    SyncScript Generate(SchemaComparisonResult comparison, IEnumerable<ObjectDifference> selected);
}

/// <summary>
/// Runs a confirmed script against Target. Call it only after the user has seen the SQL and confirmed;
/// the service never decides on its own to modify a database.
/// </summary>
public interface ISynchronizationService
{
    Task<SyncExecutionResult> ExecuteAsync(
        ConnectionSettings target,
        SyncScript script,
        IProgress<string>? progress,
        CancellationToken cancellationToken);
}

public sealed record SyncExecutionResult(
    bool Success,
    int StepsApplied,
    TimeSpan Duration,
    string Message,
    SyncStep? FailedStep = null)
{
    /// <summary>True when a failure was rolled back, so Target is exactly as it was before.</summary>
    public bool RolledBack { get; init; }
}
