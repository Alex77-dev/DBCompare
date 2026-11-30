using DbCompare.Application.Interfaces;
using DbCompare.Infrastructure.Metadata;
using DbCompare.Infrastructure.Profiles;
using DbCompare.Infrastructure.SqlGeneration;
using DbCompare.Infrastructure.SqlServer;
using Microsoft.Extensions.DependencyInjection;

namespace DbCompare.Infrastructure;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddDbCompareInfrastructure(this IServiceCollection services)
    {
        services.AddSingleton<IDatabaseConnectionFactory, SqlConnectionFactory>();
        services.AddSingleton<IDatabaseMetadataReader, SqlServerMetadataReader>();
        services.AddSingleton<ISqlScriptGenerator, SqlServerScriptGenerator>();
        services.AddSingleton<ISynchronizationService, SqlSynchronizationService>();
        if (OperatingSystem.IsWindows())
        {
            services.AddSingleton<ISecretProtector, DpapiSecretProtector>();
            services.AddSingleton<IConnectionProfileStore>(sp => new JsonConnectionProfileStore(sp.GetRequiredService<ISecretProtector>()));
        }
        return services;
    }
}
