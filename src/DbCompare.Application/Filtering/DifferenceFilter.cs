using DbCompare.Domain.Comparison;

namespace DbCompare.Application.Filtering;

/// <summary>
/// What the object tree shows. An empty set for types or statuses means "none", not "all", so that unticking
/// every status really hides everything. Use <see cref="ShowAll"/> for the unfiltered view.
/// </summary>
public sealed record DifferenceFilter
{
    public static IReadOnlySet<SchemaObjectType> TopLevelTypes { get; } = new HashSet<SchemaObjectType>
    {
        SchemaObjectType.Table,
        SchemaObjectType.View,
        SchemaObjectType.StoredProcedure,
        SchemaObjectType.Function,
        SchemaObjectType.Trigger,
    };

    public static DifferenceFilter ShowAll { get; } = new()
    {
        ObjectTypes = TopLevelTypes,
        Statuses = Enum.GetValues<DifferenceStatus>().ToHashSet(),
    };

    /// <summary>The spec's default: show what differs, hide what is equal.</summary>
    public static DifferenceFilter DifferencesOnly { get; } = ShowAll with
    {
        Statuses = new HashSet<DifferenceStatus>
        {
            DifferenceStatus.Modified, DifferenceStatus.SourceOnly, DifferenceStatus.TargetOnly, DifferenceStatus.Error,
        },
    };

    public IReadOnlySet<SchemaObjectType> ObjectTypes { get; init; } = new HashSet<SchemaObjectType>();

    public IReadOnlySet<DifferenceStatus> Statuses { get; init; } = new HashSet<DifferenceStatus>();

    /// <summary>Exact schema name (case-insensitive), or null for every schema.</summary>
    public string? Schema { get; init; }

    /// <summary>Substring of the object name or schema-qualified name (case-insensitive), or null/empty for any name.</summary>
    public string? NameContains { get; init; }

    /// <summary>Whether a top-level object (table, view, procedure, function, database trigger) is shown.</summary>
    public bool Matches(ObjectDifference difference)
    {
        if (!ObjectTypes.Contains(difference.ObjectType) || !Statuses.Contains(difference.Status))
            return false;
        if (!string.IsNullOrEmpty(Schema) && !string.Equals(difference.Schema, Schema, StringComparison.OrdinalIgnoreCase))
            return false;
        if (string.IsNullOrWhiteSpace(NameContains))
            return true;
        var term = NameContains.Trim();
        return difference.QualifiedName.Contains(term, StringComparison.OrdinalIgnoreCase)
            || difference.Name.Contains(term, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Whether a child (column, index, constraint, parameter, table trigger) of a shown object is listed.
    /// Only the status filter applies, so "hide Equal" also hides unchanged columns of a modified table.
    /// </summary>
    public bool MatchesChild(ObjectDifference child) => Statuses.Contains(child.Status);

    public IReadOnlyList<ObjectDifference> Apply(IEnumerable<ObjectDifference> objects) => objects.Where(Matches).ToList();

    /// <summary>Distinct schema names in a result, for the schema drop-down.</summary>
    public static IReadOnlyList<string> SchemasIn(IEnumerable<ObjectDifference> objects) =>
        objects.Select(o => o.Schema)
            .Where(s => !string.IsNullOrEmpty(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
            .ToList();
}
