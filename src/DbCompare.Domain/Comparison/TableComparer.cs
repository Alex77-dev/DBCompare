using DbCompare.Domain.Models;

namespace DbCompare.Domain.Comparison;

public sealed class TableComparer : ITableComparer, ISchemaObjectComparer
{
    private readonly IObjectComparer<Column> _columns;
    private readonly ConstraintComparer _constraints = new();
    private readonly ITriggerComparer _triggers;

    public TableComparer(IObjectComparer<Column>? columns = null, ITriggerComparer? triggers = null)
    {
        _columns = columns ?? new ColumnComparer();
        _triggers = triggers ?? new TriggerComparer();
    }

    public IEnumerable<ObjectDifference> Compare(DatabaseSchema source, DatabaseSchema target, ComparisonContext context) =>
        ObjectMatcher.Match(source.Tables, target.Tables, t => t.Name.ToString(), context.Names)
            .Select(p => Compare(p.Source, p.Target, context));

    public ObjectDifference Compare(Table? source, Table? target, ComparisonContext context)
    {
        var any = source ?? target ?? throw new ArgumentException("Source and target cannot both be null.");
        var diff = new ObjectDifference
        {
            ObjectType = SchemaObjectType.Table,
            Schema = any.Name.Schema,
            Name = any.Name.Name,
            Status = DifferenceBuilder.StatusFor(source, target),
            SourceObject = source,
            TargetObject = target,
        };
        AddKeyWarnings(diff, source, target);
        if (source is null || target is null)
            return diff;

        diff.Add("Memory optimized", source.IsMemoryOptimized, target.IsMemoryOptimized, ChangeImpact.TableRebuild);

        diff.Children.AddRange(CompareColumns(source, target, context));
        diff.Children.AddRange(_constraints.ComparePrimaryKeys(source.PrimaryKey, target.PrimaryKey, context));
        diff.Children.AddRange(_constraints.CompareUniqueConstraints(source.UniqueConstraints, target.UniqueConstraints, context));
        diff.Children.AddRange(_constraints.CompareForeignKeys(source.ForeignKeys, target.ForeignKeys, context));
        diff.Children.AddRange(_constraints.CompareCheckConstraints(source.CheckConstraints, target.CheckConstraints, context));
        diff.Children.AddRange(_constraints.CompareDefaultConstraints(source.DefaultConstraints, target.DefaultConstraints, context));
        diff.Children.AddRange(_constraints.CompareIndexes(source.Indexes, target.Indexes, context));
        if (context.Options.CompareTriggers)
            diff.Children.AddRange(TriggerComparer.CompareChildren(_triggers, source.Triggers, target.Triggers, context));

        diff.Resolve();
        if (diff.RequiresTableRebuild)
            diff.Warnings.Add("Some changes cannot be made with ALTER TABLE (column order, IDENTITY, memory optimization). Synchronizing this table requires rebuilding it.");
        return diff;
    }

    private IEnumerable<ObjectDifference> CompareColumns(Table source, Table target, ComparisonContext context)
    {
        var pairs = ObjectMatcher.Match(source.Columns, target.Columns, c => c.Name, context.Names);
        var moved = context.Options.CompareColumnOrder
            ? FindMovedColumns(source, target, context)
            : new Dictionary<string, (int, int)>();

        foreach (var (s, t) in pairs)
        {
            var columnDiff = _columns.Compare(s, t, context);
            if (s is not null && t is not null && moved.TryGetValue(s.Name, out var position))
            {
                columnDiff.Differences.Add(new("Position", position.Item1.ToString(), position.Item2.ToString(), ChangeImpact.TableRebuild));
                columnDiff.Resolve();
            }
            yield return columnDiff;
        }
    }

    /// <summary>
    /// Finds columns whose order differs, looking only at columns present on both sides so that an added or
    /// dropped column does not make every later column look moved. Columns outside the longest common
    /// subsequence of the two orders are the ones that moved. Returns 1-based positions in each table.
    /// </summary>
    internal static Dictionary<string, (int Source, int Target)> FindMovedColumns(Table source, Table target, ComparisonContext context)
    {
        var shared = new HashSet<string>(target.Columns.Select(c => c.Name), context.Names);
        var a = source.Columns.Where(c => shared.Contains(c.Name)).Select(c => c.Name).ToList();
        var targetSet = new HashSet<string>(a, context.Names);
        var b = target.Columns.Where(c => targetSet.Contains(c.Name)).Select(c => c.Name).ToList();

        var inLcs = LongestCommonSubsequence(a, b, context.Names);
        var result = new Dictionary<string, (int, int)>(context.Names);
        foreach (var name in a.Where(n => !inLcs.Contains(n)))
        {
            int sourcePos = source.Columns.ToList().FindIndex(c => context.Names.Equals(c.Name, name)) + 1;
            int targetPos = target.Columns.ToList().FindIndex(c => context.Names.Equals(c.Name, name)) + 1;
            result[name] = (sourcePos, targetPos);
        }
        return result;
    }

    private static HashSet<string> LongestCommonSubsequence(List<string> a, List<string> b, StringComparer comparer)
    {
        var len = new int[a.Count + 1, b.Count + 1];
        for (int i = a.Count - 1; i >= 0; i--)
        for (int j = b.Count - 1; j >= 0; j--)
            len[i, j] = comparer.Equals(a[i], b[j]) ? len[i + 1, j + 1] + 1 : Math.Max(len[i + 1, j], len[i, j + 1]);

        var result = new HashSet<string>(comparer);
        int x = 0, y = 0;
        while (x < a.Count && y < b.Count)
        {
            if (comparer.Equals(a[x], b[y])) { result.Add(a[x]); x++; y++; }
            else if (len[x + 1, y] >= len[x, y + 1]) x++;
            else y++;
        }
        return result;
    }

    private static void AddKeyWarnings(ObjectDifference diff, Table? source, Table? target)
    {
        foreach (var (table, side) in new[] { (source, "Source"), (target, "Target") })
        {
            if (table is null || table.HasPrimaryKey) continue;
            diff.Warnings.Add(table.GetRowIdentityColumns() is { } key
                ? $"No primary key in {side}. Data comparison will use the unique key ({string.Join(", ", key)})."
                : $"No primary key or usable unique key in {side}. Data comparison needs you to choose key columns.");
        }
    }
}
