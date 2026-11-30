using System.Data.Common;
using DbCompare.Application.Connections;
using DbCompare.Application.Interfaces;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace DbCompare.Infrastructure.SqlServer;

public sealed class SqlConnectionFactory(ILogger<SqlConnectionFactory> logger) : IDatabaseConnectionFactory
{
    public const string ApplicationName = "DbCompare";

    public static string BuildConnectionString(ConnectionSettings settings)
    {
        var builder = new SqlConnectionStringBuilder
        {
            DataSource = settings.Server,
            InitialCatalog = settings.Database,
            Encrypt = settings.Encrypt ? SqlConnectionEncryptOption.Mandatory : SqlConnectionEncryptOption.Optional,
            TrustServerCertificate = settings.TrustServerCertificate,
            ConnectTimeout = settings.ConnectTimeoutSeconds,
            ApplicationName = ApplicationName,
            // Never keep the password readable on the connection object after it opens.
            PersistSecurityInfo = false,
            MultipleActiveResultSets = false,
        };
        if (settings.Authentication == AuthenticationMode.Windows)
        {
            builder.IntegratedSecurity = true;
        }
        else
        {
            builder.UserID = settings.UserName ?? string.Empty;
            builder.Password = settings.Password ?? string.Empty;
        }
        return builder.ConnectionString;
    }

    public async Task<DbConnection> OpenAsync(ConnectionSettings settings, CancellationToken cancellationToken)
    {
        var connection = new SqlConnection(BuildConnectionString(settings));
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            logger.LogInformation("Connected to {Database}", settings.Describe());
            return connection;
        }
        catch (SqlException ex)
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            logger.LogWarning("Connection to {Database} failed: error {Number}", settings.Describe(), ex.Number);
            throw SqlErrorTranslator.Translate(ex, settings);
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public async Task<ConnectionTestResult> TestAsync(ConnectionSettings settings, CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = await OpenAsync(settings, cancellationToken).ConfigureAwait(false);
            return ConnectionTestResult.Ok(connection.ServerVersion);
        }
        catch (DatabaseAccessException ex)
        {
            return ConnectionTestResult.Failed(ex.Message);
        }
    }
}
