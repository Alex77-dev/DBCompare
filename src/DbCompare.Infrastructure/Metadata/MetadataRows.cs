namespace DbCompare.Infrastructure.Metadata;

// Flat rows exactly as the catalog queries return them. Keeping these separate from the domain model lets
// SchemaAssembler be unit tested without a SQL Server.

internal sealed record DatabaseInfoRow(
    string ServerName, string DatabaseName, string ProductVersion, string Edition,
    int EngineEdition, int CompatibilityLevel, string Collation, bool HasViewDefinition);

internal sealed record TableRow(int ObjectId, string Schema, string Name, bool IsMemoryOptimized);

internal sealed record ColumnRow(
    int ObjectId, int ColumnId, string Name, string TypeName, string? TypeSchema,
    short MaxLength, byte Precision, byte Scale, bool IsNullable, bool IsIdentity,
    decimal? SeedValue, decimal? IncrementValue, bool IsComputed, string? ComputedDefinition, bool IsPersisted,
    string? Collation, bool IsRowGuidCol, bool IsSparse,
    string? DefaultName, string? DefaultDefinition, bool? DefaultIsSystemNamed);

internal sealed record KeyConstraintRow(
    int ParentObjectId, string Name, string Type, bool IsSystemNamed, int IndexId, byte IndexType,
    byte FillFactor, bool IsPadded, bool IgnoreDupKey, bool AllowRowLocks, bool AllowPageLocks);

internal sealed record IndexRow(
    int ObjectId, int IndexId, string Name, byte Type, bool IsUnique, string? FilterDefinition, bool IsDisabled,
    byte FillFactor, bool IsPadded, bool IgnoreDupKey, bool AllowRowLocks, bool AllowPageLocks);

internal sealed record IndexColumnRow(
    int ObjectId, int IndexId, string ColumnName, byte KeyOrdinal, bool IsDescending, bool IsIncluded, int IndexColumnId);

internal sealed record ForeignKeyRow(
    int ParentObjectId, int ObjectId, string Name, bool IsSystemNamed, string ReferencedSchema, string ReferencedTable,
    byte DeleteAction, byte UpdateAction, bool IsDisabled, bool IsNotTrusted, bool IsNotForReplication);

internal sealed record ForeignKeyColumnRow(int ConstraintObjectId, int Ordinal, string ParentColumn, string ReferencedColumn);

internal sealed record CheckConstraintRow(
    int ParentObjectId, string Name, bool IsSystemNamed, string Definition, string? ColumnName,
    bool IsDisabled, bool IsNotTrusted, bool IsNotForReplication);

internal sealed record ModuleRow(
    int ObjectId, string Schema, string Name, string Type, string? Definition,
    bool UsesAnsiNulls, bool UsesQuotedIdentifier, bool IsSchemaBound, bool IsEncrypted);

internal sealed record TriggerRow(
    int ObjectId, string Name, byte ParentClass, int ParentId, string Type, bool IsDisabled, bool IsInsteadOf,
    bool IsNotForReplication, string? Definition, bool UsesAnsiNulls, bool UsesQuotedIdentifier, bool IsEncrypted);

internal sealed record TriggerEventRow(int ObjectId, string EventType);

internal sealed record ParameterRow(
    int ObjectId, int ParameterId, string Name, string TypeName, string? TypeSchema,
    short MaxLength, byte Precision, byte Scale, bool IsOutput, bool IsReadOnly);

internal sealed record DependencyRow(int ReferencingId, int ReferencedId);

internal sealed class MetadataRowSet
{
    public required DatabaseInfoRow Info { get; init; }
    public List<TableRow> Tables { get; init; } = [];
    public List<ColumnRow> Columns { get; init; } = [];
    public List<KeyConstraintRow> KeyConstraints { get; init; } = [];
    public List<IndexRow> Indexes { get; init; } = [];
    public List<IndexColumnRow> IndexColumns { get; init; } = [];
    public List<ForeignKeyRow> ForeignKeys { get; init; } = [];
    public List<ForeignKeyColumnRow> ForeignKeyColumns { get; init; } = [];
    public List<CheckConstraintRow> CheckConstraints { get; init; } = [];
    public List<ModuleRow> Modules { get; init; } = [];
    public List<TriggerRow> Triggers { get; init; } = [];
    public List<TriggerEventRow> TriggerEvents { get; init; } = [];
    public List<ParameterRow> Parameters { get; init; } = [];
    public List<DependencyRow> Dependencies { get; init; } = [];
}
