namespace DbCompare.Domain.Models;

public sealed class Table
{
    public required ObjectName Name { get; init; }

    /// <summary>Columns in physical order (sys.columns.column_id).</summary>
    public IReadOnlyList<Column> Columns { get; init; } = [];

    public KeyConstraint? PrimaryKey { get; init; }
    public IReadOnlyList<KeyConstraint> UniqueConstraints { get; init; } = [];
    public IReadOnlyList<ForeignKey> ForeignKeys { get; init; } = [];
    public IReadOnlyList<CheckConstraint> CheckConstraints { get; init; } = [];

    /// <summary>Indexes that do not back a primary key or unique constraint.</summary>
    public IReadOnlyList<TableIndex> Indexes { get; init; } = [];

    public IReadOnlyList<Trigger> Triggers { get; init; } = [];

    public bool IsMemoryOptimized { get; init; }

    public IEnumerable<DefaultConstraint> DefaultConstraints =>
        Columns.Where(c => c.Default is not null).Select(c => c.Default!);

    public bool HasPrimaryKey => PrimaryKey is not null;

    /// <summary>
    /// The columns that identify a row, for data comparison and for generating UPDATE/DELETE statements.
    /// Uses the primary key, then the first unique constraint, then the first unique, unfiltered index
    /// whose key columns are all NOT NULL. Returns null when the table has no reliable row identity,
    /// in which case data comparison needs a user-chosen key.
    /// </summary>
    public IReadOnlyList<string>? GetRowIdentityColumns()
    {
        if (PrimaryKey is not null)
            return PrimaryKey.Columns.Select(c => c.Name).ToList();

        bool AllNotNull(IEnumerable<IndexColumn> cols) =>
            cols.All(ic => Columns.FirstOrDefault(c => c.Name == ic.Name) is { IsNullable: false });

        var unique = UniqueConstraints.FirstOrDefault(u => AllNotNull(u.Columns));
        if (unique is not null)
            return unique.Columns.Select(c => c.Name).ToList();

        var index = Indexes.FirstOrDefault(i =>
            i.IsUnique && i.FilterDefinition is null && !i.IsDisabled && AllNotNull(i.KeyColumns));
        return index?.KeyColumns.Select(c => c.Name).ToList();
    }

    public override string ToString() => Name.ToString();
}

public sealed class Column
{
    public required string Name { get; init; }

    /// <summary>sys.columns.column_id. Can have gaps after columns are dropped.</summary>
    public int Ordinal { get; init; }

    public required DataType DataType { get; init; }

    public bool IsNullable { get; init; }

    public bool IsIdentity { get; init; }
    public decimal? IdentitySeed { get; init; }
    public decimal? IdentityIncrement { get; init; }

    public bool IsComputed { get; init; }
    public string? ComputedDefinition { get; init; }
    public bool IsPersisted { get; init; }

    /// <summary>Null for types without collation (int, datetime, ...).</summary>
    public string? Collation { get; init; }

    public bool IsRowGuidCol { get; init; }
    public bool IsSparse { get; init; }

    public DefaultConstraint? Default { get; init; }

    public override string ToString() => $"{Name} {DataType}";
}
