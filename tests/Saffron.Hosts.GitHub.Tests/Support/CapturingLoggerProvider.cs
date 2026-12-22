using Microsoft.Extensions.Logging;

namespace Saffron.Hosts.GitHub.Tests.Support;

/// <summary>Keeps every log line at every level, with its category and event id, so a test can search what would be logged.</summary>
public sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly List<(string Category, int EventId, string Message, LogLevel Level)> _lines = [];
    private readonly Lock _gate = new();

    public IReadOnlyList<(string Category, int EventId, string Message, LogLevel Level)> Lines
    {
        get
        {
            lock (_gate)
            {
                return [.. _lines];
            }
        }
    }

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void Dispose()
    {
    }

    private sealed class Logger(CapturingLoggerProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            string message = formatter(state, exception) + (exception is null ? "" : " " + exception);
            if (state is IEnumerable<KeyValuePair<string, object?>> values)
            {
                message += " " + string.Join(" ", values.Select(value => $"{value.Key}={value.Value}"));
            }

            lock (owner._gate)
            {
                owner._lines.Add((category, eventId.Id, message, logLevel));
            }
        }
    }
}
