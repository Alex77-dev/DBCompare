using DbCompare.Domain.Comparison;
using DbCompare.Domain.Models;
using static DbCompare.Tests.Build;

namespace DbCompare.Tests.Comparison;

public class ViewComparisonTests
{
    private readonly ViewComparer _comparer = new();

    [Fact]
    public void Formatting_only_differences_are_equal()
    {
        var source = View("UsersView", "CREATE VIEW [dbo].[UsersView]\r\nAS\r\nSELECT Id, Name FROM dbo.Users");
        var target = View("UsersView", "create view dbo.UsersView as\n    select Id, Name\n    from dbo.Users;");
        var diff = _comparer.Compare(source, target, Ctx());
        Assert.Equal(DifferenceStatus.Equal, diff.Status);
        Assert.Equal(source.Definition, diff.SourceDefinition); // Original text is kept for display.
    }

    [Fact]
    public void Changed_definition_is_modified()
    {
        var diff = _comparer.Compare(View("V", "CREATE VIEW V AS SELECT Id FROM T"), View("V", "CREATE VIEW V AS SELECT Id, Name FROM T"), Ctx());
        Assert.Equal(DifferenceStatus.Modified, diff.Status);
        Assert.Equal("Definition", Assert.Single(diff.Differences).Property);
    }

    [Fact]
    public void Set_options_are_compared()
    {
        var target = new View { Name = new ObjectName("dbo", "V"), Definition = "CREATE VIEW V AS SELECT 1 AS X", UsesQuotedIdentifier = false };
        var diff = _comparer.Compare(View("V", "CREATE VIEW V AS SELECT 1 AS X"), target, Ctx());
        Assert.Equal("QUOTED_IDENTIFIER", Assert.Single(diff.Differences).Property);
    }

    [Fact]
    public void Indexed_view_indexes_are_children()
    {
        var source = new View
        {
            Name = new ObjectName("dbo", "V"), Definition = "CREATE VIEW V WITH SCHEMABINDING AS SELECT Id FROM dbo.T", IsSchemaBound = true,
            Indexes = [new TableIndex { Name = "CIX_V", Kind = IndexKind.Clustered, IsUnique = true, KeyColumns = [new IndexColumn("Id")] }],
        };
        var target = new View { Name = source.Name, Definition = source.Definition, IsSchemaBound = true };
        var diff = _comparer.Compare(source, target, Ctx());
        Assert.Equal(DifferenceStatus.SourceOnly, diff.Child(SchemaObjectType.Index, "CIX_V")!.Status);
    }

    [Fact]
    public void Encrypted_view_is_an_error_not_a_false_equal()
    {
        var encrypted = new View { Name = new ObjectName("dbo", "V"), DefinitionUnavailableReason = DefinitionUnavailableReason.Encrypted };
        var diff = _comparer.Compare(View("V", "CREATE VIEW V AS SELECT 1 AS X"), encrypted, Ctx());
        Assert.Equal(DifferenceStatus.Error, diff.Status);
        Assert.Contains("encrypted in Target", diff.ErrorMessage);
    }
}

public class ProcedureComparisonTests
{
    private readonly ProcedureComparer _comparer = new();
    private const string Body = "CREATE PROCEDURE dbo.GetUser @Id int AS SELECT * FROM dbo.Users WHERE Id = @Id";

    [Fact]
    public void Identical_procedures()
    {
        var p = Proc("GetUser", Body, Param("@Id", Int, 1));
        Assert.Equal(DifferenceStatus.Equal, _comparer.Compare(p, Proc("GetUser", Body, Param("@Id", Int, 1)), Ctx()).Status);
    }

    [Fact]
    public void Parameter_type_and_direction_changes_are_reported_per_parameter()
    {
        var source = Proc("GetUser", Body, Param("@Id", Int, 1), Param("@Count", Int, 2, output: true));
        var target = Proc("GetUser", Body, Param("@Id", VarChar(10), 1), Param("@Count", Int, 2));

        var diff = _comparer.Compare(source, target, Ctx());

        Assert.Equal(DifferenceStatus.Modified, diff.Status);
        Assert.Equal("Data type", Assert.Single(diff.Child(SchemaObjectType.Parameter, "@Id")!.Differences).Property);
        var direction = Assert.Single(diff.Child(SchemaObjectType.Parameter, "@Count")!.Differences);
        Assert.Equal(("Direction", "OUTPUT", "INPUT"), (direction.Property, direction.SourceValue, direction.TargetValue));
    }

    [Fact]
    public void Missing_and_added_parameters()
    {
        var diff = _comparer.Compare(Proc("P", Body, Param("@Id", Int, 1), Param("@New", Int, 2)), Proc("P", Body, Param("@Id", Int, 1)), Ctx());
        Assert.Equal(DifferenceStatus.SourceOnly, diff.Child(SchemaObjectType.Parameter, "@New")!.Status);
    }

    [Fact]
    public void Body_change()
    {
        var diff = _comparer.Compare(Proc("P", Body), Proc("P", Body.Replace("SELECT *", "SELECT Id")), Ctx());
        Assert.Equal("Definition", Assert.Single(diff.Differences).Property);
    }

    [Fact]
    public void Header_name_spelling_is_not_a_difference()
    {
        var diff = _comparer.Compare(
            Proc("usp_Get", "CREATE PROCEDURE usp_Get AS SELECT 1"),
            Proc("usp_Get", "CREATE PROC [dbo].[usp_Get] AS SELECT 1"), Ctx());
        Assert.Equal(DifferenceStatus.Equal, diff.Status);
    }

    [Fact]
    public void Stale_name_after_sp_rename_is_not_a_difference_and_is_not_shown()
    {
        // sp_rename changes sys.objects but not the stored text, so Source's text still says usp_Old.
        var source = Proc("usp_New", "CREATE PROCEDURE dbo.usp_Old AS SELECT 1");
        var target = Proc("usp_New", "CREATE PROCEDURE dbo.usp_New AS SELECT 1");
        var diff = _comparer.Compare(source, target, Ctx());
        Assert.Equal(DifferenceStatus.Equal, diff.Status);
        Assert.Equal("CREATE PROCEDURE [dbo].[usp_New] AS SELECT 1", diff.SourceDefinition);
        Assert.Equal(target.Definition, diff.TargetDefinition);
    }

    [Fact]
    public void Stale_name_does_not_hide_a_body_change()
    {
        var diff = _comparer.Compare(Proc("usp_New", "CREATE PROCEDURE dbo.usp_Old AS SELECT 1"), Proc("usp_New", "CREATE PROCEDURE dbo.usp_New AS SELECT 2"), Ctx());
        Assert.Equal("Definition", Assert.Single(diff.Differences).Property);
    }

    [Fact]
    public void Missing_procedures()
    {
        Assert.Equal(DifferenceStatus.SourceOnly, _comparer.Compare(Proc("P", Body), null, Ctx()).Status);
        Assert.Equal(DifferenceStatus.TargetOnly, _comparer.Compare(null, Proc("P", Body), Ctx()).Status);
    }
}

public class FunctionComparisonTests
{
    private readonly FunctionComparer _comparer = new();

    private static SqlFunction Fn(FunctionKind kind, string returnType, string body) => new()
    {
        Name = new ObjectName("dbo", "F"),
        Kind = kind,
        ReturnType = returnType,
        Definition = body,
        Parameters = [Param("@x", Int, 1)],
    };

    [Fact]
    public void Scalar_return_type_change()
    {
        var diff = _comparer.Compare(
            Fn(FunctionKind.Scalar, "int", "CREATE FUNCTION dbo.F(@x int) RETURNS int AS BEGIN RETURN @x END"),
            Fn(FunctionKind.Scalar, "bigint", "CREATE FUNCTION dbo.F(@x int) RETURNS bigint AS BEGIN RETURN @x END"), Ctx());
        Assert.Equal(["Definition", "Return type"], diff.Differences.Select(d => d.Property));
    }

    [Fact]
    public void Inline_vs_multi_statement_is_a_type_change()
    {
        var diff = _comparer.Compare(
            Fn(FunctionKind.InlineTableValued, "TABLE", "CREATE FUNCTION dbo.F(@x int) RETURNS TABLE AS RETURN SELECT @x AS x"),
            Fn(FunctionKind.MultiStatementTableValued, "TABLE", "CREATE FUNCTION dbo.F(@x int) RETURNS @t TABLE (x int) AS BEGIN INSERT @t VALUES (@x) RETURN END"), Ctx());
        Assert.Contains(diff.Differences, d => d.Property == "Function type");
    }

    [Fact]
    public void Equal_functions()
    {
        var f = Fn(FunctionKind.InlineTableValued, "TABLE", "CREATE FUNCTION dbo.F(@x int) RETURNS TABLE AS RETURN SELECT @x AS x");
        var reformatted = Fn(FunctionKind.InlineTableValued, "TABLE", "create function [dbo].[F] (@x INT)\nreturns table\nas\nreturn select @x as x;");
        Assert.Equal(DifferenceStatus.Equal, _comparer.Compare(f, reformatted, Ctx()).Status);
    }
}

public class TriggerComparisonTests
{
    private readonly TriggerComparer _comparer = new();
    private const string Body = "CREATE TRIGGER dbo.TR_Users_Audit ON dbo.Users AFTER INSERT AS SET NOCOUNT ON";

    [Fact]
    public void Disabled_state_and_events()
    {
        var source = DmlTrigger("TR_Users_Audit", "Users", Body, false, "INSERT");
        var target = DmlTrigger("TR_Users_Audit", "Users", Body, true, "INSERT", "UPDATE");

        var diff = _comparer.Compare(source, target, Ctx());

        Assert.Equal(["Enabled", "Events"], diff.Differences.Select(d => d.Property));
    }

    [Fact]
    public void Instead_of_vs_after()
    {
        var target = new Trigger { Name = new ObjectName("dbo", "TR"), Parent = new ObjectName("dbo", "Users"), Definition = Body, IsInsteadOf = true, Events = ["INSERT"] };
        var diff = _comparer.Compare(DmlTrigger("TR", "Users", Body), target, Ctx());
        Assert.Equal("Type", Assert.Single(diff.Differences).Property);
    }

    [Fact]
    public void Table_triggers_are_children_of_the_table()
    {
        var source = new Table { Name = new ObjectName("dbo", "Users"), Columns = Users().Columns, PrimaryKey = Users().PrimaryKey, Triggers = [DmlTrigger("TR_Users_Audit", "Users", Body)] };
        var diff = new TableComparer().Compare(source, Users(), Ctx());
        Assert.Equal(DifferenceStatus.SourceOnly, diff.Child(SchemaObjectType.Trigger, "TR_Users_Audit")!.Status);

        var noTriggers = new TableComparer().Compare(source, Users(), Ctx(new ComparisonOptions { CompareTriggers = false }));
        Assert.Equal(DifferenceStatus.Equal, noTriggers.Status);
    }

    [Fact]
    public void Database_ddl_triggers_are_top_level()
    {
        var ddl = new Trigger { Name = ObjectName.Unscoped("TR_DDL_Log"), Scope = TriggerScope.Database, Definition = "CREATE TRIGGER TR_DDL_Log ON DATABASE FOR CREATE_TABLE AS PRINT 1", Events = ["CREATE_TABLE"] };
        var results = _comparer.Compare(Schema(databaseTriggers: [ddl]), Schema(), Ctx()).ToList();
        var result = Assert.Single(results);
        Assert.Equal((SchemaObjectType.Trigger, DifferenceStatus.SourceOnly, ""), (result.ObjectType, result.Status, result.Schema));
    }
}
