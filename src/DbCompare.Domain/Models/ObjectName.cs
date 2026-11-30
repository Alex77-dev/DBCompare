namespace DbCompare.Domain.Models;

/// <summary>
/// A schema-qualified object name. Equality is decided by the comparer the engine is
/// configured with (see <see cref="Comparison.ComparisonOptions.IdentifierComparer"/>), not by this type,
/// because SQL Server identifier case sensitivity depends on the database collation.
/// </summary>
public readonly record struct ObjectName(string Schema, string Name)
{
    /// <summary>Used for database-scoped objects (DDL triggers) that have no schema.</summary>
    public static ObjectName Unscoped(string name) => new(string.Empty, name);

    public bool HasSchema => !string.IsNullOrEmpty(Schema);

    /// <summary>[schema].[name], with closing brackets escaped.</summary>
    public string Quoted => HasSchema ? $"{SqlIdentifier.Quote(Schema)}.{SqlIdentifier.Quote(Name)}" : SqlIdentifier.Quote(Name);

    public override string ToString() => HasSchema ? $"{Schema}.{Name}" : Name;
}

public static class SqlIdentifier
{
    public static string Quote(string identifier) => "[" + identifier.Replace("]", "]]") + "]";
}
