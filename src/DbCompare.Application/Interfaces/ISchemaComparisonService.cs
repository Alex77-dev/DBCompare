using DbCompare.Application.Connections;
using DbCompare.Domain.Comparison;

namespace DbCompare.Application.Interfaces;

/// <summary>The use case the UI calls: read both databases, compare them, return the structured result.</summary>
public interface ISchemaComparisonService
{
    Task<SchemaComparisonResult> CompareAsync(
        ConnectionSettings source,
        ConnectionSettings target,
        ComparisonOptions options,
        IProgress<ComparisonProgress>? progress,
        CancellationToken cancellationToken);
}

public sealed record ComparisonProgress(DatabaseRole? Side, string Message);
