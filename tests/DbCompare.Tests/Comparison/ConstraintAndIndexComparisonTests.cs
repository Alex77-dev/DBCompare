using DbCompare.Domain.Comparison;
using DbCompare.Domain.Models;
using static DbCompare.Tests.Build;

namespace DbCompare.Tests.Comparison;

public class ConstraintComparisonTests
{
    private readonly TableComparer _comparer = new();

    private static Table With(Table t, KeyConstraint? pk = null, IReadOnlyList<KeyConstraint>? unique = null,
        IReadOnlyList<ForeignKey>? fks = null, IReadOnlyList<CheckConstraint>? checks = null,
        IReadOnlyList<TableIndex>? indexes = null, IReadOnlyList<Column>? columns = null) => new()
    {
        Name = t.Name,
        Columns = columns ?? t.Columns,
        PrimaryKey = pk ?? t.PrimaryKey,
        UniqueConstraints = unique ?? t.UniqueConstraints,
        ForeignKeys = fks ?? t.ForeignKeys,
        CheckConstraints = checks ?? t.CheckConstraints,
        Indexes = indexes ?? t.Indexes,
    };

    private static ForeignKey Fk(string name, string column = "RoleId", ReferentialAction onDelete = ReferentialAction.NoAction, bool systemNamed = false) => new()
    {
        Name = name,
        IsSystemNamed = systemNamed,
        Columns = [column],
        ReferencedTable = new ObjectName("dbo", "Roles"),
        ReferencedColumns = ["Id"],
        OnDelete = onDelete,
    };

    [Fact]
    public void Primary_key_columns_and_clustering()
    {
        var target = With(Users(), pk: new KeyConstraint { Name = "PK_Users", Kind = KeyConstraintKind.PrimaryKey, IsClustered = false, Columns = [new IndexColumn("Id"), new IndexColumn("Name")] });

        var pk = _comparer.Compare(Users(), target, Ctx()).Child(SchemaObjectType.PrimaryKey, "PK_Users")!;

        Assert.Equal(DifferenceStatus.Modified, pk.Status);
        Assert.Equal(["Clustered", "Columns"], pk.Differences.Select(d => d.Property));
        Assert.All(pk.Differences, d => Assert.Equal(ChangeImpact.DropAndRecreate, d.Impact));
    }

    [Fact]
    public void Primary_keys_pair_up_whatever_their_names()
    {
        var target = With(Users(), pk: Pk("PK__Users__3214EC07A1B2C3D4", "Id"));
        var pk = Assert.Single(_comparer.Compare(Users(), target, Ctx()).Children, c => c.ObjectType == SchemaObjectType.PrimaryKey);
        Assert.Equal("Name", Assert.Single(pk.Differences).Property);
    }

    [Fact]
    public void Missing_primary_key()
    {
        var target = new Table { Name = new ObjectName("dbo", "Users"), Columns = Users().Columns };
        var pk = _comparer.Compare(Users(), target, Ctx()).Child(SchemaObjectType.PrimaryKey, "PK_Users")!;
        Assert.Equal(DifferenceStatus.SourceOnly, pk.Status);
    }

    [Fact]
    public void Foreign_key_missing_extra_and_modified()
    {
        var source = With(Users(), fks: [Fk("FK_Users_Roles", onDelete: ReferentialAction.Cascade), Fk("FK_A", "A")]);
        var target = With(Users(), fks: [Fk("FK_Users_Roles"), Fk("FK_B", "B")]);

        var diff = _comparer.Compare(source, target, Ctx());

        var modified = diff.Child(SchemaObjectType.ForeignKey, "FK_Users_Roles")!;
        Assert.Equal("ON DELETE", Assert.Single(modified.Differences).Property);
        Assert.Equal(DifferenceStatus.SourceOnly, diff.Child(SchemaObjectType.ForeignKey, "FK_A")!.Status);
        Assert.Equal(DifferenceStatus.TargetOnly, diff.Child(SchemaObjectType.ForeignKey, "FK_B")!.Status);
    }

    [Fact]
    public void System_named_foreign_keys_match_by_structure()
    {
        var source = With(Users(), fks: [Fk("FK__Users__RoleId__1234", systemNamed: true)]);
        var target = With(Users(), fks: [Fk("FK__Users__RoleId__9876", systemNamed: true)]);

        var fk = Assert.Single(_comparer.Compare(source, target, Ctx()).Children, c => c.ObjectType == SchemaObjectType.ForeignKey);
        Assert.Equal(DifferenceStatus.Equal, fk.Status);

        var strict = Ctx(new ComparisonOptions { IgnoreSystemGeneratedNames = false });
        var fks = _comparer.Compare(source, target, strict).Children.Where(c => c.ObjectType == SchemaObjectType.ForeignKey).ToList();
        Assert.Equal([DifferenceStatus.SourceOnly, DifferenceStatus.TargetOnly], fks.Select(f => f.Status));
    }

    [Fact]
    public void Foreign_key_trust_state_can_be_ignored()
    {
        var source = With(Users(), fks: [Fk("FK_Users_Roles")]);
        var untrusted = new ForeignKey { Name = "FK_Users_Roles", Columns = ["RoleId"], ReferencedTable = new ObjectName("dbo", "Roles"), ReferencedColumns = ["Id"], IsNotTrusted = true };
        var target = With(Users(), fks: [untrusted]);

        Assert.Equal(DifferenceStatus.Modified, _comparer.Compare(source, target, Ctx()).Status);
        Assert.Equal(DifferenceStatus.Equal, _comparer.Compare(source, target, Ctx(new ComparisonOptions { IgnoreNotTrusted = true })).Status);
    }

    [Fact]
    public void Unique_constraints()
    {
        var uq = new KeyConstraint { Name = "UQ_Users_Email", Kind = KeyConstraintKind.Unique, Columns = [new IndexColumn("Email")] };
        var diff = _comparer.Compare(With(Users(), unique: [uq]), Users(), Ctx());
        Assert.Equal(DifferenceStatus.SourceOnly, diff.Child(SchemaObjectType.UniqueConstraint, "UQ_Users_Email")!.Status);
    }

    [Fact]
    public void Check_constraints_compare_normalized_definitions()
    {
        CheckConstraint Ck(string def) => new() { Name = "CK_Users_Name", Definition = def };

        var same = _comparer.Compare(With(Users(), checks: [Ck("(len([Name])>(0))")]), With(Users(), checks: [Ck("(LEN(Name) > 0)")]), Ctx());
        Assert.Equal(DifferenceStatus.Equal, same.Status);

        var changed = _comparer.Compare(With(Users(), checks: [Ck("(len([Name])>(0))")]), With(Users(), checks: [Ck("(len([Name])>(1))")]), Ctx());
        var ck = changed.Child(SchemaObjectType.CheckConstraint, "CK_Users_Name")!;
        Assert.Equal(("Definition", ChangeImpact.DropAndRecreate), (Assert.Single(ck.Differences).Property, ck.Differences[0].Impact));
    }

    [Fact]
    public void Default_constraints_match_by_column_and_ignore_system_names()
    {
        DefaultConstraint Df(string name, string def, bool system = true) => new() { Name = name, ColumnName = "Created", Definition = def, IsSystemNamed = system };
        Table WithDefault(DefaultConstraint? d) => With(Users(), columns: [.. Users().Columns, Col("Created", DateTime2(), ordinal: 4, @default: d)]);

        var same = _comparer.Compare(WithDefault(Df("DF__Users__Creat__1A2B", "(getdate())")), WithDefault(Df("DF__Users__Creat__9F8E", "(getdate())")), Ctx());
        Assert.Equal(DifferenceStatus.Equal, same.Status);

        var changed = _comparer.Compare(WithDefault(Df("DF_1", "(getdate())")), WithDefault(Df("DF_2", "(sysutcdatetime())")), Ctx());
        Assert.Equal("Definition", Assert.Single(changed.Child(SchemaObjectType.DefaultConstraint, "DF_1")!.Differences).Property);

        var missing = _comparer.Compare(WithDefault(Df("DF_1", "(getdate())")), WithDefault(null), Ctx());
        Assert.Equal(DifferenceStatus.SourceOnly, missing.Child(SchemaObjectType.DefaultConstraint, "DF_1")!.Status);

        var renamed = _comparer.Compare(WithDefault(Df("DF_Users_Created", "(getdate())", system: false)), WithDefault(Df("DF__Users__x", "(getdate())")), Ctx());
        Assert.Equal("Name", Assert.Single(renamed.Child(SchemaObjectType.DefaultConstraint, "DF_Users_Created")!.Differences).Property);
    }
}

public class IndexComparisonTests
{
    private readonly ConstraintComparer _comparer = new();

    private static TableIndex Ix(string name = "IX_Users_Email", bool unique = false, string[]? keys = null, string[]? include = null,
        string? filter = null, byte fillFactor = 0, bool disabled = false, IndexKind kind = IndexKind.NonClustered) => new()
    {
        Name = name,
        Kind = kind,
        IsUnique = unique,
        KeyColumns = (keys ?? ["Email"]).Select(k => k.EndsWith(" DESC") ? new IndexColumn(k[..^5], true) : new IndexColumn(k)).ToList(),
        IncludedColumns = include ?? [],
        FilterDefinition = filter,
        IsDisabled = disabled,
        Storage = new IndexStorageOptions { FillFactor = fillFactor },
    };

    private ObjectDifference Compare(TableIndex? s, TableIndex? t, ComparisonOptions? o = null) =>
        _comparer.CompareIndexes(s is null ? [] : [s], t is null ? [] : [t], Ctx(o)).Single();

    [Fact]
    public void Missing_and_extra_indexes()
    {
        Assert.Equal(DifferenceStatus.SourceOnly, Compare(Ix(), null).Status);
        Assert.Equal(DifferenceStatus.TargetOnly, Compare(null, Ix()).Status);
    }

    [Fact]
    public void Key_column_order_and_direction_matter()
    {
        Assert.Equal("Key columns", Assert.Single(Compare(Ix(keys: ["A", "B"]), Ix(keys: ["B", "A"])).Differences).Property);
        Assert.Equal("Key columns", Assert.Single(Compare(Ix(keys: ["A"]), Ix(keys: ["A DESC"])).Differences).Property);
    }

    [Fact]
    public void Included_column_order_does_not_matter()
    {
        Assert.Equal(DifferenceStatus.Equal, Compare(Ix(include: ["A", "B"]), Ix(include: ["B", "A"])).Status);
        Assert.Equal(DifferenceStatus.Modified, Compare(Ix(include: ["A", "B"]), Ix(include: ["A"])).Status);
    }

    [Fact]
    public void Uniqueness_filter_type_and_state()
    {
        Assert.Equal("Unique", Assert.Single(Compare(Ix(unique: true), Ix()).Differences).Property);
        Assert.Equal(DifferenceStatus.Equal, Compare(Ix(filter: "([Email] IS NOT NULL)"), Ix(filter: "(Email IS NOT NULL)")).Status);
        Assert.Equal("Filter", Assert.Single(Compare(Ix(filter: "([Email] IS NOT NULL)"), Ix()).Differences).Property);
        Assert.Equal("Type", Assert.Single(Compare(Ix(kind: IndexKind.Clustered), Ix()).Differences).Property);
        Assert.Equal("Enabled", Assert.Single(Compare(Ix(), Ix(disabled: true)).Differences).Property);
    }

    [Fact]
    public void Fill_factor_is_ignored_by_default()
    {
        Assert.Equal(DifferenceStatus.Equal, Compare(Ix(fillFactor: 80), Ix()).Status);
        var strict = new ComparisonOptions { IgnoreFillFactor = false };
        Assert.Equal("FILLFACTOR", Assert.Single(Compare(Ix(fillFactor: 80), Ix(), strict).Differences).Property);
        Assert.Equal(DifferenceStatus.Equal, Compare(Ix(fillFactor: 100), Ix(fillFactor: 0), strict).Status);
    }
}
