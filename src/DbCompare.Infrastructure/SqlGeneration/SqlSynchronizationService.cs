using System.Data;
using System.Data.Common;
using System.Diagnostics;
using DbCompare.Application.Connections;
using DbCompare.Application.Interfaces;
using DbCompare.Domain.Comparison;
using DbCompare.Domain.Sql;
using DbCompare.Domain.Synchronization;
using Microsoft.Extensions.Logging;

namespace DbCompare.Infrastructure.SqlGeneration;

/// <summary>
/// Runs a confirmed <see cref="SyncScript"/> against Target in a single transaction. Before changing anything it checks
/// that every object in Target is still exactly as it was when compared; if not, it stops without changes. Any error
/// rolls the whole script back. Every executed batch is logged.
/// </summary>
public sealed class SqlSynchronizationService(IDatabaseConnectionFactory connections, ILogger<SqlSynchronizationService> logger)
    : ISynchronizationService
{
    public async Task<SyncExecutionResult> ExecuteAsync(
        ConnectionSettings target, SyncScript script, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        if (!string.Equals(script.TargetDatabase, target.Database, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"This script was generated for database [{script.TargetDatabase}], not [{target.Database}]. Compare again before synchronizing.");
        if (!script.CanRunInSingleTransaction)
            throw new NotSupportedException("The script contains steps that cannot run inside a transaction.");

        var stopwatch = Stopwatch.StartNew();
        if (script.IsEmpty)
            return new SyncExecutionResult(true, 0, stopwatch.Elapsed, "Nothing to synchronize.");

        logger.LogWarning("Synchronization started on Target {Target}: {Steps} steps ({Destructive} destructive)",
            target.Describe(), script.Steps.Count, script.Steps.Count(s => s.IsDestructive));

        await using var connection = await connections.OpenAsync(target, cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        SyncStep? current = null;
        int applied = 0;
        try
        {
            progress?.Report("Checking that Target has not changed since the comparison");
            foreach (var step in script.Steps)
            {
                current = step;
                var problem = await CheckUnchangedAsync(connection, transaction, step, target, cancellationToken).ConfigureAwait(false);
                if (problem is not null)
                {
                    await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                    logger.LogWarning("Synchronization stopped before any change: {Problem}", problem);
                    return new SyncExecutionResult(false, 0, stopwatch.Elapsed, problem, step) { RolledBack = true };
                }
            }

            foreach (var step in script.Steps)
            {
                current = step;
                progress?.Report(step.Description);
                foreach (var batch in step.Batches)
                {
                    var batchWatch = Stopwatch.StartNew();
                    await using var command = connection.CreateCommand();
                    command.Transaction = transaction;
                    command.CommandText = batch;
                    command.CommandTimeout = target.CommandTimeoutSeconds;
                    await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                    logger.LogInformation("Executed on {Target} in {ElapsedMs} ms ({Step}):\n{Sql}",
                        target.Describe(), batchWatch.ElapsedMilliseconds, step.Description, batch);
                }
                applied++;
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            logger.LogWarning("Synchronization committed on Target {Target}: {Steps} steps in {ElapsedMs} ms",
                target.Describe(), applied, stopwatch.ElapsedMilliseconds);
            return new SyncExecutionResult(true, applied, stopwatch.Elapsed, $"{applied} change(s) applied to Target.");
        }
        catch (DbException ex)
        {
            await SafeRollbackAsync(transaction).ConfigureAwait(false);
            logger.LogError(ex, "Synchronization failed at {Step} and was rolled back", current?.Description);
            return new SyncExecutionResult(false, 0, stopwatch.Elapsed,
                $"{current?.Description} failed: {ex.Message} The transaction was rolled back; Target is unchanged.", current) { RolledBack = true };
        }
        catch (OperationCanceledException)
        {
            await SafeRollbackAsync(transaction).ConfigureAwait(false);
            logger.LogWarning("Synchronization cancelled and rolled back");
            throw;
        }
    }

    /// <summary>Returns null when Target still matches what was compared, otherwise a message for the user.</summary>
    private static async Task<string?> CheckUnchangedAsync(
        DbConnection connection, DbTransaction transaction, SyncStep step, ConnectionSettings target, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandTimeout = target.CommandTimeoutSeconds;
        var name = command.CreateParameter();
        name.ParameterName = "@name";
        command.Parameters.Add(name);

        if (step.IsDatabaseTrigger)
        {
            name.Value = step.Difference.Name;
            command.CommandText = """
                SELECT TOP (1) 1 AS found, m.definition
                FROM sys.triggers AS t LEFT JOIN sys.sql_modules AS m ON m.object_id = t.object_id
                WHERE t.parent_class = 0 AND t.name = @name
                """;
        }
        else
        {
            name.Value = step.TargetObjectName;
            command.CommandText = "SELECT 1 AS found, OBJECT_DEFINITION(OBJECT_ID(@name)) AS definition WHERE OBJECT_ID(@name) IS NOT NULL";
        }

        bool exists = false;
        string? definition = null;
        await using (var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false))
        {
            if (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                exists = true;
                definition = reader.IsDBNull(1) ? null : reader.GetString(1);
            }
        }

        var display = step.Difference.QualifiedName;
        bool expectedToExist = step.Action != SyncAction.Create;
        if (expectedToExist && !exists)
            return $"{display} no longer exists in Target. Compare again before synchronizing.";
        if (!expectedToExist && exists)
            return $"{display} was created in Target after the comparison. Compare again before synchronizing.";
        if (exists && !SqlNormalizer.ModulesEqual(definition, step.ExpectedTargetDefinition, new SqlNormalizationOptions()))
            return $"{display} was changed in Target after the comparison. Compare again so you can review the new version before overwriting it.";
        return null;
    }

    private static async Task SafeRollbackAsync(DbTransaction transaction)
    {
        try { await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false); }
        catch (InvalidOperationException) { /* already rolled back by SQL Server (XACT_ABORT or severe error) */ }
        catch (DbException) { /* connection broken: SQL Server rolls back on disconnect */ }
    }
}
