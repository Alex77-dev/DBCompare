namespace DbCompare.Application.Interfaces;

public enum DatabaseErrorKind
{
    ConnectionFailed,
    AuthenticationFailed,
    DatabaseUnavailable,
    PermissionDenied,
    Timeout,
    Other,
}

/// <summary>A database error translated into a message a user can act on. The original exception is kept as InnerException.</summary>
public sealed class DatabaseAccessException(DatabaseErrorKind kind, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public DatabaseErrorKind Kind { get; } = kind;
}
