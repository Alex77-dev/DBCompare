namespace DbCompare.Domain.Models;

/// <summary>A column in an index or key. Included columns of an index are kept separately.</summary>
public sealed record IndexColumn(string Name, bool IsDescending = false);

public enum KeyConstraintKind
{
    PrimaryKey,
    Unique,
}

/// <summary>A PRIMARY KEY or UNIQUE constraint, together with the index that enforces it.</summary>
public sealed class KeyConstraint
{
    public required string Name { get; init; }
    public KeyConstraintKind Kind { get; init; }
    public bool IsSystemNamed { get; init; }
    public bool IsClustered { get; init; }
    public IReadOnlyList<IndexColumn> Columns { get; init; } = [];
    public IndexStorageOptions Storage { get; init; } = new();
    public override string ToString() => Name;
}

public enum ReferentialAction
{
    NoAction,
    Cascade,
    SetNull,
    SetDefault,
}

public sealed class ForeignKey
{
    public required string Name { get; init; }
    public bool IsSystemNamed { get; init; }
    public IReadOnlyList<string> Columns { get; init; } = [];
    public required ObjectName ReferencedTable { get; init; }
    public IReadOnlyList<string> ReferencedColumns { get; init; } = [];
    public ReferentialAction OnDelete { get; init; }
    public ReferentialAction OnUpdate { get; init; }
    public bool IsDisabled { get; init; }

    /// <summary>WITH NOCHECK: existing rows were not validated, so the optimizer cannot trust the key.</summary>
    public bool IsNotTrusted { get; init; }

    public bool IsNotForReplication { get; init; }
    public override string ToString() => Name;
}

public sealed class CheckConstraint
{
    public required string Name { get; init; }
    public bool IsSystemNamed { get; init; }
    public required string Definition { get; init; }

    /// <summary>Set for a column-level check constraint.</summary>
    public string? ColumnName { get; init; }

    public bool IsDisabled { get; init; }
    public bool IsNotTrusted { get; init; }
    public bool IsNotForReplication { get; init; }
    public override string ToString() => Name;
}

public sealed class DefaultConstraint
{
    public required string Name { get; init; }
    public bool IsSystemNamed { get; init; }
    public required string ColumnName { get; init; }
    public required string Definition { get; init; }
    public override string ToString() => Name;
}
