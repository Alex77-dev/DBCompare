using System.Text;
using DbCompare.Application.Connections;
using DbCompare.Domain.Comparison;

namespace DbCompare.Application.Presentation;

/// <summary>Builds the text shown in the Source and Target panes of the details view.</summary>
public interface IObjectDefinitionFormatter
{
    /// <summary>The object's text on one side, or null when the object does not exist there.</summary>
    string? Format(ObjectDifference difference, DatabaseRole side);
}

/// <summary>
/// Modules (views, procedures, functions, triggers) show their SQL definition. Tables have no single definition,
/// so they show an outline of their columns, keys, constraints, indexes and triggers built from the comparison
/// result. The outline is for reading and diffing only; script generation is a separate, later concern.
/// </summary>
public sealed class ObjectDefinitionFormatter : IObjectDefinitionFormatter
{
    private static readonly (SchemaObjectType Type, string Heading)[] TableSections =
    [
        (SchemaObjectType.Column, "Columns"),
        (SchemaObjectType.PrimaryKey, "Primary key"),
        (SchemaObjectType.UniqueConstraint, "Unique constraints"),
        (SchemaObjectType.ForeignKey, "Foreign keys"),
        (SchemaObjectType.CheckConstraint, "Check constraints"),
        (SchemaObjectType.DefaultConstraint, "Default constraints"),
        (SchemaObjectType.Index, "Indexes"),
        (SchemaObjectType.Trigger, "Triggers"),
    ];

    public string? Format(ObjectDifference difference, DatabaseRole side)
    {
        if (!ExistsOn(difference, side))
            return null;

        var own = side == DatabaseRole.Source ? difference.SourceDefinition : difference.TargetDefinition;
        if (difference.ObjectType != SchemaObjectType.Table)
            return own ?? (difference.Children.Count > 0 ? Outline(difference, side, header: null) : null);

        return Outline(difference, side, $"TABLE {difference.QualifiedName}");
    }

    private static string Outline(ObjectDifference difference, DatabaseRole side, string? header)
    {
        var text = new StringBuilder();
        if (header is not null)
            text.AppendLine(header);

        foreach (var group in difference.Children.GroupBy(c => c.ObjectType).OrderBy(g => SectionOrder(g.Key)))
        {
            var lines = group
                .Where(c => ExistsOn(c, side))
                .Select(c => Line(c, side))
                .ToList();
            if (lines.Count == 0)
                continue;
            if (text.Length > 0)
                text.AppendLine();
            text.AppendLine(SectionHeading(group.Key));
            foreach (var line in lines)
                text.Append("    ").AppendLine(line);
        }
        return text.ToString().TrimEnd();
    }

    private static string Line(ObjectDifference child, DatabaseRole side)
    {
        var definition = side == DatabaseRole.Source ? child.SourceDefinition : child.TargetDefinition;
        if (string.IsNullOrWhiteSpace(definition))
            return child.Name;

        // Trigger bodies are multi-line; the outline keeps one line per object and the trigger's own node shows the body.
        var firstLine = definition.Replace("\r\n", "\n").Split('\n')[0].Trim();
        var singleLine = firstLine.Length == definition.Trim().Length ? firstLine : firstLine + " ...";
        return singleLine.StartsWith(child.Name, StringComparison.OrdinalIgnoreCase) ? singleLine : $"{child.Name}: {singleLine}";
    }

    public static bool ExistsOn(ObjectDifference difference, DatabaseRole side) => side == DatabaseRole.Source
        ? difference.Status != DifferenceStatus.TargetOnly
        : difference.Status != DifferenceStatus.SourceOnly;

    private static int SectionOrder(SchemaObjectType type)
    {
        var index = Array.FindIndex(TableSections, s => s.Type == type);
        return index < 0 ? int.MaxValue : index;
    }

    public static string SectionHeading(SchemaObjectType type) => type switch
    {
        SchemaObjectType.Parameter => "Parameters",
        _ => TableSections.FirstOrDefault(s => s.Type == type).Heading ?? type.ToString(),
    };
}
