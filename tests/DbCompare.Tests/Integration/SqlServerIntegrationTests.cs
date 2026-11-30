using System.Text.RegularExpressions;
using DbCompare.Application.Connections;
using DbCompare.Domain.Comparison;
using DbCompare.Domain.Models;
using DbCompare.Infrastructure.Metadata;
using DbCompare.Infrastructure.SqlServer;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;

namespace DbCompare.Tests.Integration;

/// <summary>
/// Runs only when DBCOMPARE_TEST_SQLSERVER holds a connection string to a disposable SQL Server instance
/// (a login that may CREATE and DROP databases), for example:
///   Server=localhost,1433;User ID=sa;Password=...;TrustServerCertificate=True
/// The tests create two scratch databases from tests/sql/source.sql and target.sql and drop them afterwards.
/// </summary>
public sealed class IntegrationFactAttribute : FactAttribute
{
    public const string Variable = "DBCOMPARE_TEST_SQLSERVER";

    public IntegrationFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable)))
            Skip = $"Set {Variable} to a SQL Server connection string to run integration tests.";
    }
}

public sealed class SampleDatabasesFixture : IAsyncLifetime
{
    private readonly string _suffix = Guid.NewGuid().ToString("N")[..8];
    private SqlConnectionStringBuilder? _server;

    public string SourceDb => $"DbCompareIT_Source_{_suffix}";
    public string TargetDb => $"DbCompareIT_Target_{_suffix}";

    public ConnectionSettings Settings(string database)
    {
        var b = _server!;
        return new ConnectionSettings
        {
            Server = b.DataSource,
            Database = database,
            Authentication = b.IntegratedSecurity ? AuthenticationMode.Windows : AuthenticationMode.SqlServer,
            UserName = b.UserID,
            Password = b.Password,
            Encrypt = b.Encrypt != SqlConnectionEncryptOption.Optional,
            TrustServerCertificate = b.TrustServerCertificate,
        };
    }

    public async Task InitializeAsync()
    {
        var cs = Environment.GetEnvironmentVariable(IntegrationFactAttribute.Variable);
        if (string.IsNullOrWhiteSpace(cs)) return;
        _server = new SqlConnectionStringBuilder(cs) { InitialCatalog = "master" };

        await ExecuteAsync("master", $"CREATE DATABASE [{SourceDb}]; CREATE DATABASE [{TargetDb}];");
        await RunScriptAsync(SourceDb, "source.sql");
        await RunScriptAsync(TargetDb, "target.sql");
    }

    public async Task DisposeAsync()
    {
        if (_server is null) return;
        foreach (var db in new[] { SourceDb, TargetDb })
            await ExecuteAsync("master", $"IF DB_ID(N'{db}') IS NOT NULL BEGIN ALTER DATABASE [{db}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{db}]; END");
    }

    private async Task RunScriptAsync(string database, string file)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "sql", file);
        var batches = Regex.Split(await File.ReadAllTextAsync(path), @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        foreach (var batch in batches.Where(b => !string.IsNullOrWhiteSpace(b)))
            await ExecuteAsync(database, batch);
    }

    private async Task ExecuteAsync(string database, string sql)
    {
        var b = new SqlConnectionStringBuilder(_server!.ConnectionString) { InitialCatalog = database };
        await using var connection = new SqlConnection(b.ConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}

public class SqlServerIntegrationTests(SampleDatabasesFixture db) : IClassFixture<SampleDatabasesFixture>
{
    private static SqlServerMetadataReader Reader() =>
        new(new SqlConnectionFactory(NullLogger<SqlConnectionFactory>.Instance), NullLogger<SqlServerMetadataReader>.Instance);

    private async Task<SchemaComparisonResult> CompareAsync(string source, string target) =>
        SchemaComparer.CreateDefault().Compare(
            await Reader().ReadSchemaAsync(db.Settings(source), null, CancellationToken.None),
            await Reader().ReadSchemaAsync(db.Settings(target), null, CancellationToken.None),
            ComparisonOptions.Default);

    [IntegrationFact]
    public async Task Identical_databases_compare_equal()
    {
        var result = await CompareAsync(db.SourceDb, db.SourceDb);
        Assert.True(result.AreIdentical, string.Join("\n", result.Objects.Where(o => o.Status != DifferenceStatus.Equal)));
    }

    [IntegrationFact]
    public async Task Reads_the_sample_schema()
    {
        var schema = await Reader().ReadSchemaAsync(db.Settings(db.SourceDb), null, CancellationToken.None);

        var users = schema.Tables.Single(t => t.Name.Name == "Users");
        Assert.Equal(["Id", "Name", "Email", "RoleId", "CreatedDate"], users.Columns.Select(c => c.Name));
        Assert.True(users.Columns[0].IsIdentity);
        Assert.Equal("nvarchar(100)", users.Columns[1].DataType.ToSql());
        Assert.NotNull(users.Columns[4].Default);
        Assert.Equal(ReferentialAction.Cascade, Assert.Single(users.ForeignKeys).OnDelete);
        Assert.Equal(["INSERT", "UPDATE"], Assert.Single(users.Triggers).Events);
        Assert.Contains(schema.Dependencies, d => d.Referencing.Name == "UsersView" && d.Referenced.Name == "Users");
        Assert.Null(schema.Tables.Single(t => t.Name.Name == "AuditLog").GetRowIdentityColumns());
    }

    [IntegrationFact]
    public async Task Detects_every_planted_difference()
    {
        var result = await CompareAsync(db.SourceDb, db.TargetDb);
        var o = result.Objects.ToDictionary(x => x.QualifiedName);

        var users = o["dbo.Users"];
        Assert.Equal(DifferenceStatus.Modified, users.Status);
        Assert.Equal("Length", Assert.Single(users.Child(SchemaObjectType.Column, "Name")!.Differences).Property);
        Assert.Equal(DifferenceStatus.SourceOnly, users.Child(SchemaObjectType.Column, "CreatedDate")!.Status);
        Assert.Equal(DifferenceStatus.TargetOnly, users.Child(SchemaObjectType.Column, "LegacyCode")!.Status);
        Assert.Equal(DifferenceStatus.SourceOnly, users.Child(SchemaObjectType.Index, "IX_Users_Email")!.Status);
        Assert.Equal("ON DELETE", Assert.Single(users.Child(SchemaObjectType.ForeignKey, "FK_Users_Roles")!.Differences).Property);
        Assert.Equal(DifferenceStatus.Equal, users.Child(SchemaObjectType.CheckConstraint, "CK_Users_Name")!.Status);
        Assert.Equal("Enabled", Assert.Single(users.Child(SchemaObjectType.Trigger, "TR_Users_Audit")!.Differences).Property);

        Assert.True(o["dbo.Products"].RequiresTableRebuild);
        Assert.Equal(DifferenceStatus.Equal, o["dbo.Roles"].Status);
        Assert.Equal(DifferenceStatus.TargetOnly, o["dbo.OldStuff"].Status);
        Assert.Contains(o["dbo.AuditLog"].Warnings, w => w.Contains("No primary key"));

        Assert.Equal(DifferenceStatus.Equal, o["dbo.UsersView"].Status);
        Assert.Equal(DifferenceStatus.Modified, o["dbo.GetUser"].Status);
        Assert.Equal("Data type", Assert.Single(o["dbo.CountUsers"].Child(SchemaObjectType.Parameter, "@Count")!.Differences).Property);
        Assert.Equal(DifferenceStatus.SourceOnly, o["dbo.FullPrice"].Status);
        Assert.Equal(DifferenceStatus.Equal, o["dbo.UsersByRole"].Status);
    }
}
