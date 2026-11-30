using DbCompare.Domain.Models;

namespace DbCompare.Domain.Comparison;

/// <summary>Runs every registered category comparer and adds environment warnings.</summary>
public sealed class SchemaComparer : ISchemaComparer
{
    private readonly IReadOnlyList<ISchemaObjectComparer> _comparers;

    public SchemaComparer(IEnumerable<ISchemaObjectComparer> comparers) => _comparers = comparers.ToList();

    /// <summary>The standard set: tables, views, procedures, functions, database triggers.</summary>
    public static SchemaComparer CreateDefault()
    {
        var triggers = new TriggerComparer();
        return new SchemaComparer(
        [
            new TableComparer(triggers: triggers),
            new ViewComparer(triggers),
            new ProcedureComparer(),
            new FunctionComparer(),
            triggers,
        ]);
    }

    public SchemaComparisonResult Compare(DatabaseSchema source, DatabaseSchema target, ComparisonOptions options)
    {
        var context = new ComparisonContext(options, source.Info, target.Info);
        var objects = _comparers
            .SelectMany(c => c.Compare(source, target, context))
            .OrderBy(o => o.ObjectType)
            .ThenBy(o => o.Schema, StringComparer.OrdinalIgnoreCase)
            .ThenBy(o => o.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new SchemaComparisonResult
        {
            Source = source.Info,
            Target = target.Info,
            Objects = objects,
            SourceDependencies = source.Dependencies,
            Warnings = EnvironmentWarnings(source.Info, target.Info),
        };
    }

    public static IReadOnlyList<string> EnvironmentWarnings(DatabaseInfo source, DatabaseInfo target)
    {
        var warnings = new List<string>();
        if (!string.Equals(source.Collation, target.Collation, StringComparison.OrdinalIgnoreCase))
        {
            warnings.Add($"Database collations differ (Source {source.Collation}, Target {target.Collation}). " +
                         "Columns that inherit the default collation will show as different, and string comparisons in data compare may disagree.");
        }
        if (source.MajorVersion > target.MajorVersion && target.MajorVersion > 0)
        {
            warnings.Add($"Source runs a newer SQL Server version ({source.ProductVersion}) than Target ({target.ProductVersion}). " +
                         "Source objects may use syntax or features that Target does not support.");
        }
        if (source.CompatibilityLevel != target.CompatibilityLevel)
        {
            warnings.Add($"Compatibility levels differ (Source {source.CompatibilityLevel}, Target {target.CompatibilityLevel}). " +
                         "The same code can behave differently or fail to compile on Target.");
        }
        if (source.IsAzureSqlDatabase != target.IsAzureSqlDatabase)
        {
            warnings.Add("One database is Azure SQL Database and the other is not. Some features (cross-database references, SQL Agent, filegroups) do not carry over.");
        }
        foreach (var (info, side) in new[] { (source, "Source"), (target, "Target") })
        {
            if (!info.HasViewDefinitionPermission)
                warnings.Add($"The {side} login does not have VIEW DEFINITION permission. Objects it cannot see are reported as missing, and definitions may be unavailable.");
        }
        return warnings;
    }
}
