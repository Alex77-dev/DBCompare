namespace DbCompare.Domain.Models;

/// <summary>An object whose body is stored as T-SQL text in sys.sql_modules.</summary>
public abstract class SqlModule
{
    public required ObjectName Name { get; init; }

    /// <summary>
    /// The CREATE statement as stored by SQL Server. Null when the module is encrypted, is a CLR module,
    /// or the login lacks VIEW DEFINITION permission (see <see cref="DefinitionUnavailableReason"/>).
    /// </summary>
    public string? Definition { get; init; }

    public DefinitionUnavailableReason? DefinitionUnavailableReason { get; init; }

    public bool UsesAnsiNulls { get; init; } = true;
    public bool UsesQuotedIdentifier { get; init; } = true;
    public bool IsSchemaBound { get; init; }

    public override string ToString() => Name.ToString();
}

public enum DefinitionUnavailableReason
{
    Encrypted,
    Clr,
    NoPermission,
}

public sealed class View : SqlModule
{
    /// <summary>Indexes on an indexed (schema-bound) view.</summary>
    public IReadOnlyList<TableIndex> Indexes { get; init; } = [];

    /// <summary>INSTEAD OF triggers on the view.</summary>
    public IReadOnlyList<Trigger> Triggers { get; init; } = [];
}

public sealed class Parameter
{
    /// <summary>Includes the leading @.</summary>
    public required string Name { get; init; }
    public int Ordinal { get; init; }
    public required DataType DataType { get; init; }
    public bool IsOutput { get; init; }

    /// <summary>READONLY table-valued parameter.</summary>
    public bool IsReadOnly { get; init; }

    public override string ToString() => $"{Name} {DataType}{(IsOutput ? " OUTPUT" : "")}";
}

public sealed class StoredProcedure : SqlModule
{
    public IReadOnlyList<Parameter> Parameters { get; init; } = [];
}

public enum FunctionKind
{
    Scalar,
    InlineTableValued,
    MultiStatementTableValued,
    ClrScalar,
    ClrTableValued,
    Aggregate,
}

public sealed class SqlFunction : SqlModule
{
    public FunctionKind Kind { get; init; }
    public IReadOnlyList<Parameter> Parameters { get; init; } = [];

    /// <summary>Return type of a scalar function, e.g. "int"; "TABLE" for table-valued functions.</summary>
    public string? ReturnType { get; init; }
}

public enum TriggerScope
{
    Object,
    Database,
}

public sealed class Trigger : SqlModule
{
    public TriggerScope Scope { get; init; }

    /// <summary>The table or view the trigger fires on. Null for database (DDL) triggers.</summary>
    public ObjectName? Parent { get; init; }

    public bool IsInsteadOf { get; init; }
    public bool IsDisabled { get; init; }
    public bool IsNotForReplication { get; init; }

    /// <summary>Firing events, e.g. INSERT, UPDATE, or DDL events such as CREATE_TABLE. Sorted.</summary>
    public IReadOnlyList<string> Events { get; init; } = [];
}
