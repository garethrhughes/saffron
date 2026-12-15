using Microsoft.Extensions.Logging;

namespace Saffron.Core.Tests.Commands;

/// <summary>Every entry logged, with its event id, rendered text and its values as written, for checking what a log keeps.</summary>
internal sealed class RecordingLogger : ILogger
{
    private readonly Lock _gate = new();
    private readonly List<(int Id, string Text, string Values)> _entries = [];

    public IReadOnlyList<(int Id, string Text, string Values)> Entries
    {
        get
        {
            lock (_gate)
            {
                return [.. _entries];
            }
        }
    }

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        string values = state is IEnumerable<KeyValuePair<string, object?>> pairs ? string.Join(";", pairs.Select(pair => pair.Key + "=" + pair.Value)) : string.Empty;
        lock (_gate)
        {
            _entries.Add((eventId.Id, formatter(state, exception), values));
        }
    }
}
