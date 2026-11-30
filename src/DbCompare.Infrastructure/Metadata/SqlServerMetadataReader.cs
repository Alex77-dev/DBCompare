using System.Data;
using System.Data.Common;
using System.Diagnostics;
using DbCompare.Application.Connections;
using DbCompare.Application.Interfaces;
using DbCompare.Domain.Models;
using DbCompare.Infrastructure.SqlServer;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace DbCompare.Infrastructure.Metadata;

/// <summary>
/// Reads a schema snapshot from SQL Server's catalog views in one round trip. It only issues the SELECT batch in
/// <see cref="SqlServerMetadataQueries"/>, so it is safe to point at production databases.
/// </summary>
public sealed class SqlServerMetadataReader(IDatabaseConnectionFactory connections, ILogger<SqlServerMetadataReader> logger)
    : IDatabaseMetadataReader
{
    public async Task<DatabaseSchema> ReadSchemaAsync(ConnectionSettings settings, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        progress?.Report("Connecting");
        await using var connection = await connections.OpenAsync(settings, cancellationToken).ConfigureAwait(false);

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = SqlServerMetadataQueries.Batch;
            command.CommandType = CommandType.Text;
            command.CommandTimeout = settings.CommandTimeoutSeconds;

            progress?.Report("Reading metadata");
            await using var reader = await command.ExecuteReaderAsync(CommandBehavior.Default, cancellationToken).ConfigureAwait(false);
            var rows = await ReadRowsAsync(reader, progress, cancellationToken).ConfigureAwait(false);

            progress?.Report("Building model");
            var schema = SchemaAssembler.Build(rows);
            logger.LogInformation(
                "Read metadata from {Database} in {ElapsedMs} ms: {Tables} tables, {Views} views, {Procedures} procedures, {Functions} functions",
                settings.Describe(), stopwatch.ElapsedMilliseconds, schema.Tables.Count, schema.Views.Count, schema.Procedures.Count, schema.Functions.Count);
            return schema;
        }
        catch (SqlException ex)
        {
            throw SqlErrorTranslator.Translate(ex, settings);
        }
    }

    internal static async Task<MetadataRowSet> ReadRowsAsync(DbDataReader r, IProgress<string>? progress, CancellationToken ct)
    {
        DatabaseInfoRow? info = null;
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            info = new DatabaseInfoRow(
                S(r, "server_name"), S(r, "database_name"), S(r, "product_version"), S(r, "edition"),
                I(r, "engine_edition"), I(r, "compatibility_level"), S(r, "collation_name"), B(r, "has_view_definition"));
        }
        if (info is null)
            throw new InvalidOperationException("The database information query returned no rows.");

        var set = new MetadataRowSet { Info = info };

        await Next(r, progress, "tables", ct);
        await ReadAll(r, set.Tables, () => new TableRow(I(r, "object_id"), S(r, "schema_name"), S(r, "name"), B(r, "is_memory_optimized")), ct);

        await Next(r, progress, "columns", ct);
        await ReadAll(r, set.Columns, () => new ColumnRow(
            I(r, "object_id"), I(r, "column_id"), S(r, "name"), S(r, "type_name"), NS(r, "type_schema"),
            Sh(r, "max_length"), By(r, "precision"), By(r, "scale"), B(r, "is_nullable"), B(r, "is_identity"),
            ND(r, "seed_value"), ND(r, "increment_value"), B(r, "is_computed"), NS(r, "computed_definition"), B(r, "is_persisted"),
            NS(r, "collation_name"), B(r, "is_rowguidcol"), B(r, "is_sparse"),
            NS(r, "default_name"), NS(r, "default_definition"), NB(r, "default_is_system_named")), ct);

        await Next(r, progress, "keys", ct);
        await ReadAll(r, set.KeyConstraints, () => new KeyConstraintRow(
            I(r, "parent_object_id"), S(r, "name"), S(r, "type").Trim(), B(r, "is_system_named"), I(r, "index_id"), By(r, "index_type"),
            By(r, "fill_factor"), B(r, "is_padded"), B(r, "ignore_dup_key"), B(r, "allow_row_locks"), B(r, "allow_page_locks")), ct);

        await Next(r, progress, "indexes", ct);
        await ReadAll(r, set.Indexes, () => new IndexRow(
            I(r, "object_id"), I(r, "index_id"), S(r, "name"), By(r, "type"), B(r, "is_unique"), NS(r, "filter_definition"), B(r, "is_disabled"),
            By(r, "fill_factor"), B(r, "is_padded"), B(r, "ignore_dup_key"), B(r, "allow_row_locks"), B(r, "allow_page_locks")), ct);

        await Next(r, progress, "index columns", ct);
        await ReadAll(r, set.IndexColumns, () => new IndexColumnRow(
            I(r, "object_id"), I(r, "index_id"), S(r, "column_name"), By(r, "key_ordinal"), B(r, "is_descending_key"),
            B(r, "is_included_column"), I(r, "index_column_id")), ct);

        await Next(r, progress, "foreign keys", ct);
        await ReadAll(r, set.ForeignKeys, () => new ForeignKeyRow(
            I(r, "parent_object_id"), I(r, "object_id"), S(r, "name"), B(r, "is_system_named"), S(r, "referenced_schema"), S(r, "referenced_table"),
            By(r, "delete_referential_action"), By(r, "update_referential_action"), B(r, "is_disabled"), B(r, "is_not_trusted"), B(r, "is_not_for_replication")), ct);

        await Next(r, progress, "foreign key columns", ct);
        await ReadAll(r, set.ForeignKeyColumns, () => new ForeignKeyColumnRow(
            I(r, "constraint_object_id"), I(r, "constraint_column_id"), S(r, "parent_column"), S(r, "referenced_column")), ct);

        await Next(r, progress, "check constraints", ct);
        await ReadAll(r, set.CheckConstraints, () => new CheckConstraintRow(
            I(r, "parent_object_id"), S(r, "name"), B(r, "is_system_named"), S(r, "definition"), NS(r, "column_name"),
            B(r, "is_disabled"), B(r, "is_not_trusted"), B(r, "is_not_for_replication")), ct);

        await Next(r, progress, "views, procedures and functions", ct);
        await ReadAll(r, set.Modules, () => new ModuleRow(
            I(r, "object_id"), S(r, "schema_name"), S(r, "name"), S(r, "type"), NS(r, "definition"),
            B(r, "uses_ansi_nulls"), B(r, "uses_quoted_identifier"), B(r, "is_schema_bound"), B(r, "is_encrypted")), ct);

        await Next(r, progress, "triggers", ct);
        await ReadAll(r, set.Triggers, () => new TriggerRow(
            I(r, "object_id"), S(r, "name"), By(r, "parent_class"), I(r, "parent_id"), S(r, "type"), B(r, "is_disabled"),
            B(r, "is_instead_of_trigger"), B(r, "is_not_for_replication"), NS(r, "definition"),
            B(r, "uses_ansi_nulls"), B(r, "uses_quoted_identifier"), B(r, "is_encrypted")), ct);

        await Next(r, progress, "trigger events", ct);
        await ReadAll(r, set.TriggerEvents, () => new TriggerEventRow(I(r, "object_id"), S(r, "type_desc")), ct);

        await Next(r, progress, "parameters", ct);
        await ReadAll(r, set.Parameters, () => new ParameterRow(
            I(r, "object_id"), I(r, "parameter_id"), S(r, "name"), S(r, "type_name"), NS(r, "type_schema"),
            Sh(r, "max_length"), By(r, "precision"), By(r, "scale"), B(r, "is_output"), B(r, "is_readonly")), ct);

        await Next(r, progress, "dependencies", ct);
        await ReadAll(r, set.Dependencies, () => new DependencyRow(I(r, "referencing_id"), I(r, "referenced_id")), ct);

        return set;
    }

    private static async Task Next(DbDataReader r, IProgress<string>? progress, string what, CancellationToken ct)
    {
        if (!await r.NextResultAsync(ct).ConfigureAwait(false))
            throw new InvalidOperationException($"The metadata batch ended before the {what} result set.");
        progress?.Report($"Reading {what}");
    }

    private static async Task ReadAll<T>(DbDataReader r, List<T> target, Func<T> map, CancellationToken ct)
    {
        while (await r.ReadAsync(ct).ConfigureAwait(false))
            target.Add(map());
    }

    private static object? Get(DbDataReader r, string column)
    {
        var value = r.GetValue(r.GetOrdinal(column));
        return value is DBNull ? null : value;
    }

    private static string S(DbDataReader r, string c) => Convert.ToString(Get(r, c)) ?? string.Empty;
    private static string? NS(DbDataReader r, string c) => Get(r, c) is { } v ? Convert.ToString(v) : null;
    private static int I(DbDataReader r, string c) => Convert.ToInt32(Get(r, c) ?? 0);
    private static short Sh(DbDataReader r, string c) => Convert.ToInt16(Get(r, c) ?? 0);
    private static byte By(DbDataReader r, string c) => Convert.ToByte(Get(r, c) ?? 0);
    private static bool B(DbDataReader r, string c) => Convert.ToBoolean(Get(r, c) ?? false);
    private static bool? NB(DbDataReader r, string c) => Get(r, c) is { } v ? Convert.ToBoolean(v) : null;
    private static decimal? ND(DbDataReader r, string c) => Get(r, c) is { } v ? Convert.ToDecimal(v) : null;
}
