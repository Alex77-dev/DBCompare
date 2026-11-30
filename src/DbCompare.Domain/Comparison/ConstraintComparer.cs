using DbCompare.Domain.Models;
using DbCompare.Domain.Sql;

namespace DbCompare.Domain.Comparison;

/// <summary>Compares the constraints and indexes of one table (or indexed view).</summary>
public sealed class ConstraintComparer
{
    public IEnumerable<ObjectDifference> ComparePrimaryKeys(KeyConstraint? source, KeyConstraint? target, ComparisonContext context)
    {
        if (source is null && target is null)
            return [];
        // A table has at most one primary key, so the two are paired whatever their names.
        return [CompareKey(source, target, context)];
    }

    public IEnumerable<ObjectDifference> CompareUniqueConstraints(
        IEnumerable<KeyConstraint> source, IEnumerable<KeyConstraint> target, ComparisonContext context) =>
        ObjectMatcher.Match(source, target, k => k.Name, context.Names, StructuralKey(context, (KeyConstraint k) => k.IsSystemNamed, k => DifferenceBuilder.JoinColumns(k.Columns).ToUpperInvariant()))
            .Select(p => CompareKey(p.Source, p.Target, context));

    public IEnumerable<ObjectDifference> CompareForeignKeys(
        IEnumerable<ForeignKey> source, IEnumerable<ForeignKey> target, ComparisonContext context) =>
        ObjectMatcher.Match(source, target, f => f.Name, context.Names, StructuralKey(context, (ForeignKey f) => f.IsSystemNamed, ForeignKeySignature))
            .Select(p => CompareForeignKey(p.Source, p.Target, context));

    public IEnumerable<ObjectDifference> CompareCheckConstraints(
        IEnumerable<CheckConstraint> source, IEnumerable<CheckConstraint> target, ComparisonContext context) =>
        ObjectMatcher.Match(source, target, c => c.Name, context.Names,
                StructuralKey(context, (CheckConstraint c) => c.IsSystemNamed,
                    c => $"{c.ColumnName?.ToUpperInvariant()}|{SqlNormalizer.NormalizeExpression(c.Definition, context.Options.Normalization)}"))
            .Select(p => CompareCheck(p.Source, p.Target, context));

    /// <summary>Defaults are matched by column: a column has at most one, and its name is usually system-generated.</summary>
    public IEnumerable<ObjectDifference> CompareDefaultConstraints(
        IEnumerable<DefaultConstraint> source, IEnumerable<DefaultConstraint> target, ComparisonContext context) =>
        ObjectMatcher.Match(source, target, d => d.ColumnName, context.Names)
            .Select(p => CompareDefault(p.Source, p.Target, context));

    public IEnumerable<ObjectDifference> CompareIndexes(
        IEnumerable<TableIndex> source, IEnumerable<TableIndex> target, ComparisonContext context) =>
        ObjectMatcher.Match(source, target, i => i.Name, context.Names)
            .Select(p => CompareIndex(p.Source, p.Target, context));

    private static Func<T, string?>? StructuralKey<T>(ComparisonContext context, Func<T, bool> isSystemNamed, Func<T, string> key) =>
        context.Options.IgnoreSystemGeneratedNames ? x => isSystemNamed(x) ? key(x) : null : null;

    private static ObjectDifference NewDiff(SchemaObjectType type, string name, object? source, object? target, string? sourceDef, string? targetDef) =>
        new()
        {
            ObjectType = type,
            Name = name,
            Status = DifferenceBuilder.StatusFor(source, target),
            SourceDefinition = sourceDef,
            TargetDefinition = targetDef,
        };

    private static void CompareNames(ObjectDifference diff, string source, bool sourceSystem, string target, bool targetSystem, ComparisonContext context)
    {
        if (context.Options.IgnoreSystemGeneratedNames && sourceSystem && targetSystem)
            return;
        diff.Add("Name", source, target, comparer: context.Names);
    }

    private ObjectDifference CompareKey(KeyConstraint? s, KeyConstraint? t, ComparisonContext context)
    {
        var any = (s ?? t)!;
        var diff = NewDiff(any.Kind == KeyConstraintKind.PrimaryKey ? SchemaObjectType.PrimaryKey : SchemaObjectType.UniqueConstraint,
            any.Name, s, t, s is null ? null : DescribeKey(s), t is null ? null : DescribeKey(t));
        if (s is null || t is null) return diff;

        CompareNames(diff, s.Name, s.IsSystemNamed, t.Name, t.IsSystemNamed, context);
        diff.Add("Clustered", s.IsClustered, t.IsClustered, ChangeImpact.DropAndRecreate);
        diff.Add("Columns", DifferenceBuilder.JoinColumns(s.Columns), DifferenceBuilder.JoinColumns(t.Columns), ChangeImpact.DropAndRecreate, context.Names);
        CompareStorage(diff, s.Storage, t.Storage, context);
        return diff.Resolve();
    }

    private ObjectDifference CompareForeignKey(ForeignKey? s, ForeignKey? t, ComparisonContext context)
    {
        var any = (s ?? t)!;
        var diff = NewDiff(SchemaObjectType.ForeignKey, any.Name, s, t, s is null ? null : DescribeForeignKey(s), t is null ? null : DescribeForeignKey(t));
        if (s is null || t is null) return diff;

        CompareNames(diff, s.Name, s.IsSystemNamed, t.Name, t.IsSystemNamed, context);
        diff.Add("Columns", string.Join(", ", s.Columns), string.Join(", ", t.Columns), ChangeImpact.DropAndRecreate, context.Names);
        if (!context.NamesEqual(s.ReferencedTable, t.ReferencedTable))
            diff.Differences.Add(new("Referenced table", s.ReferencedTable.ToString(), t.ReferencedTable.ToString(), ChangeImpact.DropAndRecreate));
        diff.Add("Referenced columns", string.Join(", ", s.ReferencedColumns), string.Join(", ", t.ReferencedColumns), ChangeImpact.DropAndRecreate, context.Names);
        diff.Add("ON DELETE", s.OnDelete, t.OnDelete, ChangeImpact.DropAndRecreate);
        diff.Add("ON UPDATE", s.OnUpdate, t.OnUpdate, ChangeImpact.DropAndRecreate);
        diff.Add("Enabled", !s.IsDisabled, !t.IsDisabled);
        if (!context.Options.IgnoreNotTrusted)
            diff.Add("Trusted", !s.IsNotTrusted, !t.IsNotTrusted);
        diff.Add("NOT FOR REPLICATION", s.IsNotForReplication, t.IsNotForReplication, ChangeImpact.DropAndRecreate);
        return diff.Resolve();
    }

    private ObjectDifference CompareCheck(CheckConstraint? s, CheckConstraint? t, ComparisonContext context)
    {
        var any = (s ?? t)!;
        var diff = NewDiff(SchemaObjectType.CheckConstraint, any.Name, s, t, s?.Definition, t?.Definition);
        if (s is null || t is null) return diff;

        CompareNames(diff, s.Name, s.IsSystemNamed, t.Name, t.IsSystemNamed, context);
        if (!SqlNormalizer.ExpressionsEqual(s.Definition, t.Definition, context.Options.Normalization))
            diff.Differences.Add(new("Definition", s.Definition, t.Definition, ChangeImpact.DropAndRecreate));
        diff.Add("Enabled", !s.IsDisabled, !t.IsDisabled);
        if (!context.Options.IgnoreNotTrusted)
            diff.Add("Trusted", !s.IsNotTrusted, !t.IsNotTrusted);
        diff.Add("NOT FOR REPLICATION", s.IsNotForReplication, t.IsNotForReplication, ChangeImpact.DropAndRecreate);
        return diff.Resolve();
    }

    private ObjectDifference CompareDefault(DefaultConstraint? s, DefaultConstraint? t, ComparisonContext context)
    {
        var any = (s ?? t)!;
        var diff = NewDiff(SchemaObjectType.DefaultConstraint, any.Name, s, t,
            s is null ? null : $"{s.ColumnName} DEFAULT {s.Definition}", t is null ? null : $"{t.ColumnName} DEFAULT {t.Definition}");
        if (s is null || t is null) return diff;

        CompareNames(diff, s.Name, s.IsSystemNamed, t.Name, t.IsSystemNamed, context);
        if (!SqlNormalizer.ExpressionsEqual(s.Definition, t.Definition, context.Options.Normalization))
            diff.Differences.Add(new("Definition", s.Definition, t.Definition, ChangeImpact.DropAndRecreate));
        return diff.Resolve();
    }

    private ObjectDifference CompareIndex(TableIndex? s, TableIndex? t, ComparisonContext context)
    {
        var any = (s ?? t)!;
        var diff = NewDiff(SchemaObjectType.Index, any.Name, s, t, s is null ? null : DescribeIndex(s), t is null ? null : DescribeIndex(t));
        if (s is null || t is null) return diff;

        diff.Add("Type", s.Kind, t.Kind, ChangeImpact.DropAndRecreate);
        diff.Add("Unique", s.IsUnique, t.IsUnique, ChangeImpact.DropAndRecreate);
        diff.Add("Key columns", DifferenceBuilder.JoinColumns(s.KeyColumns), DifferenceBuilder.JoinColumns(t.KeyColumns), ChangeImpact.DropAndRecreate, context.Names);
        diff.Add("Included columns", SortedList(s.IncludedColumns, context), SortedList(t.IncludedColumns, context), ChangeImpact.DropAndRecreate, context.Names);
        if (!SqlNormalizer.ExpressionsEqual(s.FilterDefinition, t.FilterDefinition, context.Options.Normalization))
            diff.Differences.Add(new("Filter", s.FilterDefinition, t.FilterDefinition, ChangeImpact.DropAndRecreate));
        diff.Add("Enabled", !s.IsDisabled, !t.IsDisabled);
        CompareStorage(diff, s.Storage, t.Storage, context);
        return diff.Resolve();
    }

    private static void CompareStorage(ObjectDifference diff, IndexStorageOptions s, IndexStorageOptions t, ComparisonContext context)
    {
        diff.Add("IGNORE_DUP_KEY", s.IgnoreDupKey, t.IgnoreDupKey);
        diff.Add("ALLOW_ROW_LOCKS", s.AllowRowLocks, t.AllowRowLocks);
        diff.Add("ALLOW_PAGE_LOCKS", s.AllowPageLocks, t.AllowPageLocks);
        if (!context.Options.IgnoreFillFactor)
        {
            // 0 and 100 both mean "fill pages completely".
            diff.Add("FILLFACTOR", s.FillFactor is 0 ? (byte)100 : s.FillFactor, t.FillFactor is 0 ? (byte)100 : t.FillFactor);
            diff.Add("PAD_INDEX", s.IsPadded, t.IsPadded);
        }
    }

    private static string SortedList(IEnumerable<string> names, ComparisonContext context) =>
        string.Join(", ", names.Order(context.Names));

    private static string ForeignKeySignature(ForeignKey f) =>
        $"{string.Join(",", f.Columns)}>{f.ReferencedTable}({string.Join(",", f.ReferencedColumns)})".ToUpperInvariant();

    public static string DescribeKey(KeyConstraint k) =>
        $"{(k.Kind == KeyConstraintKind.PrimaryKey ? "PRIMARY KEY" : "UNIQUE")} {(k.IsClustered ? "CLUSTERED" : "NONCLUSTERED")} ({DifferenceBuilder.JoinColumns(k.Columns)})";

    public static string DescribeForeignKey(ForeignKey f) =>
        $"FOREIGN KEY ({string.Join(", ", f.Columns)}) REFERENCES {f.ReferencedTable} ({string.Join(", ", f.ReferencedColumns)})"
        + (f.OnDelete != ReferentialAction.NoAction ? $" ON DELETE {f.OnDelete}" : "")
        + (f.OnUpdate != ReferentialAction.NoAction ? $" ON UPDATE {f.OnUpdate}" : "");

    public static string DescribeIndex(TableIndex i) =>
        $"{(i.IsUnique ? "UNIQUE " : "")}{i.Kind} ({DifferenceBuilder.JoinColumns(i.KeyColumns)})"
        + (i.IncludedColumns.Count > 0 ? $" INCLUDE ({string.Join(", ", i.IncludedColumns)})" : "")
        + (i.FilterDefinition is not null ? $" WHERE {i.FilterDefinition}" : "");
}
