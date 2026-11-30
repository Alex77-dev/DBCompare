namespace DbCompare.Domain.Models;

public enum IndexKind
{
    Clustered,
    NonClustered,
    Xml,
    Spatial,
    ClusteredColumnstore,
    NonClusteredColumnstore,
    Hash,
    Other,
}

/// <summary>Physical options that do not change what an index enforces, only how it is stored.</summary>
public sealed record IndexStorageOptions
{
    /// <summary>0 means the server default (100).</summary>
    public byte FillFactor { get; init; }
    public bool IsPadded { get; init; }
    public bool IgnoreDupKey { get; init; }
    public bool AllowRowLocks { get; init; } = true;
    public bool AllowPageLocks { get; init; } = true;
}

/// <summary>An index on a table or indexed view, excluding those that back PRIMARY KEY or UNIQUE constraints.</summary>
public sealed class TableIndex
{
    public required string Name { get; init; }
    public IndexKind Kind { get; init; }
    public bool IsUnique { get; init; }
    public IReadOnlyList<IndexColumn> KeyColumns { get; init; } = [];

    /// <summary>INCLUDE columns. Their order has no meaning.</summary>
    public IReadOnlyList<string> IncludedColumns { get; init; } = [];

    /// <summary>WHERE clause of a filtered index, without the WHERE keyword.</summary>
    public string? FilterDefinition { get; init; }

    public bool IsDisabled { get; init; }
    public IndexStorageOptions Storage { get; init; } = new();
    public override string ToString() => Name;
}
