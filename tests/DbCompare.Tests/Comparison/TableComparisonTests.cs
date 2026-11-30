using DbCompare.Domain.Comparison;
using DbCompare.Domain.Models;
using static DbCompare.Tests.Build;

namespace DbCompare.Tests.Comparison;

public class TableComparisonTests
{
    private readonly TableComparer _comparer = new();

    [Fact]
    public void Identical_tables_are_equal()
    {
        var diff = _comparer.Compare(Users(), Users(), Ctx());

        Assert.Equal(DifferenceStatus.Equal, diff.Status);
        Assert.All(diff.Children, c => Assert.Equal(DifferenceStatus.Equal, c.Status));
        Assert.Empty(diff.Warnings);
    }

    [Fact]
    public void Table_missing_in_target_is_source_only()
    {
        var diff = _comparer.Compare(Users(), null, Ctx());
        Assert.Equal(DifferenceStatus.SourceOnly, diff.Status);
        Assert.Equal("dbo", diff.Schema);
        Assert.Equal("Users", diff.Name);
    }

    [Fact]
    public void Table_only_in_target_is_target_only()
    {
        Assert.Equal(DifferenceStatus.TargetOnly, _comparer.Compare(null, Users(), Ctx()).Status);
    }

    [Fact]
    public void Missing_extra_and_modified_columns_are_reported_as_children()
    {
        var source = Users(c => c.Add(Col("CreatedDate", DateTime2())));
        var target = Users(c =>
        {
            c[1] = Col("Name", NVarChar(50));
            c.Add(Col("Legacy", Int, nullable: true));
        });

        var diff = _comparer.Compare(source, target, Ctx());

        Assert.Equal(DifferenceStatus.Modified, diff.Status);
        Assert.Equal(DifferenceStatus.Equal, diff.Child(SchemaObjectType.Column, "Id")!.Status);
        Assert.Equal(DifferenceStatus.Equal, diff.Child(SchemaObjectType.Column, "Email")!.Status);
        Assert.Equal(DifferenceStatus.SourceOnly, diff.Child(SchemaObjectType.Column, "CreatedDate")!.Status);
        Assert.Equal(DifferenceStatus.TargetOnly, diff.Child(SchemaObjectType.Column, "Legacy")!.Status);

        var name = diff.Child(SchemaObjectType.Column, "Name")!;
        Assert.Equal(DifferenceStatus.Modified, name.Status);
        var length = Assert.Single(name.Differences);
        Assert.Equal(("Length", "100", "50"), (length.Property, length.SourceValue, length.TargetValue));
    }

    [Fact]
    public void Column_names_match_case_insensitively_by_default()
    {
        var target = Users(c => c[1] = Col("NAME", NVarChar(100)));
        Assert.Equal(DifferenceStatus.Equal, _comparer.Compare(Users(), target, Ctx()).Status);

        var caseSensitive = Ctx(new ComparisonOptions { IdentifierComparer = StringComparer.Ordinal });
        Assert.Equal(DifferenceStatus.Modified, _comparer.Compare(Users(), target, caseSensitive).Status);
    }

    [Fact]
    public void Added_column_does_not_make_later_columns_look_moved()
    {
        var source = Users(c => c.Insert(1, Col("Phone", VarChar(20), nullable: true)));
        var diff = _comparer.Compare(source, Users(), Ctx());

        Assert.Equal(DifferenceStatus.SourceOnly, diff.Child(SchemaObjectType.Column, "Phone")!.Status);
        Assert.All(diff.Children.Where(c => c.Name != "Phone"), c => Assert.Equal(DifferenceStatus.Equal, c.Status));
        Assert.False(diff.RequiresTableRebuild);
    }

    [Fact]
    public void Column_order_change_needs_rebuild()
    {
        var target = Users(c => (c[1], c[2]) = (c[2], c[1]));

        var diff = _comparer.Compare(Users(), target, Ctx());

        Assert.Equal(DifferenceStatus.Modified, diff.Status);
        var moved = diff.Children.Where(c => c.Differences.Any(d => d.Property == "Position")).ToList();
        Assert.Single(moved); // Only one of the two swapped columns has to move.
        Assert.True(diff.RequiresTableRebuild);
        Assert.Contains(diff.Warnings, w => w.Contains("rebuild", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Column_order_can_be_ignored()
    {
        var target = Users(c => (c[1], c[2]) = (c[2], c[1]));
        var diff = _comparer.Compare(Users(), target, Ctx(new ComparisonOptions { CompareColumnOrder = false }));
        Assert.Equal(DifferenceStatus.Equal, diff.Status);
    }

    [Fact]
    public void Table_without_primary_key_gets_a_warning_naming_its_fallback_key()
    {
        var heap = new Table
        {
            Name = new ObjectName("dbo", "Log"),
            Columns = [Col("Code", VarChar(10), ordinal: 1), Col("Message", NVarChar(-1), nullable: true, ordinal: 2)],
            UniqueConstraints = [new KeyConstraint { Name = "UQ_Log_Code", Kind = KeyConstraintKind.Unique, Columns = [new IndexColumn("Code")] }],
        };
        var noKeys = new Table { Name = new ObjectName("dbo", "Log"), Columns = heap.Columns };

        var diff = _comparer.Compare(heap, noKeys, Ctx());

        Assert.Contains(diff.Warnings, w => w.Contains("Source") && w.Contains("Code"));
        Assert.Contains(diff.Warnings, w => w.Contains("Target") && w.Contains("choose key columns"));
    }

    [Fact]
    public void Memory_optimized_change_needs_rebuild()
    {
        var target = new Table { Name = new ObjectName("dbo", "Users"), Columns = Users().Columns, PrimaryKey = Users().PrimaryKey, IsMemoryOptimized = true };
        Assert.True(_comparer.Compare(Users(), target, Ctx()).RequiresTableRebuild);
    }
}

public class RowIdentityTests
{
    [Fact]
    public void Primary_key_is_preferred()
    {
        Assert.Equal(["Id"], Users().GetRowIdentityColumns());
    }

    [Fact]
    public void Unique_index_on_nullable_column_is_not_a_row_identity()
    {
        var table = new Table
        {
            Name = new ObjectName("dbo", "T"),
            Columns = [Col("A", nullable: true, ordinal: 1), Col("B", ordinal: 2)],
            Indexes =
            [
                new TableIndex { Name = "UX_A", IsUnique = true, KeyColumns = [new IndexColumn("A")] },
                new TableIndex { Name = "UX_B_Filtered", IsUnique = true, KeyColumns = [new IndexColumn("B")], FilterDefinition = "([B]>(0))" },
            ],
        };
        Assert.Null(table.GetRowIdentityColumns());
    }
}
