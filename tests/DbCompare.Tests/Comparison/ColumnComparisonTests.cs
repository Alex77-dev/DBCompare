using DbCompare.Domain.Comparison;
using DbCompare.Domain.Models;
using static DbCompare.Tests.Build;

namespace DbCompare.Tests.Comparison;

public class ColumnComparisonTests
{
    private readonly ColumnComparer _comparer = new();

    private static PropertyDifference Only(ObjectDifference diff) => Assert.Single(diff.Differences);

    [Fact]
    public void Equal_columns()
    {
        Assert.Equal(DifferenceStatus.Equal, _comparer.Compare(Col("A", NVarChar(10)), Col("A", NVarChar(10)), Ctx()).Status);
    }

    [Fact]
    public void Data_type_change()
    {
        var d = Only(_comparer.Compare(Col("A", Int), Col("A", VarChar(10)), Ctx()));
        Assert.Equal(("Data type", "int", "varchar(10)"), (d.Property, d.SourceValue, d.TargetValue));
    }

    [Fact]
    public void Max_length()
    {
        var d = Only(_comparer.Compare(Col("A", NVarChar(-1)), Col("A", NVarChar(4000)), Ctx()));
        Assert.Equal(("Length", "max", "4000"), (d.Property, d.SourceValue, d.TargetValue));
    }

    [Fact]
    public void Precision_and_scale()
    {
        var diff = _comparer.Compare(Col("A", Decimal(18, 2)), Col("A", Decimal(19, 4)), Ctx());
        Assert.Equal(["Precision", "Scale"], diff.Differences.Select(d => d.Property));
    }

    [Fact]
    public void Nullability()
    {
        Assert.Equal("Nullable", Only(_comparer.Compare(Col("A", nullable: true), Col("A"), Ctx())).Property);
    }

    [Fact]
    public void Identity_changes_need_table_rebuild()
    {
        var d = Only(_comparer.Compare(Col("Id", identity: true), Col("Id"), Ctx()));
        Assert.Equal(ChangeImpact.TableRebuild, d.Impact);

        var seed = new Column { Name = "Id", DataType = Int, IsIdentity = true, IdentitySeed = 1000, IdentityIncrement = 1 };
        var diff = _comparer.Compare(Col("Id", identity: true), seed, Ctx());
        Assert.Equal("Identity seed", Only(diff).Property);
        Assert.Equal(DifferenceStatus.Equal, _comparer.Compare(Col("Id", identity: true), seed, Ctx(new ComparisonOptions { CompareIdentitySeed = false })).Status);
    }

    [Fact]
    public void Computed_columns_compare_normalized_definitions()
    {
        Column Computed(string def, bool persisted = false) =>
            new() { Name = "Total", DataType = Decimal(18, 2), IsComputed = true, ComputedDefinition = def, IsPersisted = persisted, IsNullable = true };

        Assert.Equal(DifferenceStatus.Equal, _comparer.Compare(Computed("([Qty]*[Price])"), Computed("(Qty * Price)"), Ctx()).Status);
        var d = Only(_comparer.Compare(Computed("([Qty]*[Price])"), Computed("([Qty]+[Price])"), Ctx()));
        Assert.Equal(("Computed definition", ChangeImpact.DropAndRecreate), (d.Property, d.Impact));
        Assert.Equal("Persisted", Only(_comparer.Compare(Computed("(a)", true), Computed("(a)"), Ctx())).Property);
    }

    [Fact]
    public void Collation_difference_is_reported()
    {
        var diff = _comparer.Compare(Col("A", NVarChar(10), collation: "Latin1_General_CI_AS"), Col("A", NVarChar(10), collation: "Latin1_General_CS_AS"), Ctx());
        Assert.Equal("Collation", Only(diff).Property);

        var ignore = Ctx(new ComparisonOptions { CompareCollation = false });
        Assert.Equal(DifferenceStatus.Equal, _comparer.Compare(Col("A", collation: "X"), Col("A", collation: "Y"), ignore).Status);
    }

    [Fact]
    public void Database_default_collations_can_be_treated_as_equal()
    {
        var context = new ComparisonContext(
            new ComparisonOptions { TreatDatabaseDefaultCollationAsEqual = true },
            Info(collation: "SQL_Latin1_General_CP1_CI_AS"),
            Info(collation: "Latin1_General_100_CI_AS"));

        var source = Col("A", NVarChar(10), collation: "SQL_Latin1_General_CP1_CI_AS");
        var target = Col("A", NVarChar(10), collation: "Latin1_General_100_CI_AS");
        Assert.Equal(DifferenceStatus.Equal, _comparer.Compare(source, target, context).Status);

        // An explicit, non-default collation on one side is still a difference.
        var explicitTarget = Col("A", NVarChar(10), collation: "Latin1_General_CS_AS");
        Assert.Equal(DifferenceStatus.Modified, _comparer.Compare(source, explicitTarget, context).Status);
    }

    [Fact]
    public void Description_reads_like_ddl()
    {
        var c = Col("Id", identity: true);
        Assert.Equal("int IDENTITY(1,1) NOT NULL", ColumnComparer.Describe(c));
    }
}

public class DataTypeTests
{
    [Theory]
    [InlineData("nvarchar", 100, 0, 0, "nvarchar(50)")]
    [InlineData("nvarchar", -1, 0, 0, "nvarchar(max)")]
    [InlineData("varchar", 20, 0, 0, "varchar(20)")]
    [InlineData("varbinary", -1, 0, 0, "varbinary(max)")]
    [InlineData("decimal", 9, 18, 2, "decimal(18,2)")]
    [InlineData("datetime2", 8, 27, 3, "datetime2(3)")]
    [InlineData("int", 4, 10, 0, "int")]
    [InlineData("float", 8, 53, 0, "float")]
    [InlineData("float", 4, 24, 0, "float(24)")]
    public void Formats_as_ddl(string name, short maxLength, byte precision, byte scale, string expected)
    {
        Assert.Equal(expected, new DataType { Name = name, MaxLength = maxLength, Precision = precision, Scale = scale }.ToSql());
    }

    [Fact]
    public void User_defined_types_are_schema_qualified()
    {
        Assert.Equal("[dbo].[Phone]", new DataType { Name = "Phone", UserTypeSchema = "dbo", MaxLength = 40 }.ToSql());
    }
}
