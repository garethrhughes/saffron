using System.Globalization;
using Saffron.Contracts.Threads;
using Saffron.Core.Providers;

namespace Saffron.Providers.ClaudeCode;

/// <summary>
/// How a <c>result</c> line ends the turn (feature brief 0001, section 4.4). Read from <c>is_error</c> and
/// <c>api_error_status</c>; the CLI's own sentence is never passed on.
/// </summary>
public static class ResultMapping
{
    private const int Unauthorized = 401;
    private const int NotFound = 404;
    private const int TooManyRequests = 429;
    private const string AuthenticationFailed = "authentication_failed";

    /// <param name="cliError">The <c>error</c> field of the line the CLI wrote to describe the failure, if it wrote one.</param>
    /// <param name="limitResetsAt">The reset time of the last rate-limit line that said "rejected".</param>
    public static ProviderEvent Map(ResultLine result, string? cliError, DateTimeOffset? limitResetsAt)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (!result.IsError)
        {
            return new TurnCompleted();
        }

        return result.ApiErrorStatus switch
        {
            Unauthorized => new TurnFailed(RunErrorKind.CredentialRejected, Retryable: false, RetryAfter: null, StatusCode(Unauthorized)),
            TooManyRequests => new TurnFailed(RunErrorKind.UsageLimit, Retryable: true, limitResetsAt, StatusCode(TooManyRequests)),
            NotFound => new TurnFailed(RunErrorKind.ModelUnavailable, Retryable: false, RetryAfter: null, StatusCode(NotFound)),
            int status => new TurnFailed(RunErrorKind.ProviderError, Retryable: true, RetryAfter: null, StatusCode(status)),

            // No request was made: the CLI did not accept the token before it tried. It says so in a sentence
            // (the one string of the CLI's that is matched) and, in 2.1.332, in the error field of the line it
            // wrote itself; either is enough, so a reworded sentence alone does not change the outcome.
            null when StreamLineParser.SaysNotLoggedIn(result.Text) || cliError == AuthenticationFailed =>
                new TurnFailed(RunErrorKind.CredentialRejected, Retryable: false, RetryAfter: null, "not_logged_in"),
            null => new TurnFailed(RunErrorKind.ProviderError, Retryable: true, RetryAfter: null, "error_result"),
        };
    }

    private static string StatusCode(int status) => "api_status_" + status.ToString(CultureInfo.InvariantCulture);
}
