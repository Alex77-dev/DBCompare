using DbCompare.Application.Connections;
using DbCompare.Domain.Models;

namespace DbCompare.Application.Interfaces;

/// <summary>Reads a schema snapshot. Implementations only run SELECT statements and never modify the database.</summary>
public interface IDatabaseMetadataReader
{
    Task<DatabaseSchema> ReadSchemaAsync(ConnectionSettings settings, IProgress<string>? progress, CancellationToken cancellationToken);
}
