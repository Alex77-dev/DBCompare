namespace DbCompare.Domain.Comparison;

/// <summary>Small helpers that keep the comparers declarative.</summary>
internal static class DifferenceBuilder
{
    public static void Add(this ObjectDifference diff, string property, string? source, string? target,
        ChangeImpact impact = ChangeImpact.Alter, StringComparer? comparer = null)
    {
        if (!(comparer ?? StringComparer.Ordinal).Equals(source ?? string.Empty, target ?? string.Empty))
            diff.Differences.Add(new PropertyDifference(property, source, target, impact));
    }

    public static void Add(this ObjectDifference diff, string property, bool source, bool target,
        ChangeImpact impact = ChangeImpact.Alter)
    {
        if (source != target)
            diff.Differences.Add(new PropertyDifference(property, Yes(source), Yes(target), impact));
    }

    public static void Add<T>(this ObjectDifference diff, string property, T source, T target,
        ChangeImpact impact = ChangeImpact.Alter) where T : struct
    {
        if (!EqualityComparer<T>.Default.Equals(source, target))
            diff.Differences.Add(new PropertyDifference(property, source.ToString(), target.ToString(), impact));
    }

    /// <summary>Sets Status from the object's own differences and its children. Leaves Error and *Only alone.</summary>
    public static ObjectDifference Resolve(this ObjectDifference diff)
    {
        if (diff.Status is DifferenceStatus.Equal or DifferenceStatus.Modified)
        {
            diff.Status = diff.Differences.Count > 0 || diff.Children.Any(c => c.Status != DifferenceStatus.Equal)
                ? DifferenceStatus.Modified
                : DifferenceStatus.Equal;
        }
        return diff;
    }

    public static DifferenceStatus StatusFor(object? source, object? target) =>
        (source, target) switch
        {
            (not null, null) => DifferenceStatus.SourceOnly,
            (null, not null) => DifferenceStatus.TargetOnly,
            _ => DifferenceStatus.Equal,
        };

    public static string Yes(bool value) => value ? "Yes" : "No";

    public static string JoinColumns(IEnumerable<Models.IndexColumn> columns) =>
        string.Join(", ", columns.Select(c => c.IsDescending ? $"{c.Name} DESC" : c.Name));
}
