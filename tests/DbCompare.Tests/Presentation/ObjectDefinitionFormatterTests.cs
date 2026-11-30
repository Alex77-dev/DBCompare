using DbCompare.Application.Connections;
using DbCompare.Application.Presentation;
using DbCompare.Domain.Comparison;

namespace DbCompare.Tests.Presentation;

public class ObjectDefinitionFormatterTests
{
    private readonly ObjectDefinitionFormatter _formatter = new();

    [Fact]
    public void Module_shows_its_own_definition_per_side()
    {
        var view = new ObjectDifference
        {
            ObjectType = SchemaObjectType.View, Schema = "dbo", Name = "V", Status = DifferenceStatus.Modified,
            SourceDefinition = "CREATE VIEW dbo.V AS SELECT 1", TargetDefinition = "CREATE VIEW dbo.V AS SELECT 2",
        };

        Assert.Equal("CREATE VIEW dbo.V AS SELECT 1", _formatter.Format(view, DatabaseRole.Source));
        Assert.Equal("CREATE VIEW dbo.V AS SELECT 2", _formatter.Format(view, DatabaseRole.Target));
    }

    [Fact]
    public void Missing_side_is_null()
    {
        var proc = new ObjectDifference
        {
            ObjectType = SchemaObjectType.StoredProcedure, Schema = "dbo", Name = "P", Status = DifferenceStatus.SourceOnly,
            SourceDefinition = "CREATE PROCEDURE dbo.P AS SELECT 1",
        };

        Assert.NotNull(_formatter.Format(proc, DatabaseRole.Source));
        Assert.Null(_formatter.Format(proc, DatabaseRole.Target));
    }

    [Fact]
    public void Table_outline_lists_children_that_exist_on_each_side()
    {
        var table = new ObjectDifference { ObjectType = SchemaObjectType.Table, Schema = "dbo", Name = "Users", Status = DifferenceStatus.Modified };
        table.Children.Add(new ObjectDifference
        {
            ObjectType = SchemaObjectType.Column, Name = "Id", Status = DifferenceStatus.Equal,
            SourceDefinition = "Id int NOT NULL", TargetDefinition = "Id int NOT NULL",
        });
        table.Children.Add(new ObjectDifference
        {
            ObjectType = SchemaObjectType.Column, Name = "Phone", Status = DifferenceStatus.SourceOnly,
            SourceDefinition = "Phone nvarchar(50) NULL",
        });
        table.Children.Add(new ObjectDifference
        {
            ObjectType = SchemaObjectType.Index, Name = "IX_Users_Email", Status = DifferenceStatus.TargetOnly,
            TargetDefinition = "NONCLUSTERED (Email)",
        });

        var source = _formatter.Format(table, DatabaseRole.Source)!;
        var target = _formatter.Format(table, DatabaseRole.Target)!;

        Assert.StartsWith("TABLE dbo.Users", source);
        Assert.Contains("Phone nvarchar(50) NULL", source);
        Assert.DoesNotContain("IX_Users_Email", source);
        Assert.DoesNotContain("Phone", target);
        Assert.Contains("Indexes", target);
        Assert.Contains("IX_Users_Email: NONCLUSTERED (Email)", target);
        Assert.True(target.IndexOf("Columns", StringComparison.Ordinal) < target.IndexOf("Indexes", StringComparison.Ordinal));
    }

    [Fact]
    public void Multi_line_child_definitions_are_shortened_to_one_line()
    {
        var table = new ObjectDifference { ObjectType = SchemaObjectType.Table, Schema = "dbo", Name = "T", Status = DifferenceStatus.Equal };
        table.Children.Add(new ObjectDifference
        {
            ObjectType = SchemaObjectType.Trigger, Name = "TR_T", Status = DifferenceStatus.Equal,
            SourceDefinition = "CREATE TRIGGER TR_T ON dbo.T AFTER INSERT AS\nBEGIN\n  SELECT 1\nEND",
            TargetDefinition = "CREATE TRIGGER TR_T ON dbo.T AFTER INSERT AS\nBEGIN\n  SELECT 1\nEND",
        });

        var text = _formatter.Format(table, DatabaseRole.Source)!;

        Assert.Contains("TR_T: CREATE TRIGGER TR_T ON dbo.T AFTER INSERT AS ...", text);
        Assert.DoesNotContain("BEGIN", text);
    }
}
