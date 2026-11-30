using DbCompare.Domain.Comparison;
using DbCompare.Domain.Models;
using static DbCompare.Tests.Build;

namespace DbCompare.Tests.Comparison;

public class SchemaComparerTests
{
    private readonly SchemaComparer _comparer = SchemaComparer.CreateDefault();

    private static DatabaseSchema Sample(DatabaseInfo? info = null) => Schema(
        tables: [Users(), Table("Roles", Pk("PK_Roles", "Id"), Col("Id"), Col("Name", NVarChar(50)))],
        views: [View("UsersView", "CREATE VIEW dbo.UsersView AS SELECT Id, Name FROM dbo.Users")],
        procedures: [Proc("GetUser", "CREATE PROCEDURE dbo.GetUser @Id int AS SELECT * FROM dbo.Users WHERE Id = @Id", Param("@Id", Int, 1))],
        info: info);

    [Fact]
    public void Identical_databases()
    {
        var result = _comparer.Compare(Sample(), Sample(), ComparisonOptions.Default);

        Assert.True(result.AreIdentical);
        Assert.Equal(4, result.Objects.Count);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void Missing_extra_and_modified_objects_across_types()
    {
        var target = Schema(
            tables: [Users(c => c.RemoveAt(2)), Table("Audit", Col("Id"))],
            views: [View("UsersView", "CREATE VIEW dbo.UsersView AS SELECT Id FROM dbo.Users")]);

        var result = _comparer.Compare(Sample(), target, ComparisonOptions.Default);

        Assert.False(result.AreIdentical);
        var byName = result.Objects.ToDictionary(o => o.QualifiedName);
        Assert.Equal(DifferenceStatus.Modified, byName["dbo.Users"].Status);
        Assert.Equal(DifferenceStatus.SourceOnly, byName["dbo.Users"].Child(SchemaObjectType.Column, "Email")!.Status);
        Assert.Equal(DifferenceStatus.SourceOnly, byName["dbo.Roles"].Status);
        Assert.Equal(DifferenceStatus.TargetOnly, byName["dbo.Audit"].Status);
        Assert.Equal(DifferenceStatus.Modified, byName["dbo.UsersView"].Status);
        Assert.Equal(DifferenceStatus.SourceOnly, byName["dbo.GetUser"].Status);
    }

    [Fact]
    public void Results_are_ordered_by_type_then_name()
    {
        var result = _comparer.Compare(Sample(), Schema(), ComparisonOptions.Default);
        Assert.Equal(["dbo.Roles", "dbo.Users", "dbo.UsersView", "dbo.GetUser"], result.Objects.Select(o => o.QualifiedName));
    }

    [Fact]
    public void Environment_differences_are_warnings()
    {
        var source = Info(collation: "SQL_Latin1_General_CP1_CI_AS", version: "16.0.1000.6", compat: 160);
        var target = Info(collation: "Latin1_General_CS_AS", version: "13.0.5026.0", compat: 130) with { HasViewDefinitionPermission = false };

        var warnings = _comparer.Compare(Sample(source), Sample(target), ComparisonOptions.Default).Warnings;

        Assert.Contains(warnings, w => w.Contains("collations differ"));
        Assert.Contains(warnings, w => w.Contains("newer SQL Server version"));
        Assert.Contains(warnings, w => w.Contains("Compatibility levels differ"));
        Assert.Contains(warnings, w => w.Contains("Target login does not have VIEW DEFINITION"));
    }

    [Fact]
    public void Custom_category_comparers_can_be_plugged_in()
    {
        var comparer = new SchemaComparer([new FixedComparer()]);
        var result = comparer.Compare(Schema(), Schema(), ComparisonOptions.Default);
        Assert.Equal("Seq", Assert.Single(result.Objects).Name);
    }

    private sealed class FixedComparer : ISchemaObjectComparer
    {
        public IEnumerable<ObjectDifference> Compare(DatabaseSchema source, DatabaseSchema target, ComparisonContext context) =>
            [new ObjectDifference { ObjectType = SchemaObjectType.Table, Name = "Seq", Status = DifferenceStatus.SourceOnly }];
    }
}

public class ObjectMatcherTests
{
    private sealed record Item(string Name, string Key);

    [Fact]
    public void Name_match_first_then_structural_key_for_leftovers()
    {
        var pairs = ObjectMatcher.Match(
            [new Item("A", "1"), new Item("B", "2"), new Item("C", "3")],
            [new Item("a", "9"), new Item("X", "2"), new Item("Y", "8")],
            i => i.Name, StringComparer.OrdinalIgnoreCase, i => i.Key);

        Assert.Equal(
            [("A", "a"), ("B", "X"), ("C", null), (null, "Y")],
            pairs.Select(p => (p.Source?.Name, p.Target?.Name)));
    }
}
