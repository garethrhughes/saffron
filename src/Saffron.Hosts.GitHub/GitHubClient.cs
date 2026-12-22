using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Common;
using Saffron.Core.PullRequests;

namespace Saffron.Hosts.GitHub;

/// <summary>
/// The typed client for GitHub's REST API (feature 0036, AC-4; ADR 0076, point 4), made through <c>IHttpClientFactory</c> with the
/// fixed base address, no redirects and the HTTP client's own logging removed (<see cref="GitHubServices"/>). Each call:
/// <list type="bullet">
///   <item>goes to a path built by the caller from checked parts only (<see cref="GitHubNames"/>);</item>
///   <item>carries the token in that request's own <c>Authorization</c> header, never in the client's defaults;</item>
///   <item>has a 5 s limit on the clock Saffron is given, reads at most 1 MiB, and parses through source-generated JSON;</item>
///   <item>never throws for anything the network or GitHub does: each outcome is a fixed code, so no exception can carry a token.</item>
/// </list>
/// A GET is retried once after a 5xx or a connection reset; a POST never is.
/// </summary>
public sealed class GitHubClient(HttpClient http, ILogger<GitHubClient> logger, TimeProvider time)
{
    private const int ReadChunkBytes = 16 * 1024;

    /// <summary>The words GitHub's message uses for a secondary rate limit (its documentation, "Rate limits for the REST API").</summary>
    private const string SecondaryRateLimit = "secondary rate limit";

    private static readonly long MostUnixSeconds = DateTimeOffset.MaxValue.ToUnixTimeSeconds();

    internal Task<Reply<T>> GetAsync<T>(string operation, string path, JsonTypeInfo<T> type, SecretText token, CancellationToken cancellationToken)
        where T : class =>
        SendAsync(operation, () => new HttpRequestMessage(HttpMethod.Get, path), HttpStatusCode.OK, type, token, retry: true, cancellationToken);

    internal Task<Reply<T>> PostAsync<TBody, T>(string operation, string path, TBody body, JsonTypeInfo<TBody> bodyType, JsonTypeInfo<T> type, SecretText token, CancellationToken cancellationToken)
        where T : class =>
        SendAsync(operation, () => new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body, bodyType) }, HttpStatusCode.Created, type, token, retry: false, cancellationToken);

    private async Task<Reply<T>> SendAsync<T>(string operation, Func<HttpRequestMessage> build, HttpStatusCode expected, JsonTypeInfo<T> type, SecretText token, bool retry, CancellationToken cancellationToken)
        where T : class
    {
        long started = time.GetTimestamp();
        Reply<T> reply = await AttemptAsync(operation, build, expected, type, token, cancellationToken);
        if (retry && reply.Retryable)
        {
            Log.Retried(logger, operation, reply.Code!);
            reply = await AttemptAsync(operation, build, expected, type, token, cancellationToken);
        }

        if (reply.Code is not null)
        {
            long elapsed = (long)time.GetElapsedTime(started).TotalMilliseconds;
            Log.Failed(logger, operation, reply.Code, elapsed);
        }

        return reply;
    }

    private async Task<Reply<T>> AttemptAsync<T>(string operation, Func<HttpRequestMessage> build, HttpStatusCode expected, JsonTypeInfo<T> type, SecretText token, CancellationToken cancellationToken)
        where T : class
    {
        long started = time.GetTimestamp();
        using CancellationTokenSource limit = new(GitHubApi.Timeout, time);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        using HttpRequestMessage request = build();
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Reveal());
        try
        {
            using HttpResponseMessage response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, linked.Token);
            long elapsed = (long)time.GetElapsedTime(started).TotalMilliseconds;
            if (response.StatusCode == expected)
            {
                Log.Answered(logger, operation, (int)response.StatusCode, elapsed);
                return await ReadAsync(response, type, linked.Token);
            }

            Log.Refused(logger, operation, (int)response.StatusCode, elapsed);
            return await RefusalAsync<T>(response, linked.Token);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Reply<T>.Failed(PullRequestCodes.Cancelled);
        }
        catch (OperationCanceledException)
        {
            // The 5 s limit, or HttpClient's own Timeout behind it.
            return Reply<T>.Failed(PullRequestCodes.TimedOut);
        }
        catch (HttpRequestException exception)
        {
            return IsConnectionReset(exception) ? Reply<T>.Failed(PullRequestCodes.Unreachable, retryable: true) : Reply<T>.Failed(PullRequestCodes.Unreachable);
        }
        catch (IOException)
        {
            // The connection broke while the body was read: as a reset, a GET may try once more.
            return Reply<T>.Failed(PullRequestCodes.Unreachable, retryable: true);
        }
    }

    private static async Task<Reply<T>> ReadAsync<T>(HttpResponseMessage response, JsonTypeInfo<T> type, CancellationToken cancellationToken)
        where T : class
    {
        byte[]? body = await ReadCappedAsync(response.Content, cancellationToken);
        if (body is null)
        {
            return Reply<T>.Failed(PullRequestCodes.ResponseTooLarge);
        }

        try
        {
            T? value = JsonSerializer.Deserialize(body, type);
            return value is null ? Reply<T>.Failed(PullRequestCodes.UnexpectedResponse) : Reply<T>.Of(value);
        }
        catch (JsonException)
        {
            return Reply<T>.Failed(PullRequestCodes.UnexpectedResponse);
        }
    }

    private async Task<Reply<T>> RefusalAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
        where T : class
    {
        int status = (int)response.StatusCode;
        switch (response.StatusCode)
        {
            case HttpStatusCode.MovedPermanently:
                return Reply<T>.Failed(PullRequestCodes.RepositoryMoved);
            case HttpStatusCode.Unauthorized:
                return Reply<T>.Failed(PullRequestCodes.TokenRefused);
            case HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests:
                (bool limited, DateTimeOffset? retryAt) = RateLimit(response);
                if ((await ErrorTextAsync(response, cancellationToken)).Contains(SecondaryRateLimit, StringComparison.OrdinalIgnoreCase))
                {
                    // Infosec over feature 0036, L-2: a secondary limit can come as a 403 with neither header; it waits a minute at least.
                    DateTimeOffset least = time.GetUtcNow() + GitHubApi.LeastSecondaryWait;
                    return Reply<T>.Failed(PullRequestCodes.RateLimited, retryAt: retryAt is { } named && named > least ? named : least);
                }

                return limited ? Reply<T>.Failed(PullRequestCodes.RateLimited, retryAt: retryAt) : Reply<T>.Failed(PullRequestCodes.NoAccess);
            case HttpStatusCode.NotFound:
                return Reply<T>.Failed(PullRequestCodes.NoAccess);
            case HttpStatusCode.UnprocessableEntity:
                return Reply<T>.Failed(PullRequestCodes.Invalid, errorText: await ErrorTextAsync(response, cancellationToken));
        }

        return status >= 500 && status <= 599
            ? Reply<T>.Failed(PullRequestCodes.Unreachable, retryable: true)
            : Reply<T>.Failed(PullRequestCodes.UnexpectedResponse);
    }

    /// <summary>
    /// Whether the reply is a rate limit, and when it resets: <c>x-ratelimit-remaining: 0</c> with <c>x-ratelimit-reset</c> (seconds since
    /// 1970), or <c>retry-after</c> (seconds or a date). Neither header: not a rate limit (a 429 is still one, with no reset known).
    /// </summary>
    private (bool Limited, DateTimeOffset? RetryAt) RateLimit(HttpResponseMessage response)
    {
        if (response.Headers.TryGetValues(GitHubApi.RateLimitRemaining, out IEnumerable<string>? remaining) && remaining.FirstOrDefault() == "0")
        {
            long seconds = -1;
            bool known = response.Headers.TryGetValues(GitHubApi.RateLimitReset, out IEnumerable<string>? reset)
                && long.TryParse(reset.FirstOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out seconds)
                && seconds <= MostUnixSeconds;
            return (true, known ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null);
        }

        if (response.Headers.RetryAfter is { } retryAfter)
        {
            return (true, retryAfter.Delta is { } delta ? time.GetUtcNow() + delta : retryAfter.Date);
        }

        return (response.StatusCode == HttpStatusCode.TooManyRequests, null);
    }

    /// <summary>The 422's message and each error's message, joined, for the host to tell GitHub's named refusals apart. Never logged.</summary>
    private static async Task<string> ErrorTextAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        byte[]? body = await ReadCappedAsync(response.Content, cancellationToken);
        if (body is null)
        {
            return "";
        }

        try
        {
            ErrorJson? error = JsonSerializer.Deserialize(body, GitHubJsonContext.Default.ErrorJson);
            return error is null ? "" : string.Join("\n", [error.Message ?? "", .. (error.Errors ?? []).Select(item => item.Message ?? "")]);
        }
        catch (JsonException)
        {
            return "";
        }
    }

    /// <summary>The body, or null when it is longer than <see cref="GitHubApi.MostResponseBytes"/>, whether or not its length was given.</summary>
    private static async Task<byte[]?> ReadCappedAsync(HttpContent content, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength > GitHubApi.MostResponseBytes)
        {
            return null;
        }

        await using Stream stream = await content.ReadAsStreamAsync(cancellationToken);
        using MemoryStream read = new();
        byte[] chunk = new byte[ReadChunkBytes];
        while (true)
        {
            int count = await stream.ReadAsync(chunk, cancellationToken);
            if (count == 0)
            {
                return read.ToArray();
            }

            if (read.Length + count > GitHubApi.MostResponseBytes)
            {
                return null;
            }

            read.Write(chunk, 0, count);
        }
    }

    private static bool IsConnectionReset(Exception exception)
    {
        for (Exception? inner = exception; inner is not null; inner = inner.InnerException)
        {
            if (inner is SocketException { SocketErrorCode: SocketError.ConnectionReset })
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>What one call came to: a parsed value, or a fixed code.</summary>
internal sealed record Reply<T>(T? Value, string? Code, DateTimeOffset? RetryAt, bool Retryable, string? ErrorText)
    where T : class
{
    public static Reply<T> Of(T value) => new(value, null, null, false, null);

    public static Reply<T> Failed(string code, bool retryable = false, DateTimeOffset? retryAt = null, string? errorText = null) => new(null, code, retryAt, retryable, errorText);

    /// <summary>This failure as a host result.</summary>
    public HostFailed<TResult> AsFailed<TResult>() => new(Code ?? PullRequestCodes.Failed, RetryAt);

    /// <summary>The value, or a reason; never both.</summary>
    public override string ToString() => Code ?? "ok";
}
