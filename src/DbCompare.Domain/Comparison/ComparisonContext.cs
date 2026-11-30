using DbCompare.Domain.Models;

namespace DbCompare.Domain.Comparison;

/// <summary>Everything a comparer needs besides the two objects: options and facts about both databases.</summary>
public sealed class ComparisonContext
{
    public ComparisonContext(ComparisonOptions options, DatabaseInfo? source = null, DatabaseInfo? target = null)
    {
        Options = options;
        Source = source;
        Target = target;
    }

    public ComparisonOptions Options { get; }
    public DatabaseInfo? Source { get; }
    public DatabaseInfo? Target { get; }

    public StringComparer Names => Options.IdentifierComparer;

    public bool NamesEqual(string? a, string? b) => Names.Equals(a ?? string.Empty, b ?? string.Empty);

    public bool NamesEqual(ObjectName? a, ObjectName? b) =>
        a is null || b is null
            ? a is null && b is null
            : NamesEqual(a.Value.Schema, b.Value.Schema) && NamesEqual(a.Value.Name, b.Value.Name);

    public static ComparisonContext Default { get; } = new(ComparisonOptions.Default);
}
