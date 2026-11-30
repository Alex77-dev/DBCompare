using DbCompare.Application.Connections;
using DbCompare.Application.Interfaces;
using DbCompare.Application.Services;
using DbCompare.Domain.Comparison;
using DbCompare.Domain.Models;
using Microsoft.Extensions.Logging.Abstractions;
using static DbCompare.Tests.Build;

namespace DbCompare.Tests.Infrastructure;

public class SchemaComparisonServiceTests
{
    private sealed class FakeReader(Func<ConnectionSettings, DatabaseSchema> read) : IDatabaseMetadataReader
    {
        public List<string> Databases { get; } = [];

        public Task<DatabaseSchema> ReadSchemaAsync(ConnectionSettings settings, IProgress<string>? progress, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (Databases) Databases.Add(settings.Database);
            return Task.FromResult(read(settings));
        }
    }

    private static readonly ConnectionSettings Source = new() { Server = "s", Database = "Source" };
    private static readonly ConnectionSettings Target = new() { Server = "s", Database = "Target" };

    [Fact]
    public async Task Reads_both_sides_and_compares()
    {
        var reader = new FakeReader(s => s.Database == "Source" ? Schema(tables: [Users()]) : Schema());
        var service = new SchemaComparisonService(reader, SchemaComparer.CreateDefault(), NullLogger<SchemaComparisonService>.Instance);

        var result = await service.CompareAsync(Source, Target, ComparisonOptions.Default, null, CancellationToken.None);

        Assert.Equal(["Source", "Target"], reader.Databases.Order());
        Assert.Equal(DifferenceStatus.SourceOnly, Assert.Single(result.Objects).Status);
    }

    [Fact]
    public async Task Honors_cancellation()
    {
        var service = new SchemaComparisonService(new FakeReader(_ => Schema()), SchemaComparer.CreateDefault(), NullLogger<SchemaComparisonService>.Instance);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.CompareAsync(Source, Target, ComparisonOptions.Default, null, cts.Token));
    }
}
