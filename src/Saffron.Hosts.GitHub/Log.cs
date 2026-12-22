using Microsoft.Extensions.Logging;

namespace Saffron.Hosts.GitHub;

/// <summary>
/// The GitHub host's log lines, event ids 8000 to 8019 (feature 0036, AC-15; ADR 0076, point 15). Codes, the host, a pull request's
/// number, counts and milliseconds only: never an address beyond its host, a repository or branch name, a title, a body, a token, a
/// check name or a response body. The operation is one of the fixed names in <see cref="GitHubClient"/>.
/// </summary>
internal static partial class Log
{
    [LoggerMessage(EventId = 8000, Level = LogLevel.Debug, Message = "GitHub {Operation} answered {Status} in {ElapsedMilliseconds} ms")]
    public static partial void Answered(ILogger logger, string operation, int status, long elapsedMilliseconds);

    [LoggerMessage(EventId = 8007, Level = LogLevel.Information, Message = "GitHub {Operation} refused with {Status} in {ElapsedMilliseconds} ms")]
    public static partial void Refused(ILogger logger, string operation, int status, long elapsedMilliseconds);

    [LoggerMessage(EventId = 8001, Level = LogLevel.Warning, Message = "GitHub {Operation} failed: {Code} after {ElapsedMilliseconds} ms")]
    public static partial void Failed(ILogger logger, string operation, string code, long elapsedMilliseconds);

    [LoggerMessage(EventId = 8002, Level = LogLevel.Information, Message = "GitHub {Operation} retried once after {Reason}")]
    public static partial void Retried(ILogger logger, string operation, string reason);

    [LoggerMessage(EventId = 8003, Level = LogLevel.Debug, Message = "GitHub pull request #{Number} opened (already open: {AlreadyOpen})")]
    public static partial void Opened(ILogger logger, int number, bool alreadyOpen);

    [LoggerMessage(EventId = 8004, Level = LogLevel.Information, Message = "GitHub opening timed out; looked again and found {Found}")]
    public static partial void LookedAgain(ILogger logger, bool found);

    [LoggerMessage(EventId = 8005, Level = LogLevel.Debug, Message = "GitHub checks read: {CheckRuns} check runs in {Pages} pages, {Statuses} statuses, more than read: {MoreThanRead}")]
    public static partial void ChecksRead(ILogger logger, int checkRuns, int pages, int statuses, bool moreThanRead);

    [LoggerMessage(EventId = 8006, Level = LogLevel.Debug, Message = "GitHub pull request #{Number} is {State}")]
    public static partial void PullRequestRead(ILogger logger, int number, Saffron.Core.PullRequests.PullRequestState state);
}
