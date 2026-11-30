using DbCompare.Domain.Comparison;
using DbCompare.Domain.Models;
using DbCompare.Domain.Sql;
using DbCompare.Domain.Synchronization;
using DbCompare.Infrastructure.SqlGeneration;
using static DbCompare.Tests.Build;

namespace DbCompare.Tests.Synchronization;

public class ModuleHeaderTests
{
    [Theory]
    [InlineData("CREATE PROCEDURE dbo.P AS SELECT 1", "PROCEDURE", "dbo", "P")]
    [InlineData("-- note\r\n/* x */ create proc [dbo].[My Proc] AS SELECT 1", "PROCEDURE", "dbo", "My Proc")]
    [InlineData("CREATE OR ALTER VIEW V AS SELECT 1 AS x", "VIEW", null, "V")]
    [InlineData("CREATE FUNCTION [s].[F](@x int) RETURNS int AS BEGIN RETURN 1 END", "FUNCTION", "s", "F")]
    [InlineData("CREATE TRIGGER TR_Log ON DATABASE FOR CREATE_TABLE AS PRINT 1", "TRIGGER", null, "TR_Log")]
    public void Parses_kind_and_name(string sql, string kind, string? schema, string name)
    {
        Assert.True(ModuleHeader.TryParse(sql, out var h));
        Assert.Equal((kind, schema, name), (h!.Kind, h.Schema, h.Name));
    }

    [Fact]
    public void Rewrites_only_the_verb_and_keeps_comments_and_layout()
    {
        const string sql = "-- Author: Alex\r\nCREATE   PROCEDURE dbo.P\r\nAS\r\n    SELECT 'CREATE'";
        ModuleHeader.TryParse(sql, out var h);
        Assert.Equal("-- Author: Alex\r\nCREATE OR ALTER   PROCEDURE dbo.P\r\nAS\r\n    SELECT 'CREATE'", h!.WithVerb(sql, "CREATE OR ALTER"));

        const string already = "CREATE OR ALTER VIEW V AS SELECT 1 AS x";
        ModuleHeader.TryParse(already, out var h2);
        Assert.Equal("ALTER VIEW V AS SELECT 1 AS x", h2!.WithVerb(already, "ALTER"));
    }

    [Theory]
    [InlineData("SELECT 1")]
    [InlineData("CREATE TABLE t (a int)")]
    [InlineData("")]
    public void Rejects_non_module_text(string sql) => Assert.False(ModuleHeader.TryParse(sql, out _));
}

public class ScriptGeneratorTests
{
    private readonly SqlServerScriptGenerator _generator = new();

    private static SchemaComparisonResult Compare(DatabaseSchema source, DatabaseSchema target) =>
        SchemaComparer.CreateDefault().Compare(source, target, ComparisonOptions.Default);

    private static StoredProcedure P(string name, string body, bool ansiNulls = true) => new()
    {
        Name = new ObjectName("dbo", name),
        Definition = $"-- header\nCREATE PROCEDURE dbo.{name}\nAS\n{body}",
        UsesAnsiNulls = ansiNulls,
    };

    private SyncScript Generate(DatabaseSchema source, DatabaseSchema target, Func<ObjectDifference, bool>? select = null)
    {
        var result = Compare(source, target);
        return _generator.Generate(result, result.Objects.Where(select ?? (_ => true)));
    }

    [Fact]
    public void Modified_procedure_becomes_create_or_alter_with_set_options()
    {
        var script = Generate(Schema(procedures: [P("GetUser", "SELECT 2", ansiNulls: false)]), Schema(procedures: [P("GetUser", "SELECT 1")]));

        var step = Assert.Single(script.Steps);
        Assert.Equal((SyncAction.Alter, "Alter procedure dbo.GetUser", false), (step.Action, step.Description, step.IsDestructive));
        Assert.Equal("SET ANSI_NULLS OFF;\nSET QUOTED_IDENTIFIER ON;", step.Batches[0]);
        Assert.Equal("-- header\nCREATE OR ALTER PROCEDURE dbo.GetUser\nAS\nSELECT 2", step.Batches[1]);
        Assert.Equal("-- header\nCREATE PROCEDURE dbo.GetUser\nAS\nSELECT 1", step.ExpectedTargetDefinition);
    }

    [Fact]
    public void Missing_object_is_created_and_extra_object_is_a_destructive_drop()
    {
        var script = Generate(Schema(procedures: [P("New", "SELECT 1")]), Schema(procedures: [P("Old", "SELECT 1")]));

        var drop = script.Steps[0];
        Assert.Equal((SyncAction.Drop, true, "DROP PROCEDURE [dbo].[Old];"), (drop.Action, drop.IsDestructive, drop.Batches.Single()));
        var create = script.Steps[1];
        Assert.Equal(SyncAction.Create, create.Action);
        Assert.Null(create.ExpectedTargetDefinition);
        Assert.Contains("\nCREATE PROCEDURE dbo.New", "\n" + create.Batches[1].Split('\n', 2)[1]);
        Assert.True(script.HasDestructiveSteps);
    }

    [Fact]
    public void Older_targets_get_plain_alter()
    {
        var oldTarget = Schema(procedures: [P("GetUser", "SELECT 1")], info: Info(version: "13.0.1601.5"));
        var script = Generate(Schema(procedures: [P("GetUser", "SELECT 2")]), oldTarget);
        Assert.StartsWith("-- header\nALTER PROCEDURE", script.Steps.Single().Batches[1]);
    }

    [Fact]
    public void Tables_encrypted_and_renamed_objects_are_skipped_with_reasons()
    {
        var renamed = new StoredProcedure { Name = new ObjectName("dbo", "NewName"), Definition = "CREATE PROCEDURE dbo.OldName AS SELECT 1" };
        var encrypted = new StoredProcedure { Name = new ObjectName("dbo", "Secret"), DefinitionUnavailableReason = DefinitionUnavailableReason.Encrypted };
        var script = Generate(
            Schema(tables: [Users()], procedures: [renamed, encrypted]),
            Schema(procedures: [new StoredProcedure { Name = encrypted.Name, Definition = "CREATE PROCEDURE dbo.Secret AS SELECT 1" }]));

        Assert.True(script.IsEmpty);
        var reasons = script.Skipped.ToDictionary(s => s.Difference.Name, s => s.Reason);
        Assert.Contains("tables", reasons["Users"]);
        Assert.Contains("sp_rename", reasons["NewName"]);
        Assert.Contains("encrypted", reasons["Secret"]);
    }

    [Fact]
    public void Equal_objects_are_ignored()
    {
        var script = Generate(Schema(procedures: [P("A", "SELECT 1")]), Schema(procedures: [P("A", "SELECT 1")]));
        Assert.True(script.IsEmpty);
        Assert.Empty(script.Skipped);
        Assert.False(_generator.CanSynchronize(Compare(Schema(procedures: [P("A", "SELECT 1")]), Schema(procedures: [P("A", "SELECT 1")])).Objects[0], out var reason));
        Assert.Contains("already the same", reason);
    }

    [Fact]
    public void Steps_are_ordered_by_dependency()
    {
        var v1 = View("V1", "CREATE VIEW dbo.V1 AS SELECT * FROM dbo.V2");
        var v2 = View("V2", "CREATE VIEW dbo.V2 AS SELECT 1 AS x");
        var proc = P("P", "SELECT * FROM dbo.V1");
        var source = new DatabaseSchema
        {
            Info = Info(),
            Views = [v1, v2],
            Procedures = [proc],
            Dependencies = [new(v1.Name, v2.Name), new(proc.Name, v1.Name)],
        };

        var script = Generate(source, Schema());

        Assert.Equal(["dbo.V2", "dbo.V1", "dbo.P"], script.Steps.Select(s => s.Difference.QualifiedName));
    }

    [Fact]
    public void Disabled_source_trigger_stays_disabled_in_target()
    {
        const string body = "CREATE TRIGGER dbo.TR ON dbo.Users AFTER INSERT AS SET NOCOUNT ON";
        var sourceTrigger = new Trigger { Name = new ObjectName("dbo", "TR"), Parent = new ObjectName("dbo", "Users"), Definition = body, IsDisabled = true, Events = ["INSERT"] };
        var targetTrigger = new Trigger { Name = sourceTrigger.Name, Parent = sourceTrigger.Parent, Definition = body, Events = ["INSERT"] };
        var source = new Table { Name = new ObjectName("dbo", "Users"), Columns = Users().Columns, PrimaryKey = Users().PrimaryKey, Triggers = [sourceTrigger] };
        var target = new Table { Name = source.Name, Columns = source.Columns, PrimaryKey = source.PrimaryKey, Triggers = [targetTrigger] };

        var result = Compare(Schema(tables: [source]), Schema(tables: [target]));
        var triggerDiff = result.Objects[0].Child(SchemaObjectType.Trigger, "TR")!;
        var script = _generator.Generate(result, [triggerDiff]);

        Assert.Equal("DISABLE TRIGGER [dbo].[TR] ON [dbo].[Users];", script.Steps.Single().Batches[^1]);
    }

    [Fact]
    public void Function_type_change_drops_and_recreates_with_a_permissions_warning()
    {
        SqlFunction F(FunctionKind kind, string def) => new() { Name = new ObjectName("dbo", "F"), Kind = kind, Definition = def, ReturnType = "TABLE" };
        var script = Generate(
            Schema(functions: [F(FunctionKind.InlineTableValued, "CREATE FUNCTION dbo.F() RETURNS TABLE AS RETURN SELECT 1 AS x")]),
            Schema(functions: [F(FunctionKind.Scalar, "CREATE FUNCTION dbo.F() RETURNS int AS BEGIN RETURN 1 END")]));

        var step = script.Steps.Single();
        Assert.Equal("DROP FUNCTION [dbo].[F];", step.Batches[0]);
        Assert.StartsWith("CREATE FUNCTION", step.Batches[^1]);
        Assert.Contains(script.Warnings, w => w.Contains("Permissions"));
    }

    [Fact]
    public void Rendered_script_is_transactional_and_names_the_target()
    {
        var script = Generate(Schema(procedures: [P("A", "SELECT 2")]), Schema(procedures: [P("A", "SELECT 1"), P("Old", "SELECT 1")]));
        var sql = script.ToSql();

        Assert.Contains("-- Target:    [server].[Db]", sql);
        Assert.Contains("[DESTRUCTIVE] Drop procedure dbo.Old", sql);
        Assert.Contains("SET XACT_ABORT ON;", sql);
        Assert.Contains("BEGIN TRANSACTION;", sql);
        Assert.Contains("SET NOEXEC ON", sql);
        Assert.EndsWith("IF @@TRANCOUNT > 0 COMMIT TRANSACTION;\nGO\nSET NOEXEC OFF;\nGO\n", sql.Replace("\r\n", "\n"));
    }

    [Theory]
    [InlineData("13.0.4001.0", 3, true)]
    [InlineData("13.0.1601.5", 3, false)]
    [InlineData("12.0.6024.0", 3, false)]
    [InlineData("16.0.4185.3", 3, true)]
    [InlineData("12.0.2000.8", 5, true)]
    public void Create_or_alter_support(string version, int engineEdition, bool expected)
    {
        Assert.Equal(expected, SqlServerScriptGenerator.SupportsCreateOrAlter(Info(version: version) with { EngineEdition = engineEdition }));
    }
}
