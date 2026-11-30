using DbCompare.Domain.Comparison;
using DbCompare.Domain.Synchronization;
using DbCompare.Infrastructure.Metadata;
using DbCompare.Infrastructure.SqlGeneration;
using DbCompare.Infrastructure.SqlServer;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;

namespace DbCompare.Tests.Integration;

/// <summary>Each test class gets its own pair of scratch databases, because these tests change Target.</summary>
public abstract class SyncTestBase(SampleDatabasesFixture db)
{
    protected SampleDatabasesFixture Db { get; } = db;
    private static readonly SqlConnectionFactory Connections = new(NullLogger<SqlConnectionFactory>.Instance);
    protected readonly SqlServerScriptGenerator Generator = new();
    protected readonly SqlSynchronizationService Sync = new(Connections, NullLogger<SqlSynchronizationService>.Instance);

    protected async Task<SchemaComparisonResult> CompareAsync()
    {
        var reader = new SqlServerMetadataReader(Connections, NullLogger<SqlServerMetadataReader>.Instance);
        return SchemaComparer.CreateDefault().Compare(
            await reader.ReadSchemaAsync(Db.Settings(Db.SourceDb), null, CancellationToken.None),
            await reader.ReadSchemaAsync(Db.Settings(Db.TargetDb), null, CancellationToken.None),
            ComparisonOptions.Default);
    }

    protected static IEnumerable<ObjectDifference> Flatten(IEnumerable<ObjectDifference> items) =>
        items.SelectMany(i => new[] { i }.Concat(Flatten(i.Children)));

    protected async Task ExecuteOnTargetAsync(string sql)
    {
        var s = Db.Settings(Db.TargetDb);
        await using var c = new SqlConnection(SqlConnectionFactory.BuildConnectionString(s));
        await c.OpenAsync();
        await using var cmd = new SqlCommand(sql, c);
        await cmd.ExecuteNonQueryAsync();
    }
}

public class SyncAppliesChangesTests(SampleDatabasesFixture db) : SyncTestBase(db), IClassFixture<SampleDatabasesFixture>
{
    [IntegrationFact]
    public async Task Synchronizing_all_programmable_objects_makes_them_equal()
    {
        var before = await CompareAsync();
        var selected = Flatten(before.Objects).Where(d => Generator.CanSynchronize(d, out _)).ToList();
        Assert.Contains(selected, d => d.Name == "GetUser");
        Assert.Contains(selected, d => d.Name == "TR_Users_Audit");

        var script = Generator.Generate(before, selected);
        var result = await Sync.ExecuteAsync(Db.Settings(Db.TargetDb), script, null, CancellationToken.None);
        Assert.True(result.Success, result.Message);

        var after = (await CompareAsync()).Objects.ToDictionary(o => o.QualifiedName);
        Assert.Equal(DifferenceStatus.Equal, after["dbo.GetUser"].Status);
        Assert.Equal(DifferenceStatus.Equal, after["dbo.CountUsers"].Status);
        Assert.Equal(DifferenceStatus.Equal, after["dbo.FullPrice"].Status);
        Assert.Equal(DifferenceStatus.Equal, after["dbo.Users"].Child(SchemaObjectType.Trigger, "TR_Users_Audit")!.Status);
    }
}

public class SyncSafetyTests(SampleDatabasesFixture db) : SyncTestBase(db), IClassFixture<SampleDatabasesFixture>
{
    [IntegrationFact]
    public async Task A_failing_step_rolls_back_every_earlier_step()
    {
        var before = await CompareAsync();
        var script = Generator.Generate(before, before.Objects.Where(o => o.Name is "GetUser" or "CountUsers"));
        var broken = new SyncScript
        {
            TargetServer = script.TargetServer,
            TargetDatabase = script.TargetDatabase,
            Steps =
            [
                .. script.Steps,
                new SyncStep
                {
                    Difference = before.Objects.First(), Action = SyncAction.SetState, Description = "Broken step",
                    Batches = ["SELECT * FROM dbo.TableThatDoesNotExist;"], TargetObjectName = "[dbo].[Users]",
                    ExpectedTargetDefinition = null,
                },
            ],
        };

        var result = await Sync.ExecuteAsync(Db.Settings(Db.TargetDb), broken, null, CancellationToken.None);

        Assert.False(result.Success);
        Assert.True(result.RolledBack);
        Assert.Equal("Broken step", result.FailedStep?.Description);
        var after = (await CompareAsync()).Objects.ToDictionary(o => o.QualifiedName);
        Assert.Equal(DifferenceStatus.Modified, after["dbo.GetUser"].Status);
        Assert.Equal(DifferenceStatus.Modified, after["dbo.CountUsers"].Status);
    }

    /// <summary>Runs the copied/saved script the way SSMS does: batch by batch on one connection, errors not stopping the run.</summary>
    [IntegrationFact]
    public async Task Rendered_script_stops_and_rolls_back_when_run_like_ssms()
    {
        var before = await CompareAsync();
        var script = Generator.Generate(before, before.Objects.Where(o => o.Name is "GetUser" or "CountUsers"));
        var broken = new SyncScript
        {
            TargetServer = script.TargetServer,
            TargetDatabase = script.TargetDatabase,
            Steps =
            [
                script.Steps[0],
                new SyncStep
                {
                    Difference = before.Objects.First(), Action = SyncAction.SetState, Description = "Broken step",
                    Batches = ["SELECT * FROM dbo.TableThatDoesNotExist;"], TargetObjectName = "[dbo].[Users]",
                },
                script.Steps[1],
            ],
        };

        var s = Db.Settings(Db.TargetDb);
        await using var c = new SqlConnection(SqlConnectionFactory.BuildConnectionString(s));
        await c.OpenAsync();
        int failures = 0;
        foreach (var batch in System.Text.RegularExpressions.Regex.Split(broken.ToSql(), @"^GO\s*$", System.Text.RegularExpressions.RegexOptions.Multiline))
        {
            if (string.IsNullOrWhiteSpace(batch)) continue;
            try { await new SqlCommand(batch, c).ExecuteNonQueryAsync(); }
            catch (SqlException) { failures++; }
        }

        Assert.Equal(1, failures);
        var after = (await CompareAsync()).Objects.ToDictionary(o => o.QualifiedName);
        Assert.Equal(DifferenceStatus.Modified, after["dbo.GetUser"].Status);
        Assert.Equal(DifferenceStatus.Modified, after["dbo.CountUsers"].Status);
    }

    [IntegrationFact]
    public async Task Script_for_another_database_is_refused()
    {
        var before = await CompareAsync();
        var script = Generator.Generate(before, before.Objects.Where(o => o.Name == "GetUser"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Sync.ExecuteAsync(Db.Settings(Db.SourceDb), script, null, CancellationToken.None));
    }
}

public class SyncStaleTargetTests(SampleDatabasesFixture db) : SyncTestBase(db), IClassFixture<SampleDatabasesFixture>
{
    [IntegrationFact]
    public async Task Target_changed_after_comparison_stops_without_changes()
    {
        var before = await CompareAsync();
        var script = Generator.Generate(before, before.Objects.Where(o => o.Name is "GetUser" or "FullPrice"));

        // Someone edits GetUser in Target between the comparison and the sync.
        await ExecuteOnTargetAsync("ALTER PROCEDURE dbo.GetUser @Id int AS SELECT 42 AS SomeoneElsesChange;");

        var result = await Sync.ExecuteAsync(Db.Settings(Db.TargetDb), script, null, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("changed in Target after the comparison", result.Message);
        var after = (await CompareAsync()).Objects.ToDictionary(o => o.QualifiedName);
        Assert.Equal(DifferenceStatus.SourceOnly, after["dbo.FullPrice"].Status); // nothing was applied
    }
}
