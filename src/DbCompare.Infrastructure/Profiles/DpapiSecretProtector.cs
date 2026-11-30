using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using DbCompare.Application.Interfaces;

namespace DbCompare.Infrastructure.Profiles;

/// <summary>
/// Encrypts secrets with Windows DPAPI for the current user: only the same Windows account on the same machine
/// can decrypt them. Saved profiles therefore do not roam to other machines or users.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiSecretProtector : ISecretProtector
{
    // Extra entropy ties the ciphertext to this application, so other DPAPI consumers cannot decrypt it by accident.
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("DbCompare.ConnectionProfiles.v1");

    public string Protect(string secret) =>
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(secret), Entropy, DataProtectionScope.CurrentUser));

    public string Unprotect(string protectedSecret) =>
        Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(protectedSecret), Entropy, DataProtectionScope.CurrentUser));
}
