using Microsoft.Extensions.Logging;

namespace Saffron.Platform.Logging;

/// <summary>
/// What went wrong in a thread's view: a page of older rows, a copy. The UI has no logger; the head writes what it is told (feature 0048, AC-8a). The exception's type name is all there is:
/// its message and its stack may hold what the thread says or what was selected.
/// </summary>
public static partial class ThreadViewLog
{
    [LoggerMessage(EventId = 2106, Level = LogLevel.Warning, Message = "The thread's view failed: {ExceptionType}")]
    public static partial void Failed(ILogger logger, string exceptionType);
}
