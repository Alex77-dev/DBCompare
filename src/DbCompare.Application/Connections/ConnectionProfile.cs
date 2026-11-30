namespace DbCompare.Application.Connections;

/// <summary>
/// A saved connection. The password is never stored in clear text: <see cref="ProtectedPassword"/> holds it
/// encrypted by <see cref="Interfaces.ISecretProtector"/> (DPAPI, current Windows user, on Windows).
/// </summary>
public sealed record ConnectionProfile
{
    public required string Name { get; init; }
    public required string Server { get; init; }
    public required string Database { get; init; }
    public AuthenticationMode Authentication { get; init; } = AuthenticationMode.Windows;
    public string? UserName { get; init; }
    public string? ProtectedPassword { get; init; }
    public bool Encrypt { get; init; } = true;
    public bool TrustServerCertificate { get; init; }
}
