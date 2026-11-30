namespace DbCompare.Domain.Comparison;

public enum DifferenceStatus
{
    Equal,

    /// <summary>Exists only in Source ("Missing in Target").</summary>
    SourceOnly,

    /// <summary>Exists only in Target ("Extra in Target").</summary>
    TargetOnly,

    Modified,

    /// <summary>The object could not be compared, e.g. its definition is encrypted. See <see cref="ObjectDifference.ErrorMessage"/>.</summary>
    Error,
}

public enum SchemaObjectType
{
    Table,
    Column,
    PrimaryKey,
    ForeignKey,
    UniqueConstraint,
    CheckConstraint,
    DefaultConstraint,
    Index,
    View,
    StoredProcedure,
    Function,
    Trigger,
    Parameter,
}

/// <summary>
/// What it would take to make Target match Source for one property. The sync engine (a later phase)
/// uses this to decide between ALTER, drop-and-recreate of the object, or a full table rebuild.
/// </summary>
public enum ChangeImpact
{
    /// <summary>ALTER is enough, or the object is recreated as a whole anyway (views, procedures, ...).</summary>
    Alter,

    /// <summary>The constraint, index or column must be dropped and recreated.</summary>
    DropAndRecreate,

    /// <summary>SQL Server cannot make this change in place (column order, IDENTITY): the table must be rebuilt.</summary>
    TableRebuild,
}

/// <summary>One property that differs between Source and Target.</summary>
public sealed record PropertyDifference(
    string Property,
    string? SourceValue,
    string? TargetValue,
    ChangeImpact Impact = ChangeImpact.Alter)
{
    public override string ToString() => $"{Property}: '{SourceValue}' -> '{TargetValue}'";
}

/// <summary>
/// The comparison result for one object. Tables and views carry their columns, constraints,
/// indexes and triggers as <see cref="Children"/>, which maps directly onto the UI tree.
/// </summary>
public sealed class ObjectDifference
{
    public required SchemaObjectType ObjectType { get; init; }

    /// <summary>Empty for objects without a schema (columns, indexes, DDL triggers).</summary>
    public string Schema { get; init; } = string.Empty;

    public required string Name { get; init; }

    public DifferenceStatus Status { get; set; }

    /// <summary>Display text or SQL for the Source side. Null when the object does not exist in Source.</summary>
    public string? SourceDefinition { get; init; }

    public string? TargetDefinition { get; init; }

    public List<PropertyDifference> Differences { get; } = [];

    public List<ObjectDifference> Children { get; } = [];

    /// <summary>Things the user should know that are not differences, e.g. "table has no primary key".</summary>
    public List<string> Warnings { get; } = [];

    public string? ErrorMessage { get; init; }

    /// <summary>The Source model object (Table, View, StoredProcedure, ...), or null when it exists only in Target.</summary>
    public object? SourceObject { get; init; }

    /// <summary>The Target model object, or null when it exists only in Source.</summary>
    public object? TargetObject { get; init; }

    public string QualifiedName => string.IsNullOrEmpty(Schema) ? Name : $"{Schema}.{Name}";

    /// <summary>The strongest change impact among this object's own differences and its children's.</summary>
    public ChangeImpact HighestImpact =>
        Differences.Select(d => d.Impact)
            .Concat(Children.Where(c => c.Status != DifferenceStatus.Equal).Select(c => c.HighestImpact))
            .DefaultIfEmpty(ChangeImpact.Alter)
            .Max();

    public bool RequiresTableRebuild => HighestImpact == ChangeImpact.TableRebuild;

    /// <summary>Finds a direct child by type and name.</summary>
    public ObjectDifference? Child(SchemaObjectType type, string name) =>
        Children.FirstOrDefault(c => c.ObjectType == type && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

    public override string ToString() => $"{ObjectType} {QualifiedName}: {Status}";
}

/// <summary>The full result of comparing two databases.</summary>
public sealed class SchemaComparisonResult
{
    public required Models.DatabaseInfo Source { get; init; }
    public required Models.DatabaseInfo Target { get; init; }

    /// <summary>Top level objects: tables, views, procedures, functions and database triggers.</summary>
    public IReadOnlyList<ObjectDifference> Objects { get; init; } = [];

    /// <summary>Object dependencies in Source, used to order synchronization steps.</summary>
    public IReadOnlyList<Models.ObjectDependency> SourceDependencies { get; init; } = [];

    /// <summary>Environment warnings: collation, version or compatibility level mismatches.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    public int Count(DifferenceStatus status) => Objects.Count(o => o.Status == status);

    public bool AreIdentical => Objects.All(o => o.Status == DifferenceStatus.Equal);
}
