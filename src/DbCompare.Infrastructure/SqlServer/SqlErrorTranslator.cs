using DbCompare.Application.Connections;
using DbCompare.Application.Interfaces;
using Microsoft.Data.SqlClient;

namespace DbCompare.Infrastructure.SqlServer;

/// <summary>Turns SqlException numbers into messages a user can act on.</summary>
internal static class SqlErrorTranslator
{
    public static DatabaseAccessException Translate(SqlException ex, ConnectionSettings settings) =>
        Translate(ex.Number, ex.Message, settings, ex);

    internal static DatabaseAccessException Translate(int number, string rawMessage, ConnectionSettings settings, Exception? inner = null)
    {
        var where = settings.Describe();
        var (kind, message) = number switch
        {
            18456 => (DatabaseErrorKind.AuthenticationFailed, $"Login failed for {where}. Check the user name and password, or whether the login is allowed on this server."),
            18452 => (DatabaseErrorKind.AuthenticationFailed, $"Windows authentication was rejected by {settings.Server}. Try SQL Server authentication or check the domain trust."),
            4060 => (DatabaseErrorKind.DatabaseUnavailable, $"Database '{settings.Database}' does not exist on {settings.Server}, or this login cannot open it."),
            -2 => (DatabaseErrorKind.Timeout, $"The operation on {where} timed out. The server may be busy, or metadata may be locked by a running schema change."),
            -1 or 2 or 53 or 11001 or 10060 or 10061 => (DatabaseErrorKind.ConnectionFailed, $"Cannot reach server '{settings.Server}'. Check the server name, that SQL Server is running, and that the network or firewall allows the connection."),
            229 or 230 or 262 or 297 or 300 => (DatabaseErrorKind.PermissionDenied, $"Permission denied on {where}: {rawMessage}"),
            1222 => (DatabaseErrorKind.Timeout, $"A lock on {where} blocked the operation: {rawMessage}"),
            _ when rawMessage.Contains("certificate", StringComparison.OrdinalIgnoreCase) =>
                (DatabaseErrorKind.ConnectionFailed, $"The server's TLS certificate for {settings.Server} is not trusted. Install a trusted certificate, or tick 'Trust server certificate' if you accept the risk."),
            _ => (DatabaseErrorKind.Other, $"SQL Server error {number} on {where}: {rawMessage}"),
        };
        return new DatabaseAccessException(kind, message, inner);
    }
}
