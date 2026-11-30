using Microsoft.Extensions.Logging;

namespace Saffron.Core.Diagnostics;

/// <summary>
/// Log messages for the app's own lifecycle. Source-generated (ADR 0014). Nothing here may carry a token, a
/// credential, task text, tool input or output, file contents or an absolute path (AGENTS.md).
/// </summary>
public static partial class AppLog
{
    [LoggerMessage(EventId = 1000, Level = LogLevel.Information, Message = "Saffron {Version} started on {Platform} with theme {Theme}")]
    public static partial void Started(ILogger logger, string version, string platform, string theme);

    [LoggerMessage(EventId = 1001, Level = LogLevel.Information, Message = "Main window created after {ElapsedMilliseconds} ms")]
    public static partial void WindowCreated(ILogger logger, long elapsedMilliseconds);

    [LoggerMessage(EventId = 1002, Level = LogLevel.Information, Message = "Saffron stopping")]
    public static partial void Stopping(ILogger logger);
}
