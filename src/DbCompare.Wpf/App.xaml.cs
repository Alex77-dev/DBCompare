using System.Windows;
using System.Windows.Threading;
using DbCompare.Application;
using DbCompare.Infrastructure;
using DbCompare.Wpf.Logging;
using DbCompare.Wpf.Services;
using DbCompare.Wpf.ViewModels;
using DbCompare.Wpf.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DbCompare.Wpf;

public partial class App : System.Windows.Application
{
    private ServiceProvider? _services;
    private ILogger<App>? _logger;
    private FileLoggerProvider? _fileLog;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var services = new ServiceCollection();
        services.AddLogging(b => b
            .AddDebug()
            .AddProvider(_fileLog = new FileLoggerProvider())
            .SetMinimumLevel(LogLevel.Information));
        services.AddDbCompareApplication();
        services.AddDbCompareInfrastructure();

        services.AddSingleton<IDialogService, DialogService>();
        services.AddTransient<DetailsViewModel>();
        services.AddTransient<ConnectionDialogViewModel>();
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<MainWindow>();
        _services = services.BuildServiceProvider();

        _logger = _services.GetRequiredService<ILogger<App>>();
        _logger.LogInformation("DB Compare started");
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        _services.GetRequiredService<MainWindow>().Show();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _logger?.LogError(e.Exception, "Unhandled UI exception");
        MessageBox.Show(
            $"Something went wrong: {e.Exception.Message}\n\nThe details are in the log. The Target database was not changed.",
            "DB Compare", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _logger?.LogInformation("DB Compare closed");
        _services?.Dispose();
        _fileLog?.Dispose();
        base.OnExit(e);
    }
}
