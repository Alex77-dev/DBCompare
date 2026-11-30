using DbCompare.Application.Connections;

namespace DbCompare.Application.Interfaces;

public interface IConnectionProfileStore
{
    Task<IReadOnlyList<ConnectionProfile>> LoadAsync(CancellationToken cancellationToken);

    /// <summary>Adds or replaces a profile by name. Pass the clear-text password; the store protects it.</summary>
    Task SaveAsync(ConnectionProfile profile, string? password, CancellationToken cancellationToken);

    Task DeleteAsync(string name, CancellationToken cancellationToken);

    /// <summary>Builds connection settings from a profile, decrypting its password.</summary>
    ConnectionSettings ToSettings(ConnectionProfile profile);
}

/// <summary>Encrypts secrets at rest. The Windows implementation uses DPAPI scoped to the current user.</summary>
public interface ISecretProtector
{
    string Protect(string secret);
    string Unprotect(string protectedSecret);
}
