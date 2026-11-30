using DbCompare.Application.Connections;
using DbCompare.Application.Interfaces;
using DbCompare.Infrastructure.Profiles;
using DbCompare.Infrastructure.SqlServer;
using Microsoft.Data.SqlClient;

namespace DbCompare.Tests.Infrastructure;

public class ConnectionSettingsTests
{
    private static readonly ConnectionSettings SqlLogin = new()
    {
        Server = "db01", Database = "Shop", Authentication = AuthenticationMode.SqlServer,
        UserName = "app", Password = "S3cret!", TrustServerCertificate = true,
    };

    [Fact]
    public void Description_and_ToString_never_contain_the_password()
    {
        Assert.DoesNotContain("S3cret!", SqlLogin.Describe());
        Assert.DoesNotContain("S3cret!", SqlLogin.ToString());
        Assert.Contains("app", SqlLogin.Describe());
    }

    [Fact]
    public void Connection_string_reflects_settings()
    {
        var b = new SqlConnectionStringBuilder(SqlConnectionFactory.BuildConnectionString(SqlLogin));
        Assert.Equal(("db01", "Shop", "app", false, true, false), (b.DataSource, b.InitialCatalog, b.UserID, b.IntegratedSecurity, b.TrustServerCertificate, b.PersistSecurityInfo));
        Assert.Equal(SqlConnectionEncryptOption.Mandatory, b.Encrypt);
        Assert.Equal(SqlConnectionFactory.ApplicationName, b.ApplicationName);

        var windows = new SqlConnectionStringBuilder(SqlConnectionFactory.BuildConnectionString(new ConnectionSettings { Server = "s", Database = "d", Encrypt = false }));
        Assert.True(windows.IntegratedSecurity);
        Assert.Equal(SqlConnectionEncryptOption.Optional, windows.Encrypt);
    }

    [Theory]
    [InlineData(18456, DatabaseErrorKind.AuthenticationFailed)]
    [InlineData(4060, DatabaseErrorKind.DatabaseUnavailable)]
    [InlineData(-2, DatabaseErrorKind.Timeout)]
    [InlineData(53, DatabaseErrorKind.ConnectionFailed)]
    [InlineData(229, DatabaseErrorKind.PermissionDenied)]
    [InlineData(50000, DatabaseErrorKind.Other)]
    public void Sql_errors_become_friendly_messages(int number, DatabaseErrorKind kind)
    {
        var ex = SqlErrorTranslator.Translate(number, "raw", SqlLogin);
        Assert.Equal(kind, ex.Kind);
        Assert.Contains("db01", ex.Message);
        Assert.DoesNotContain("S3cret!", ex.Message);
    }
}

public class JsonConnectionProfileStoreTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"dbcompare-{Guid.NewGuid():N}", "profiles.json");

    /// <summary>Stand-in for DPAPI so the test runs on any OS.</summary>
    private sealed class ReversingProtector : ISecretProtector
    {
        public string Protect(string secret) => "enc:" + new string(secret.Reverse().ToArray());
        public string Unprotect(string protectedSecret) => new(protectedSecret[4..].Reverse().ToArray());
    }

    [Fact]
    public async Task Saves_protected_password_and_round_trips()
    {
        var store = new JsonConnectionProfileStore(new ReversingProtector(), _path);
        var profile = new ConnectionProfile { Name = "Prod", Server = "db01", Database = "Shop", Authentication = AuthenticationMode.SqlServer, UserName = "app" };

        await store.SaveAsync(profile, "S3cret!", CancellationToken.None);

        Assert.DoesNotContain("S3cret!", await File.ReadAllTextAsync(_path));
        var loaded = Assert.Single(await store.LoadAsync(CancellationToken.None));
        Assert.Equal("S3cret!", store.ToSettings(loaded).Password);
    }

    [Fact]
    public async Task Replaces_by_name_and_deletes()
    {
        var store = new JsonConnectionProfileStore(new ReversingProtector(), _path);
        await store.SaveAsync(new ConnectionProfile { Name = "Dev", Server = "a", Database = "x" }, null, CancellationToken.None);
        await store.SaveAsync(new ConnectionProfile { Name = "dev", Server = "b", Database = "x" }, null, CancellationToken.None);

        Assert.Equal("b", Assert.Single(await store.LoadAsync(CancellationToken.None)).Server);

        await store.DeleteAsync("DEV", CancellationToken.None);
        Assert.Empty(await store.LoadAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Windows_authentication_profiles_store_no_password()
    {
        var store = new JsonConnectionProfileStore(new ReversingProtector(), _path);
        await store.SaveAsync(new ConnectionProfile { Name = "W", Server = "a", Database = "x" }, "ignored", CancellationToken.None);
        Assert.Null(Assert.Single(await store.LoadAsync(CancellationToken.None)).ProtectedPassword);
    }

    public void Dispose()
    {
        var dir = Path.GetDirectoryName(_path)!;
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
    }
}
