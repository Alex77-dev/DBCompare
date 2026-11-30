using DbCompare.Domain.Models;
using DbCompare.Domain.Sql;

namespace DbCompare.Domain.Comparison;

public sealed class ColumnComparer : IObjectComparer<Column>
{
    public ObjectDifference Compare(Column? source, Column? target, ComparisonContext context)
    {
        var any = source ?? target ?? throw new ArgumentException("Source and target cannot both be null.");
        var diff = new ObjectDifference
        {
            ObjectType = SchemaObjectType.Column,
            Name = any.Name,
            Status = DifferenceBuilder.StatusFor(source, target),
            SourceDefinition = source is null ? null : Describe(source),
            TargetDefinition = target is null ? null : Describe(target),
        };
        if (source is null || target is null)
            return diff;

        var o = context.Options;
        CompareDataType(diff, source.DataType, target.DataType);

        diff.Add("Nullable", source.IsNullable, target.IsNullable);

        diff.Add("Identity", source.IsIdentity, target.IsIdentity, ChangeImpact.TableRebuild);
        if (source.IsIdentity && target.IsIdentity)
        {
            if (o.CompareIdentitySeed)
                diff.Add("Identity seed", source.IdentitySeed?.ToString(), target.IdentitySeed?.ToString(), ChangeImpact.TableRebuild);
            diff.Add("Identity increment", source.IdentityIncrement?.ToString(), target.IdentityIncrement?.ToString(), ChangeImpact.TableRebuild);
        }

        diff.Add("Computed", source.IsComputed, target.IsComputed, ChangeImpact.DropAndRecreate);
        if (source.IsComputed && target.IsComputed)
        {
            if (!SqlNormalizer.ExpressionsEqual(source.ComputedDefinition, target.ComputedDefinition, o.Normalization))
                diff.Differences.Add(new("Computed definition", source.ComputedDefinition, target.ComputedDefinition, ChangeImpact.DropAndRecreate));
            diff.Add("Persisted", source.IsPersisted, target.IsPersisted, ChangeImpact.DropAndRecreate);
        }

        if (o.CompareCollation && !CollationsEquivalent(source.Collation, target.Collation, context))
            diff.Differences.Add(new("Collation", source.Collation, target.Collation));

        diff.Add("ROWGUIDCOL", source.IsRowGuidCol, target.IsRowGuidCol);
        diff.Add("Sparse", source.IsSparse, target.IsSparse);

        return diff.Resolve();
    }

    private static void CompareDataType(ObjectDifference diff, DataType s, DataType t)
    {
        bool sameType = string.Equals(s.Name, t.Name, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(s.UserTypeSchema, t.UserTypeSchema, StringComparison.OrdinalIgnoreCase);
        if (!sameType)
        {
            diff.Differences.Add(new("Data type", s.ToSql(), t.ToSql()));
            return;
        }
        if (s.DeclaredLength != t.DeclaredLength)
            diff.Differences.Add(new("Length", LengthText(s), LengthText(t)));
        diff.Add("Precision", s.Precision, t.Precision);
        diff.Add("Scale", s.Scale, t.Scale);
    }

    private static string? LengthText(DataType t) => t.IsMax ? "max" : t.DeclaredLength?.ToString();

    private static bool CollationsEquivalent(string? source, string? target, ComparisonContext context)
    {
        if (string.Equals(source, target, StringComparison.OrdinalIgnoreCase))
            return true;
        return context.Options.TreatDatabaseDefaultCollationAsEqual
               && context.Source is not null && context.Target is not null
               && string.Equals(source, context.Source.Collation, StringComparison.OrdinalIgnoreCase)
               && string.Equals(target, context.Target.Collation, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A one-line description for display, e.g. "nvarchar(50) NOT NULL IDENTITY(1,1)".</summary>
    public static string Describe(Column c)
    {
        var parts = new List<string>();
        if (c.IsComputed)
        {
            parts.Add($"AS {c.ComputedDefinition}");
            if (c.IsPersisted) parts.Add("PERSISTED");
        }
        else
        {
            parts.Add(c.DataType.ToSql());
            if (c.IsSparse) parts.Add("SPARSE");
            if (c.Collation is not null) parts.Add($"COLLATE {c.Collation}");
            if (c.IsIdentity) parts.Add($"IDENTITY({c.IdentitySeed},{c.IdentityIncrement})");
            if (c.IsRowGuidCol) parts.Add("ROWGUIDCOL");
        }
        parts.Add(c.IsNullable ? "NULL" : "NOT NULL");
        if (c.Default is not null) parts.Add($"DEFAULT {c.Default.Definition}");
        return string.Join(" ", parts);
    }
}
