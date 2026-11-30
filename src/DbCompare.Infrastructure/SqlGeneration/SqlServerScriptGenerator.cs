using DbCompare.Application.Interfaces;
using DbCompare.Domain.Comparison;
using DbCompare.Domain.Models;
using DbCompare.Domain.Sql;
using DbCompare.Domain.Synchronization;

namespace DbCompare.Infrastructure.SqlGeneration;

/// <summary>
/// Generates synchronization SQL for views, stored procedures, functions and triggers. Source's own stored text is
/// reused byte for byte; only the CREATE keyword is changed to CREATE OR ALTER (or ALTER/CREATE on servers older
/// than SQL Server 2016 SP1), so comments and formatting arrive in Target exactly as written in Source.
/// Tables are not synchronized yet.
/// </summary>
public sealed class SqlServerScriptGenerator : ISqlScriptGenerator
{
    private static readonly SchemaObjectType[] ModuleTypes =
        [SchemaObjectType.Function, SchemaObjectType.View, SchemaObjectType.StoredProcedure, SchemaObjectType.Trigger];

    public bool CanSynchronize(ObjectDifference difference, out string? reason)
    {
        reason = Check(difference, out _);
        return reason is null;
    }

    public SyncScript Generate(SchemaComparisonResult comparison, IEnumerable<ObjectDifference> selected)
    {
        bool createOrAlter = SupportsCreateOrAlter(comparison.Target);
        var steps = new List<SyncStep>();
        var skipped = new List<SkippedObject>();
        var warnings = new List<string>();

        foreach (var diff in selected.Distinct())
        {
            if (diff.Status == DifferenceStatus.Equal)
                continue;
            var reason = Check(diff, out var header);
            if (reason is not null)
            {
                skipped.Add(new SkippedObject(diff, reason));
                continue;
            }

            if (diff.Status == DifferenceStatus.TargetOnly)
                steps.Add(DropStep(diff));
            else
                steps.Add(CreateOrAlterStep(diff, header!, createOrAlter, warnings));
        }

        if (comparison.Source.MajorVersion > comparison.Target.MajorVersion && comparison.Target.MajorVersion > 0 && steps.Count > 0)
            warnings.Add($"Source runs a newer SQL Server ({comparison.Source.ProductVersion}) than Target ({comparison.Target.ProductVersion}). Code that uses newer syntax will fail on Target, and the whole script will be rolled back.");

        return new SyncScript
        {
            TargetServer = comparison.Target.ServerName,
            TargetDatabase = comparison.Target.DatabaseName,
            Steps = Order(steps, comparison.SourceDependencies),
            Skipped = skipped,
            Warnings = warnings,
        };
    }

    private static string? Check(ObjectDifference d, out ModuleHeader? header)
    {
        header = null;
        if (!ModuleTypes.Contains(d.ObjectType))
            return d.ObjectType == SchemaObjectType.Table
                ? "Synchronizing tables is not available yet."
                : $"Synchronizing a {Label(d.ObjectType)} on its own is not available yet.";

        switch (d.Status)
        {
            case DifferenceStatus.Equal:
                return "Source and Target are already the same.";
            case DifferenceStatus.Error:
                return d.ErrorMessage ?? "This object could not be compared.";
            case DifferenceStatus.TargetOnly:
                return d.TargetObject is SqlModule ? null : "The Target object is missing from the comparison result.";
        }

        if (d.SourceObject is not SqlModule source)
            return "The Source object is missing from the comparison result.";
        if (source.Definition is null)
            return source.DefinitionUnavailableReason switch
            {
                DefinitionUnavailableReason.Clr => "CLR modules are deployed with their assembly and cannot be scripted from T-SQL.",
                DefinitionUnavailableReason.Encrypted => "The Source definition is encrypted.",
                _ => "The Source definition is not readable (VIEW DEFINITION permission is missing).",
            };
        if (d.TargetObject is SqlModule { Definition: null } target && target.DefinitionUnavailableReason == DefinitionUnavailableReason.Encrypted)
            return "The Target definition is encrypted, so DB Compare cannot check that it has not changed since the comparison.";

        if (!ModuleHeader.TryParse(source.Definition, out header))
            return "The Source definition does not start with a CREATE statement DB Compare recognizes.";
        if (!string.Equals(header!.Name, source.Name.Name, StringComparison.OrdinalIgnoreCase)
            || (header.Schema is not null && source.Name.HasSchema && !string.Equals(header.Schema, source.Name.Schema, StringComparison.OrdinalIgnoreCase)))
            return $"The Source definition is named {string.Join(".", header.NameParts)}, not {source.Name}. The object was probably renamed with sp_rename; recreate it in Source first.";
        return null;
    }

    private static SyncStep CreateOrAlterStep(ObjectDifference d, ModuleHeader header, bool createOrAlter, List<string> warnings)
    {
        var source = (SqlModule)d.SourceObject!;
        var target = d.TargetObject as SqlModule;
        bool exists = target is not null;
        var batches = new List<string>
        {
            $"SET ANSI_NULLS {OnOff(source.UsesAnsiNulls)};\nSET QUOTED_IDENTIFIER {OnOff(source.UsesQuotedIdentifier)};",
        };

        // ALTER FUNCTION cannot change a scalar function into a table-valued one (or back): drop and recreate instead.
        bool kindChange = source is SqlFunction sf && target is SqlFunction tf && sf.Kind != tf.Kind;
        if (kindChange)
        {
            batches.Insert(0, DropStatement(target!));
            warnings.Add($"{source.Name} changes function type, so it is dropped and recreated. Permissions granted on it in Target must be granted again.");
        }

        var verb = kindChange || !exists ? "CREATE" : createOrAlter ? "CREATE OR ALTER" : "ALTER";
        batches.Add(header.WithVerb(source.Definition!, verb).TrimEnd());

        if (source is Trigger trigger)
        {
            bool targetDisabled = (target as Trigger)?.IsDisabled ?? false;
            // ALTER TRIGGER does not change enabled state reliably across versions, so state it explicitly when it matters.
            if (trigger.IsDisabled || targetDisabled)
                batches.Add($"{(trigger.IsDisabled ? "DISABLE" : "ENABLE")} TRIGGER {TriggerTarget(trigger)};");
        }

        var action = exists ? SyncAction.Alter : SyncAction.Create;
        return new SyncStep
        {
            Difference = d,
            Action = action,
            Description = $"{(action == SyncAction.Alter ? "Alter" : "Create")} {Label(d.ObjectType)} {d.QualifiedName}{(kindChange ? " (drop and recreate)" : "")}",
            Batches = batches,
            ExpectedTargetDefinition = target?.Definition,
            TargetObjectName = source.Name.Quoted,
            IsDatabaseTrigger = source is Trigger { Scope: TriggerScope.Database },
        };
    }

    private static SyncStep DropStep(ObjectDifference d)
    {
        var target = (SqlModule)d.TargetObject!;
        return new SyncStep
        {
            Difference = d,
            Action = SyncAction.Drop,
            Description = $"Drop {Label(d.ObjectType)} {d.QualifiedName} (exists only in Target)",
            Batches = [DropStatement(target)],
            IsDestructive = true,
            ExpectedTargetDefinition = target.Definition,
            TargetObjectName = target.Name.Quoted,
            IsDatabaseTrigger = target is Trigger { Scope: TriggerScope.Database },
        };
    }

    private static string DropStatement(SqlModule m) => m switch
    {
        Trigger { Scope: TriggerScope.Database } t => $"DROP TRIGGER {SqlIdentifier.Quote(t.Name.Name)} ON DATABASE;",
        Trigger t => $"DROP TRIGGER {t.Name.Quoted};",
        View v => $"DROP VIEW {v.Name.Quoted};",
        StoredProcedure p => $"DROP PROCEDURE {p.Name.Quoted};",
        SqlFunction f => $"DROP FUNCTION {f.Name.Quoted};",
        _ => throw new NotSupportedException(m.GetType().Name),
    };

    private static string TriggerTarget(Trigger t) =>
        t.Scope == TriggerScope.Database
            ? $"{SqlIdentifier.Quote(t.Name.Name)} ON DATABASE"
            : $"{t.Name.Quoted} ON {t.Parent!.Value.Quoted}";

    /// <summary>
    /// Drops first (triggers, then procedures, views, functions), then creates and alters in dependency order:
    /// anything a selected object uses is created before it. Ties go functions, views, procedures, triggers.
    /// </summary>
    internal static List<SyncStep> Order(List<SyncStep> steps, IReadOnlyList<ObjectDependency> dependencies)
    {
        static int Rank(SyncStep s) => Array.IndexOf(ModuleTypes, s.Difference.ObjectType);
        static string Key(ObjectName n) => n.ToString().ToUpperInvariant();
        static string StepKey(SyncStep s) => s.Difference.QualifiedName.ToUpperInvariant();

        var drops = steps.Where(s => s.Action == SyncAction.Drop)
            .OrderByDescending(Rank).ThenBy(s => s.Difference.QualifiedName, StringComparer.OrdinalIgnoreCase);

        var creates = steps.Where(s => s.Action != SyncAction.Drop).ToList();
        var byKey = creates.GroupBy(StepKey).ToDictionary(g => g.Key, g => g.First());
        var mustFollow = creates.ToDictionary(s => s, _ => new HashSet<SyncStep>());
        foreach (var dep in dependencies)
        {
            if (byKey.TryGetValue(Key(dep.Referencing), out var user) && byKey.TryGetValue(Key(dep.Referenced), out var used) && user != used)
                mustFollow[user].Add(used);
        }

        var ordered = new List<SyncStep>();
        var remaining = creates.OrderBy(Rank).ThenBy(s => s.Difference.QualifiedName, StringComparer.OrdinalIgnoreCase).ToList();
        while (remaining.Count > 0)
        {
            // Next step whose prerequisites are done; on a cycle (which SQL Server's deferred name resolution tolerates
            // for procedures) fall back to the first remaining step.
            var next = remaining.FirstOrDefault(s => mustFollow[s].All(ordered.Contains)) ?? remaining[0];
            ordered.Add(next);
            remaining.Remove(next);
        }
        return drops.Concat(ordered).ToList();
    }

    /// <summary>CREATE OR ALTER exists from SQL Server 2016 SP1 (13.0.4001) and in Azure SQL.</summary>
    internal static bool SupportsCreateOrAlter(DatabaseInfo target)
    {
        if (target.IsAzureSqlDatabase || target.EngineEdition == 8) return true;
        var parts = target.ProductVersion.Split('.');
        int major = target.MajorVersion;
        int build = parts.Length > 2 && int.TryParse(parts[2], out var b) ? b : 0;
        return major > 13 || (major == 13 && build >= 4001);
    }

    private static string OnOff(bool value) => value ? "ON" : "OFF";

    private static string Label(SchemaObjectType type) => type switch
    {
        SchemaObjectType.StoredProcedure => "procedure",
        SchemaObjectType.Function => "function",
        SchemaObjectType.View => "view",
        SchemaObjectType.Trigger => "trigger",
        _ => type.ToString().ToLowerInvariant(),
    };
}
