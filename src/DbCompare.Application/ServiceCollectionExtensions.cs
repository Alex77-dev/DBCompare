using DbCompare.Application.Diff;
using DbCompare.Application.Interfaces;
using DbCompare.Application.Presentation;
using DbCompare.Application.Services;
using DbCompare.Domain.Comparison;
using Microsoft.Extensions.DependencyInjection;

namespace DbCompare.Application;

public static class ServiceCollectionExtensions
{
    /// <summary>Registers the comparison engine and application services. Infrastructure registers the I/O side.</summary>
    public static IServiceCollection AddDbCompareApplication(this IServiceCollection services)
    {
        services.AddSingleton<ITriggerComparer, TriggerComparer>();
        services.AddSingleton<ITableComparer>(sp => new TableComparer(triggers: sp.GetRequiredService<ITriggerComparer>()));
        services.AddSingleton<IViewComparer>(sp => new ViewComparer(sp.GetRequiredService<ITriggerComparer>()));
        services.AddSingleton<IProcedureComparer, ProcedureComparer>();
        services.AddSingleton<IFunctionComparer, FunctionComparer>();

        // Each category comparer is also a module of the schema comparer. New object types add one line here.
        services.AddSingleton<ISchemaObjectComparer>(sp => (ISchemaObjectComparer)sp.GetRequiredService<ITableComparer>());
        services.AddSingleton<ISchemaObjectComparer>(sp => (ISchemaObjectComparer)sp.GetRequiredService<IViewComparer>());
        services.AddSingleton<ISchemaObjectComparer>(sp => (ISchemaObjectComparer)sp.GetRequiredService<IProcedureComparer>());
        services.AddSingleton<ISchemaObjectComparer>(sp => (ISchemaObjectComparer)sp.GetRequiredService<IFunctionComparer>());
        services.AddSingleton<ISchemaObjectComparer>(sp => (ISchemaObjectComparer)sp.GetRequiredService<ITriggerComparer>());
        services.AddSingleton<ISchemaComparer>(sp => new SchemaComparer(sp.GetServices<ISchemaObjectComparer>()));

        services.AddTransient<ISchemaComparisonService, SchemaComparisonService>();
        services.AddSingleton<ITextDiffService, TextDiffService>();
        services.AddSingleton<IObjectDefinitionFormatter, ObjectDefinitionFormatter>();
        return services;
    }
}
