using System.Data.Common;
using DbCompare.Application.Connections;

namespace DbCompare.Application.Interfaces;

/// <summary>The spec's IDatabaseConnection: opens connections and checks that a database is reachable.</summary>
public interface IDatabaseConnectionFactory
{
    Task<DbConnection> OpenAsync(ConnectionSettings settings, CancellationToken cancellationToken);

    Task<ConnectionTestResult> TestAsync(ConnectionSettings settings, CancellationToken cancellationToken);
}

public sealed record ConnectionTestResult(bool Success, string Message, string? ServerVersion = null)
{
    public static ConnectionTestResult Ok(string serverVersion) => new(true, "Connected.", serverVersion);
    public static ConnectionTestResult Failed(string message) => new(false, message);
}
