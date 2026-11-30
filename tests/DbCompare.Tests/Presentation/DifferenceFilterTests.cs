using DbCompare.Application.Filtering;
using DbCompare.Domain.Comparison;

namespace DbCompare.Tests.Presentation;

public class DifferenceFilterTests
{
    private static ObjectDifference Obj(SchemaObjectType type, string schema, string name, DifferenceStatus status) =>
        new() { ObjectType = type, Schema = schema, Name = name, Status = status };

    private static readonly ObjectDifference[] Objects =
    [
        Obj(SchemaObjectType.Table, "dbo", "Users", DifferenceStatus.Modified),
        Obj(SchemaObjectType.Table, "sales", "Orders", DifferenceStatus.SourceOnly),
        Obj(SchemaObjectType.View, "dbo", "UsersView", DifferenceStatus.Equal),
        Obj(SchemaObjectType.StoredProcedure, "dbo", "GetUsers", DifferenceStatus.TargetOnly),
        Obj(SchemaObjectType.Function, "Sales", "fn_Total", DifferenceStatus.Error),
    ];

    [Fact]
    public void Show_all_shows_everything()
    {
        Assert.Equal(Objects.Length, DifferenceFilter.ShowAll.Apply(Objects).Count);
    }

    [Fact]
    public void Differences_only_hides_equal_objects()
    {
        var shown = DifferenceFilter.DifferencesOnly.Apply(Objects);
        Assert.DoesNotContain(shown, o => o.Status == DifferenceStatus.Equal);
        Assert.Equal(4, shown.Count);
    }

    [Fact]
    public void Filters_by_object_type()
    {
        var filter = DifferenceFilter.ShowAll with { ObjectTypes = new HashSet<SchemaObjectType> { SchemaObjectType.Table } };
        Assert.All(filter.Apply(Objects), o => Assert.Equal(SchemaObjectType.Table, o.ObjectType));
        Assert.Equal(2, filter.Apply(Objects).Count);
    }

    [Fact]
    public void Filters_by_status()
    {
        var filter = DifferenceFilter.ShowAll with { Statuses = new HashSet<DifferenceStatus> { DifferenceStatus.SourceOnly, DifferenceStatus.TargetOnly } };
        Assert.Equal(["Orders", "GetUsers"], filter.Apply(Objects).Select(o => o.Name));
    }

    [Fact]
    public void Schema_filter_is_exact_and_case_insensitive()
    {
        var filter = DifferenceFilter.ShowAll with { Schema = "SALES" };
        Assert.Equal(["Orders", "fn_Total"], filter.Apply(Objects).Select(o => o.Name));
    }

    [Theory]
    [InlineData("user", 3)]
    [InlineData("dbo.Users", 2)]
    [InlineData("  ORDERS ", 1)]
    [InlineData("", 5)]
    [InlineData("nothing", 0)]
    public void Name_search_matches_name_or_qualified_name(string term, int expected)
    {
        Assert.Equal(expected, (DifferenceFilter.ShowAll with { NameContains = term }).Apply(Objects).Count);
    }

    [Fact]
    public void Empty_sets_hide_everything()
    {
        Assert.Empty(new DifferenceFilter().Apply(Objects));
    }

    [Fact]
    public void Child_filter_uses_status_only()
    {
        var column = Obj(SchemaObjectType.Column, "", "Email", DifferenceStatus.Equal);
        Assert.False(DifferenceFilter.DifferencesOnly.MatchesChild(column));
        Assert.True(DifferenceFilter.ShowAll.MatchesChild(column));
    }

    [Fact]
    public void Schemas_are_distinct_and_sorted()
    {
        Assert.Equal(["dbo", "sales"], DifferenceFilter.SchemasIn(Objects));
    }
}
