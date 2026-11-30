using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Common;

namespace Saffron.Core.Secrets;

/// <summary>
/// Logs each keychain operation with its outcome and how long it took (feature brief 0001, section 4.6). Never
/// the key's id or the value: the message below has no field that could carry either.
/// </summary>
public sealed partial class LoggingSecretStore(ISecretStore inner, ILogger<LoggingSecretStore> logger) : ISecretStore
{
    private const string Found = "Found";
    private const string NotFound = "NotFound";
    private const string Unavailable = "Unavailable";
    private const string Done = "Done";

    public async Task<SecretPresence> ExistsAsync(SecretKey key, SecretPrompt prompt, CancellationToken cancellationToken)
    {
        long started = Stopwatch.GetTimestamp();
        SecretPresence result = await inner.ExistsAsync(key, prompt, cancellationToken).ConfigureAwait(false);
        (string outcome, SecretStoreProblem problem) = result switch
        {
            SecretPresent => (Found, SecretStoreProblem.None),
            SecretAbsent => (NotFound, SecretStoreProblem.None),
            SecretPresenceUnknown unknown => (Unavailable, unknown.Problem),
            _ => (Unavailable, SecretStoreProblem.Failed),
        };
        long elapsed = ElapsedMilliseconds(started);
        Operation(logger, "exists", outcome, problem, elapsed);
        return result;
    }

    public async Task<SecretReadResult> GetAsync(SecretKey key, SecretPrompt prompt, CancellationToken cancellationToken)
    {
        long started = Stopwatch.GetTimestamp();
        SecretReadResult result = await inner.GetAsync(key, prompt, cancellationToken).ConfigureAwait(false);
        (string outcome, SecretStoreProblem problem) = result switch
        {
            SecretFound => (Found, SecretStoreProblem.None),
            SecretNotFound => (NotFound, SecretStoreProblem.None),
            SecretUnavailable unavailable => (Unavailable, unavailable.Problem),
            _ => (Unavailable, SecretStoreProblem.Failed),
        };
        long elapsed = ElapsedMilliseconds(started);
        Operation(logger, "get", outcome, problem, elapsed);
        return result;
    }

    public async Task<SecretStoreProblem> SetAsync(SecretKey key, SecretText value, string label, SecretPrompt prompt, CancellationToken cancellationToken)
    {
        long started = Stopwatch.GetTimestamp();
        SecretStoreProblem problem = await inner.SetAsync(key, value, label, prompt, cancellationToken).ConfigureAwait(false);
        long elapsed = ElapsedMilliseconds(started);
        Operation(logger, "set", problem == SecretStoreProblem.None ? Done : Unavailable, problem, elapsed);
        return problem;
    }

    public async Task<SecretStoreProblem> DeleteAsync(SecretKey key, SecretPrompt prompt, CancellationToken cancellationToken)
    {
        long started = Stopwatch.GetTimestamp();
        SecretStoreProblem problem = await inner.DeleteAsync(key, prompt, cancellationToken).ConfigureAwait(false);
        long elapsed = ElapsedMilliseconds(started);
        Operation(logger, "delete", problem == SecretStoreProblem.None ? Done : Unavailable, problem, elapsed);
        return problem;
    }

    private static long ElapsedMilliseconds(long started) => (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;

    [LoggerMessage(EventId = 5000, Level = LogLevel.Information, Message = "Secret store {Operation}: {Outcome} ({Problem}) in {ElapsedMilliseconds} ms")]
    private static partial void Operation(ILogger logger, string operation, string outcome, SecretStoreProblem problem, long elapsedMilliseconds);
}
