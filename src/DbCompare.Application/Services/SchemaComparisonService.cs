using System.Diagnostics;
using DbCompare.Application.Connections;
using DbCompare.Application.Interfaces;
using DbCompare.Domain.Comparison;
using Microsoft.Extensions.Logging;

namespace DbCompare.Application.Services;

public sealed class SchemaComparisonService(
    IDatabaseMetadataReader reader,
    ISchemaComparer comparer,
    ILogger<SchemaComparisonService> logger) : ISchemaComparisonService
{
    public async Task<SchemaComparisonResult> CompareAsync(
        ConnectionSettings source,
        ConnectionSettings target,
        ComparisonOptions options,
        IProgress<ComparisonProgress>? progress,
        CancellationToken cancellationToken)
    {
        logger.LogInformation("Schema comparison started. Source {Source}, Target {Target}", source.Describe(), target.Describe());
        var stopwatch = Stopwatch.StartNew();

        try
        {
            // Both reads are independent and read-only, so run them together.
            var sourceTask = reader.ReadSchemaAsync(source, Relay(progress, DatabaseRole.Source), cancellationToken);
            var targetTask = reader.ReadSchemaAsync(target, Relay(progress, DatabaseRole.Target), cancellationToken);
            await Task.WhenAll(sourceTask, targetTask).ConfigureAwait(false);

            progress?.Report(new ComparisonProgress(null, "Comparing schemas"));
            var result = comparer.Compare(sourceTask.Result, targetTask.Result, options);

            logger.LogInformation(
                "Schema comparison finished in {ElapsedMs} ms: {Modified} modified, {SourceOnly} only in Source, {TargetOnly} only in Target, {Errors} errors",
                stopwatch.ElapsedMilliseconds,
                result.Count(DifferenceStatus.Modified),
                result.Count(DifferenceStatus.SourceOnly),
                result.Count(DifferenceStatus.TargetOnly),
                result.Count(DifferenceStatus.Error));
            return result;
        }
        catch (OperationCanceledException)
        {
            logger.LogInformation("Schema comparison cancelled after {ElapsedMs} ms", stopwatch.ElapsedMilliseconds);
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Schema comparison failed after {ElapsedMs} ms", stopwatch.ElapsedMilliseconds);
            throw;
        }
    }

    private static IProgress<string>? Relay(IProgress<ComparisonProgress>? progress, DatabaseRole side) =>
        progress is null ? null : new Progress<string>(m => progress.Report(new ComparisonProgress(side, m)));
}
