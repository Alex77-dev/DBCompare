using DbCompare.Domain.Models;
using DbCompare.Domain.Sql;

namespace DbCompare.Domain.Comparison;

/// <summary>Shared logic for objects stored as T-SQL text.</summary>
internal static class ModuleComparison
{
    public static ObjectDifference Start(SchemaObjectType type, SqlModule? source, SqlModule? target)
    {
        var any = source ?? target ?? throw new ArgumentException("Source and target cannot both be null.");
        string? error = null;
        if (source is not null && target is not null)
        {
            error = Unavailable(source, "Source") ?? Unavailable(target, "Target");
        }
        return new ObjectDifference
        {
            ObjectType = type,
            Schema = any.Name.Schema,
            Name = any.Name.Name,
            Status = error is not null ? DifferenceStatus.Error : DifferenceBuilder.StatusFor(source, target),
            SourceDefinition = DisplayDefinition(source),
            TargetDefinition = DisplayDefinition(target),
            ErrorMessage = error,
            SourceObject = source,
            TargetObject = target,
        };
    }

    private static string? Unavailable(SqlModule module, string side) => module.DefinitionUnavailableReason switch
    {
        DefinitionUnavailableReason.Encrypted => $"The definition is encrypted in {side} (WITH ENCRYPTION), so it cannot be compared.",
        DefinitionUnavailableReason.Clr => $"This is a CLR module in {side}; its body is in an assembly and is not compared.",
        DefinitionUnavailableReason.NoPermission => $"The {side} login lacks VIEW DEFINITION permission on this object.",
        _ => null,
    };

    /// <summary>
    /// The definition as stored, except that a stale header name (left behind by sp_rename, which does not update
    /// sys.sql_modules) is replaced with the object's real name, so the panes never show a name neither side has.
    /// </summary>
    internal static string? DisplayDefinition(SqlModule? module)
    {
        if (module?.Definition is not { } definition || !ModuleHeader.TryParse(definition, out var header))
            return module?.Definition;
        return header!.NameMatches(module.Name.Schema, module.Name.Name) ? definition : header.WithName(definition, module.Name.Quoted);
    }

    private static string? CanonicalHeader(string? definition, string name) =>
        ModuleHeader.TryParse(definition, out var header) ? header!.WithCanonicalHeader(definition!, name) : definition;

    /// <summary>Compares definition text and SET options. Returns false when the comparison cannot continue.</summary>
    public static bool CompareBody(ObjectDifference diff, SqlModule source, SqlModule target, ComparisonContext context)
    {
        if (diff.Status == DifferenceStatus.Error)
            return false;
        // The header only says which object this is, which the match already settled: compare both definitions as if
        // they named the same object the same way, so "CREATE PROC usp_X" vs "CREATE PROCEDURE [dbo].[usp_X]",
        // or a stale name left by sp_rename, is no difference.
        var name = source.Name.Quoted;
        if (!SqlNormalizer.ModulesEqual(CanonicalHeader(source.Definition, name), CanonicalHeader(target.Definition, name), context.Options.Normalization))
            diff.Differences.Add(new("Definition", null, null));
        diff.Add("ANSI_NULLS", source.UsesAnsiNulls, target.UsesAnsiNulls);
        diff.Add("QUOTED_IDENTIFIER", source.UsesQuotedIdentifier, target.UsesQuotedIdentifier);
        return true;
    }

    public static IEnumerable<ObjectDifference> CompareParameters(
        IReadOnlyList<Parameter> source, IReadOnlyList<Parameter> target, ComparisonContext context) =>
        ObjectMatcher.Match(source, target, p => p.Name, context.Names).Select(pair =>
        {
            var (s, t) = pair;
            var any = (s ?? t)!;
            var diff = new ObjectDifference
            {
                ObjectType = SchemaObjectType.Parameter,
                Name = any.Name,
                Status = DifferenceBuilder.StatusFor(s, t),
                SourceDefinition = s?.ToString(),
                TargetDefinition = t?.ToString(),
            };
            if (s is null || t is null) return diff;
            diff.Add("Position", s.Ordinal, t.Ordinal);
            diff.Add("Data type", s.DataType.ToSql(), t.DataType.ToSql(), comparer: StringComparer.OrdinalIgnoreCase);
            diff.Add("Direction", s.IsOutput ? "OUTPUT" : "INPUT", t.IsOutput ? "OUTPUT" : "INPUT");
            diff.Add("READONLY", s.IsReadOnly, t.IsReadOnly);
            return diff.Resolve();
        });

    /// <summary>Applies a category comparer to two lists of top level modules matched by schema-qualified name.</summary>
    public static IEnumerable<ObjectDifference> MatchAndCompare<T>(
        IEnumerable<T> source, IEnumerable<T> target, IObjectComparer<T> comparer, ComparisonContext context)
        where T : SqlModule =>
        ObjectMatcher.Match(source, target, m => m.Name.ToString(), context.Names)
            .Select(p => comparer.Compare(p.Source, p.Target, context));
}

public sealed class ViewComparer : IViewComparer, ISchemaObjectComparer
{
    private readonly ConstraintComparer _constraints = new();
    private readonly ITriggerComparer _triggers;

    public ViewComparer(ITriggerComparer? triggers = null) => _triggers = triggers ?? new TriggerComparer();

    public ObjectDifference Compare(View? source, View? target, ComparisonContext context)
    {
        var diff = ModuleComparison.Start(SchemaObjectType.View, source, target);
        if (source is null || target is null || !ModuleComparison.CompareBody(diff, source, target, context))
            return diff;

        diff.Add("SCHEMABINDING", source.IsSchemaBound, target.IsSchemaBound);
        diff.Children.AddRange(_constraints.CompareIndexes(source.Indexes, target.Indexes, context));
        if (context.Options.CompareTriggers)
            diff.Children.AddRange(TriggerComparer.CompareChildren(_triggers, source.Triggers, target.Triggers, context));
        return diff.Resolve();
    }

    public IEnumerable<ObjectDifference> Compare(DatabaseSchema source, DatabaseSchema target, ComparisonContext context) =>
        ModuleComparison.MatchAndCompare(source.Views, target.Views, this, context);
}

public sealed class ProcedureComparer : IProcedureComparer, ISchemaObjectComparer
{
    public ObjectDifference Compare(StoredProcedure? source, StoredProcedure? target, ComparisonContext context)
    {
        var diff = ModuleComparison.Start(SchemaObjectType.StoredProcedure, source, target);
        if (source is null || target is null)
            return diff;
        // Parameters come from sys.parameters, so they can be compared even when the body is encrypted.
        diff.Children.AddRange(ModuleComparison.CompareParameters(source.Parameters, target.Parameters, context));
        if (!ModuleComparison.CompareBody(diff, source, target, context))
            return diff;
        return diff.Resolve();
    }

    public IEnumerable<ObjectDifference> Compare(DatabaseSchema source, DatabaseSchema target, ComparisonContext context) =>
        ModuleComparison.MatchAndCompare(source.Procedures, target.Procedures, this, context);
}

public sealed class FunctionComparer : IFunctionComparer, ISchemaObjectComparer
{
    public ObjectDifference Compare(SqlFunction? source, SqlFunction? target, ComparisonContext context)
    {
        var diff = ModuleComparison.Start(SchemaObjectType.Function, source, target);
        if (source is null || target is null)
            return diff;
        diff.Children.AddRange(ModuleComparison.CompareParameters(source.Parameters, target.Parameters, context));
        if (!ModuleComparison.CompareBody(diff, source, target, context))
            return diff;

        diff.Add("Function type", source.Kind, target.Kind);
        diff.Add("Return type", source.ReturnType, target.ReturnType, comparer: StringComparer.OrdinalIgnoreCase);
        diff.Add("SCHEMABINDING", source.IsSchemaBound, target.IsSchemaBound);
        return diff.Resolve();
    }

    public IEnumerable<ObjectDifference> Compare(DatabaseSchema source, DatabaseSchema target, ComparisonContext context) =>
        ModuleComparison.MatchAndCompare(source.Functions, target.Functions, this, context);
}

/// <summary>Compares DML triggers (as children of tables and views) and database DDL triggers (top level).</summary>
public sealed class TriggerComparer : ITriggerComparer, ISchemaObjectComparer
{
    public ObjectDifference Compare(Trigger? source, Trigger? target, ComparisonContext context)
    {
        var diff = ModuleComparison.Start(SchemaObjectType.Trigger, source, target);
        if (source is null || target is null)
            return diff;

        // State and events are readable even when the body is not.
        diff.Add("Enabled", !source.IsDisabled, !target.IsDisabled);
        diff.Add("Type", source.IsInsteadOf ? "INSTEAD OF" : "AFTER", target.IsInsteadOf ? "INSTEAD OF" : "AFTER");
        diff.Add("Events", string.Join(", ", source.Events), string.Join(", ", target.Events), comparer: StringComparer.OrdinalIgnoreCase);
        if (!context.NamesEqual(source.Parent, target.Parent))
            diff.Differences.Add(new("Parent", source.Parent?.ToString(), target.Parent?.ToString()));
        diff.Add("NOT FOR REPLICATION", source.IsNotForReplication, target.IsNotForReplication);

        if (!ModuleComparison.CompareBody(diff, source, target, context))
            return diff;
        return diff.Resolve();
    }

    public IEnumerable<ObjectDifference> Compare(DatabaseSchema source, DatabaseSchema target, ComparisonContext context) =>
        context.Options.CompareTriggers
            ? ModuleComparison.MatchAndCompare(source.DatabaseTriggers, target.DatabaseTriggers, this, context)
            : [];

    /// <summary>Triggers on one table or view, matched by name.</summary>
    internal static IEnumerable<ObjectDifference> CompareChildren(
        ITriggerComparer comparer, IEnumerable<Trigger> source, IEnumerable<Trigger> target, ComparisonContext context) =>
        ObjectMatcher.Match(source, target, t => t.Name.Name, context.Names)
            .Select(p => comparer.Compare(p.Source, p.Target, context));
}
