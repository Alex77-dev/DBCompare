namespace DbCompare.Application.Connections;

public enum AuthenticationMode
{
    Windows,
    SqlServer,
}

/// <summary>Which side of the comparison a connection belongs to. Target is the only side that is ever modified.</summary>
public enum DatabaseRole
{
    Source,
    Target,
}

/// <summary>How to reach one database. Holds the password in memory only; never log or serialize this type as is.</summary>
public sealed record ConnectionSettings
{
    public required string Server { get; init; }
    public required string Database { get; init; }
    public AuthenticationMode Authentication { get; init; } = AuthenticationMode.Windows;
    public string? UserName { get; init; }
    public string? Password { get; init; }
    public bool Encrypt { get; init; } = true;
    public bool TrustServerCertificate { get; init; }
    public int ConnectTimeoutSeconds { get; init; } = 15;

    /// <summary>Timeout for metadata queries. Catalog reads on very large databases can be slow.</summary>
    public int CommandTimeoutSeconds { get; init; } = 120;

    /// <summary>Safe for logs: server, database and user, never the password.</summary>
    public string Describe() =>
        Authentication == AuthenticationMode.Windows
            ? $"[{Server}].[{Database}] (Windows authentication)"
            : $"[{Server}].[{Database}] (SQL login {UserName})";

    // Records print every property in ToString(); keep the password out of accidental logging.
    public override string ToString() => Describe();
}
