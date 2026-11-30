using DbCompare.Domain.Models;
using DbCompare.Infrastructure.Metadata;

namespace DbCompare.Tests.Infrastructure;

public class SchemaAssemblerTests
{
    private static MetadataRowSet Rows() => new()
    {
        Info = new DatabaseInfoRow("srv", "Shop", "16.0.4135.4", "Developer Edition", 3, 160, "SQL_Latin1_General_CP1_CI_AS", true),
        Tables = [new TableRow(1, "dbo", "Users", false), new TableRow(2, "dbo", "Roles", false)],
        Columns =
        [
            new ColumnRow(1, 1, "Id", "int", null, 4, 10, 0, false, true, 1, 1, false, null, false, null, false, false, null, null, null),
            new ColumnRow(1, 3, "RoleId", "int", null, 4, 10, 0, true, false, null, null, false, null, false, null, false, false, null, null, null),
            new ColumnRow(1, 2, "Name", "nvarchar", null, 200, 0, 0, false, false, null, null, false, null, false, "SQL_Latin1_General_CP1_CI_AS", false, false,
                "DF__Users__Name__1", "(N'')", true),
            new ColumnRow(2, 1, "Id", "int", null, 4, 10, 0, false, false, null, null, false, null, false, null, false, false, null, null, null),
        ],
        KeyConstraints = [new KeyConstraintRow(1, "PK_Users", "PK", false, 1, 1, 0, false, false, true, true)],
        Indexes =
        [
            new IndexRow(1, 2, "IX_Users_Name", 2, false, "([Name]<>'')", false, 90, false, false, true, true),
            new IndexRow(1, 3, "NCCI_Users", 6, false, null, false, 0, false, false, true, true),
        ],
        IndexColumns =
        [
            new IndexColumnRow(1, 1, "Id", 1, false, false, 1),
            new IndexColumnRow(1, 2, "Name", 1, true, false, 1),
            new IndexColumnRow(1, 2, "RoleId", 0, false, true, 2),
            new IndexColumnRow(1, 3, "Name", 0, false, false, 2),
            new IndexColumnRow(1, 3, "Id", 0, false, false, 1),
        ],
        ForeignKeys = [new ForeignKeyRow(1, 10, "FK_Users_Roles", false, "dbo", "Roles", 1, 0, false, false, false)],
        ForeignKeyColumns = [new ForeignKeyColumnRow(10, 1, "RoleId", "Id")],
        CheckConstraints = [new CheckConstraintRow(1, "CK_Users_Name", false, "(len([Name])>(0))", "Name", false, false, false)],
        Modules =
        [
            new ModuleRow(20, "dbo", "UsersView", "V", "CREATE VIEW dbo.UsersView AS SELECT Id FROM dbo.Users", true, true, false, false),
            new ModuleRow(21, "dbo", "GetUser", "P", null, true, true, false, true),
            new ModuleRow(22, "dbo", "Square", "FN", "CREATE FUNCTION dbo.Square(@x int) RETURNS int AS BEGIN RETURN @x*@x END", true, true, false, false),
            new ModuleRow(23, "dbo", "ClrFn", "FS", null, true, true, false, false),
        ],
        Triggers =
        [
            new TriggerRow(30, "TR_Users_Audit", 1, 1, "TR", true, false, false, "CREATE TRIGGER ...", true, true, false),
            new TriggerRow(31, "TR_DDL", 0, 0, "TR", false, false, false, "CREATE TRIGGER TR_DDL ON DATABASE ...", true, true, false),
        ],
        TriggerEvents = [new TriggerEventRow(30, "UPDATE"), new TriggerEventRow(30, "INSERT"), new TriggerEventRow(31, "CREATE_TABLE")],
        Parameters =
        [
            new ParameterRow(21, 1, "@Id", "int", null, 4, 10, 0, false, false),
            new ParameterRow(22, 0, "", "int", null, 4, 10, 0, true, false),
            new ParameterRow(22, 1, "@x", "int", null, 4, 10, 0, false, false),
        ],
        Dependencies = [new DependencyRow(20, 1), new DependencyRow(20, 999)],
    };

    [Fact]
    public void Builds_tables_with_columns_in_physical_order_and_constraints()
    {
        var schema = SchemaAssembler.Build(Rows());
        var users = schema.Tables.Single(t => t.Name.Name == "Users");

        Assert.Equal(["Id", "Name", "RoleId"], users.Columns.Select(c => c.Name));
        Assert.True(users.Columns[0].IsIdentity);
        Assert.Equal("nvarchar(100)", users.Columns[1].DataType.ToSql());
        Assert.Equal("(N'')", users.Columns[1].Default!.Definition);
        Assert.True(users.Columns[1].Default!.IsSystemNamed);

        Assert.Equal("PK_Users", users.PrimaryKey!.Name);
        Assert.True(users.PrimaryKey.IsClustered);
        Assert.Equal("Id", Assert.Single(users.PrimaryKey.Columns).Name);

        var fk = Assert.Single(users.ForeignKeys);
        Assert.Equal((new ObjectName("dbo", "Roles"), ReferentialAction.Cascade), (fk.ReferencedTable, fk.OnDelete));
        Assert.Equal("Name", Assert.Single(users.CheckConstraints).ColumnName);
    }

    [Fact]
    public void Splits_key_and_included_columns_and_handles_columnstore()
    {
        var users = SchemaAssembler.Build(Rows()).Tables.Single(t => t.Name.Name == "Users");

        var ix = users.Indexes.Single(i => i.Name == "IX_Users_Name");
        Assert.Equal(new IndexColumn("Name", true), Assert.Single(ix.KeyColumns));
        Assert.Equal(["RoleId"], ix.IncludedColumns);
        Assert.Equal((byte)90, ix.Storage.FillFactor);

        var cs = users.Indexes.Single(i => i.Name == "NCCI_Users");
        Assert.Equal(IndexKind.NonClusteredColumnstore, cs.Kind);
        Assert.Empty(cs.KeyColumns);
        Assert.Equal(["Id", "Name"], cs.IncludedColumns);
    }

    [Fact]
    public void Builds_modules_with_unavailable_reasons_and_return_types()
    {
        var schema = SchemaAssembler.Build(Rows());

        Assert.Equal("UsersView", Assert.Single(schema.Views).Name.Name);
        var proc = Assert.Single(schema.Procedures);
        Assert.Equal(DefinitionUnavailableReason.Encrypted, proc.DefinitionUnavailableReason);
        Assert.Equal("@Id", Assert.Single(proc.Parameters).Name);

        var square = schema.Functions.Single(f => f.Name.Name == "Square");
        Assert.Equal((FunctionKind.Scalar, "int"), (square.Kind, square.ReturnType));
        Assert.Equal("@x", Assert.Single(square.Parameters).Name);
        Assert.Equal(DefinitionUnavailableReason.Clr, schema.Functions.Single(f => f.Name.Name == "ClrFn").DefinitionUnavailableReason);
    }

    [Fact]
    public void Attaches_dml_triggers_to_parents_and_keeps_ddl_triggers_at_database_level()
    {
        var schema = SchemaAssembler.Build(Rows());
        var trigger = Assert.Single(schema.Tables.Single(t => t.Name.Name == "Users").Triggers);

        Assert.Equal(new ObjectName("dbo", "TR_Users_Audit"), trigger.Name);
        Assert.Equal(new ObjectName("dbo", "Users"), trigger.Parent);
        Assert.True(trigger.IsDisabled);
        Assert.Equal(["INSERT", "UPDATE"], trigger.Events);

        var ddl = Assert.Single(schema.DatabaseTriggers);
        Assert.Equal((TriggerScope.Database, ""), (ddl.Scope, ddl.Name.Schema));
    }

    [Fact]
    public void Resolves_dependencies_and_drops_unknown_ids()
    {
        var deps = SchemaAssembler.Build(Rows()).Dependencies;
        Assert.Contains(new ObjectDependency(new ObjectName("dbo", "UsersView"), new ObjectName("dbo", "Users")), deps);
        Assert.Contains(new ObjectDependency(new ObjectName("dbo", "Users"), new ObjectName("dbo", "Roles")), deps); // from the FK
        Assert.Equal(2, deps.Count);
    }

    [Fact]
    public void Database_info()
    {
        var info = SchemaAssembler.Build(Rows()).Info;
        Assert.Equal((16, 160, "SQL_Latin1_General_CP1_CI_AS"), (info.MajorVersion, info.CompatibilityLevel, info.Collation));
    }
}
