namespace DbCompare.Domain.Models;

/// <summary>A read-only snapshot of everything the comparison engine looks at in one database.</summary>
public sealed class DatabaseSchema
{
    public required DatabaseInfo Info { get; init; }
    public IReadOnlyList<Table> Tables { get; init; } = [];
    public IReadOnlyList<View> Views { get; init; } = [];
    public IReadOnlyList<StoredProcedure> Procedures { get; init; } = [];
    public IReadOnlyList<SqlFunction> Functions { get; init; } = [];

    /// <summary>Database-scoped DDL triggers. DML triggers live on their <see cref="Table"/> or <see cref="View"/>.</summary>
    public IReadOnlyList<Trigger> DatabaseTriggers { get; init; } = [];

    /// <summary>Object-to-object references from sys.sql_expression_dependencies and foreign keys, for ordering sync scripts.</summary>
    public IReadOnlyList<ObjectDependency> Dependencies { get; init; } = [];
}

/// <summary><see cref="Referencing"/> uses <see cref="Referenced"/>, so Referenced has to exist first.</summary>
public sealed record ObjectDependency(ObjectName Referencing, ObjectName Referenced);
