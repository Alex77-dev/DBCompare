using System.IO;
using System.Collections.Concurrent;
using System.Text;
using Microsoft.Extensions.Logging;

namespace DbCompare.Wpf.Logging;

/// <summary>
/// Writes one log file per day to %LOCALAPPDATA%\DbCompare\logs. Messages come from the application's structured
/// log calls, which describe connections with <c>ConnectionSettings.Describe()</c> and never include passwords.
/// </summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly BlockingCollection<string> _queue = new(boundedCapacity: 10_000);
    private readonly Thread _writer;
    private readonly string _directory;

    public FileLoggerProvider(string? directory = null)
    {
        _directory = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DbCompare", "logs");
        _writer = new Thread(WriteLoop) { IsBackground = true, Name = "DbCompare log writer" };
        _writer.Start();
    }

    public string Directory => _directory;

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    public void Dispose()
    {
        _queue.CompleteAdding();
        _writer.Join(TimeSpan.FromSeconds(2));
    }

    private void Enqueue(string line)
    {
        if (!_queue.IsAddingCompleted)
            _queue.TryAdd(line);
    }

    private void WriteLoop()
    {
        try
        {
            System.IO.Directory.CreateDirectory(_directory);
            foreach (var line in _queue.GetConsumingEnumerable())
            {
                var path = Path.Combine(_directory, $"dbcompare-{DateTime.Now:yyyyMMdd}.log");
                File.AppendAllText(path, line, Encoding.UTF8);
            }
        }
        catch (IOException)
        {
            // Logging must never take the application down.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed class FileLogger(FileLoggerProvider provider, string category) : ILogger
    {
        private readonly string _category = category[(category.LastIndexOf('.') + 1)..];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
                return;
            var line = new StringBuilder()
                .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"))
                .Append(' ').Append(Level(logLevel))
                .Append(' ').Append(_category)
                .Append(": ").Append(formatter(state, exception));
            if (exception is not null)
                line.AppendLine().Append(exception);
            provider.Enqueue(line.AppendLine().ToString());
        }

        private static string Level(LogLevel level) => level switch
        {
            LogLevel.Information => "INFO ",
            LogLevel.Warning => "WARN ",
            LogLevel.Error => "ERROR",
            LogLevel.Critical => "FATAL",
            _ => level.ToString().ToUpperInvariant(),
        };
    }
}
