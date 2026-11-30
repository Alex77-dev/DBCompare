using DbCompare.Domain.Comparison;
using DbCompare.Domain.Models;

namespace DbCompare.Tests;

/// <summary>Terse builders for test models.</summary>
internal static class Build
{
    public static DataType Int => new() { Name = "int", MaxLength = 4, Precision = 10 };
    public static DataType NVarChar(int chars) => new() { Name = "nvarchar", MaxLength = (short)(chars < 0 ? -1 : chars * 2) };
    public static DataType VarChar(int chars) => new() { Name = "varchar", MaxLength = (short)chars };
    public static DataType Decimal(byte p, byte s) => new() { Name = "decimal", MaxLength = 9, Precision = p, Scale = s };
    public static DataType DateTime2(byte scale = 7) => new() { Name = "datetime2", MaxLength = 8, Precision = 27, Scale = scale };

    public static Column Col(string name, DataType? type = null, bool nullable = false, int ordinal = 0,
        string? collation = null, bool identity = false, DefaultConstraint? @default = null) => new()
    {
        Name = name,
        DataType = type ?? Int,
        IsNullable = nullable,
        Ordinal = ordinal,
        Collation = collation,
        IsIdentity = identity,
        IdentitySeed = identity ? 1 : null,
        IdentityIncrement = identity ? 1 : null,
        Default = @default,
    };

    public static KeyConstraint Pk(string name, params string[] columns) => new()
    {
        Name = name,
        Kind = KeyConstraintKind.PrimaryKey,
        IsClustered = true,
        Columns = columns.Select(c => new IndexColumn(c)).ToList(),
    };

    public static Table Table(string name, params Column[] columns) => Table(name, null, columns);

    public static Table Table(string name, KeyConstraint? pk, params Column[] columns) => new()
    {
        Name = new ObjectName("dbo", name),
        Columns = columns.Select((c, i) => c.Ordinal == 0 ? Copy(c, i + 1) : c).ToList(),
        PrimaryKey = pk,
    };

    /// <summary>The standard Users table: Id int identity PK, Name nvarchar(100), Email nvarchar(200) null.</summary>
    public static Table Users(Action<List<Column>>? editColumns = null, KeyConstraint? pk = null)
    {
        var columns = new List<Column>
        {
            Col("Id", identity: true),
            Col("Name", NVarChar(100)),
            Col("Email", NVarChar(200), nullable: true),
        };
        editColumns?.Invoke(columns);
        return Table("Users", pk ?? Pk("PK_Users", "Id"), columns.ToArray());
    }

    public static DatabaseInfo Info(string db = "Db", string collation = "SQL_Latin1_General_CP1_CI_AS", string version = "16.0.1000.6", int compat = 160) => new()
    {
        ServerName = "server",
        DatabaseName = db,
        ProductVersion = version,
        Collation = collation,
        CompatibilityLevel = compat,
    };

    public static DatabaseSchema Schema(
        IEnumerable<Table>? tables = null,
        IEnumerable<View>? views = null,
        IEnumerable<StoredProcedure>? procedures = null,
        IEnumerable<SqlFunction>? functions = null,
        IEnumerable<Trigger>? databaseTriggers = null,
        DatabaseInfo? info = null) => new()
    {
        Info = info ?? Info(),
        Tables = tables?.ToList() ?? [],
        Views = views?.ToList() ?? [],
        Procedures = procedures?.ToList() ?? [],
        Functions = functions?.ToList() ?? [],
        DatabaseTriggers = databaseTriggers?.ToList() ?? [],
    };

    public static View View(string name, string definition) => new() { Name = new ObjectName("dbo", name), Definition = definition };

    public static StoredProcedure Proc(string name, string definition, params Parameter[] parameters) =>
        new() { Name = new ObjectName("dbo", name), Definition = definition, Parameters = parameters };

    public static Parameter Param(string name, DataType type, int ordinal, bool output = false) =>
        new() { Name = name, DataType = type, Ordinal = ordinal, IsOutput = output };

    public static Trigger DmlTrigger(string name, string table, string definition, bool disabled = false, params string[] events) => new()
    {
        Name = new ObjectName("dbo", name),
        Parent = new ObjectName("dbo", table),
        Definition = definition,
        IsDisabled = disabled,
        Events = events.Length > 0 ? events : ["INSERT"],
    };

    public static ComparisonContext Ctx(ComparisonOptions? options = null) => new(options ?? ComparisonOptions.Default, Info(), Info());

    private static Column Copy(Column c, int ordinal) => new()
    {
        Name = c.Name, Ordinal = ordinal, DataType = c.DataType, IsNullable = c.IsNullable, IsIdentity = c.IsIdentity,
        IdentitySeed = c.IdentitySeed, IdentityIncrement = c.IdentityIncrement, IsComputed = c.IsComputed,
        ComputedDefinition = c.ComputedDefinition, IsPersisted = c.IsPersisted, Collation = c.Collation,
        IsRowGuidCol = c.IsRowGuidCol, IsSparse = c.IsSparse, Default = c.Default,
    };
}
