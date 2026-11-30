using System.Text.Json;
using System.Text.Json.Serialization;
using DbCompare.Application.Connections;
using DbCompare.Application.Interfaces;

namespace DbCompare.Infrastructure.Profiles;

/// <summary>
/// Stores connection profiles as JSON in the user's profile folder. Passwords are written only in protected
/// form; the clear-text password never touches disk.
/// </summary>
public sealed class JsonConnectionProfileStore(ISecretProtector protector, string? filePath = null) : IConnectionProfileStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly SemaphoreSlim _gate = new(1, 1);

    public string FilePath { get; } = filePath ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DbCompare", "profiles.json");

    public async Task<IReadOnlyList<ConnectionProfile>> LoadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(FilePath))
            return [];
        await using var stream = File.OpenRead(FilePath);
        return await JsonSerializer.DeserializeAsync<List<ConnectionProfile>>(stream, JsonOptions, cancellationToken).ConfigureAwait(false) ?? [];
    }

    public async Task SaveAsync(ConnectionProfile profile, string? password, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var stored = profile with
            {
                ProtectedPassword = profile.Authentication == AuthenticationMode.SqlServer && !string.IsNullOrEmpty(password)
                    ? protector.Protect(password)
                    : null,
            };
            var profiles = (await LoadAsync(cancellationToken).ConfigureAwait(false))
                .Where(p => !string.Equals(p.Name, profile.Name, StringComparison.OrdinalIgnoreCase))
                .Append(stored)
                .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            await WriteAsync(profiles, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task DeleteAsync(string name, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var profiles = (await LoadAsync(cancellationToken).ConfigureAwait(false))
                .Where(p => !string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
                .ToList();
            await WriteAsync(profiles, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public ConnectionSettings ToSettings(ConnectionProfile profile) => new()
    {
        Server = profile.Server,
        Database = profile.Database,
        Authentication = profile.Authentication,
        UserName = profile.UserName,
        Password = profile.ProtectedPassword is null ? null : protector.Unprotect(profile.ProtectedPassword),
        Encrypt = profile.Encrypt,
        TrustServerCertificate = profile.TrustServerCertificate,
    };

    private async Task WriteAsync(List<ConnectionProfile> profiles, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        // Write to a temp file and swap, so a crash mid-write cannot corrupt the existing profiles.
        var temp = FilePath + ".tmp";
        await using (var stream = File.Create(temp))
        {
            await JsonSerializer.SerializeAsync(stream, profiles, JsonOptions, cancellationToken).ConfigureAwait(false);
        }
        File.Move(temp, FilePath, overwrite: true);
    }
}
