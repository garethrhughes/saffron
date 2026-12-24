using Microsoft.Extensions.Logging;
using Saffron.Core.Connections;

namespace Saffron.Core.Tests.Connections;

/// <summary>What the page's side of the engine logged.</summary>
internal sealed class LogLines : ILogger<ConnectionSettingsService>
{
    public List<string> All { get; } = [];

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => All.Add($"{eventId.Id} {formatter(state, exception)}{exception}");
}
