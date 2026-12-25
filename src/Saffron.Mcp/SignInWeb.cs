using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Core.Connections;

namespace Saffron.Mcp;

/// <summary>
/// What a sign-in asks of a server and of its sign-in service (feature 0043, AC-3 to AC-9, AC-15, AC-21). Each request has a <see cref="WebGate"/> of its own, made for
/// that one address, and carries nothing of the connection's; each answer is read to <see cref="SignInDocuments.MostBytes"/> and no further. The log has which
/// step it was and how it ended.
/// </summary>
public sealed partial class SignInWeb : ISignInWeb
{
    private const string Json = "application/json";
    private const string Form = "application/x-www-form-urlencoded";

    private readonly WebPlumbing _plumbing;
    private readonly TimeProvider _time;
    private readonly ILogger<SignInWeb> _logger;

    public SignInWeb(TimeProvider time, ILogger<SignInWeb> logger)
        : this(time, logger, WebPlumbing.OfSystem)
    {
    }

    /// <summary>For tests, whose services have names and certificates of the test's own.</summary>
    internal SignInWeb(TimeProvider time, ILogger<SignInWeb> logger, WebPlumbing plumbing) => (_time, _logger, _plumbing) = (time, logger, plumbing);

    public Task<SignInFound> FindAsync(ConnectionDefinition connection, SignInChallenge? heard, CancellationToken cancellationToken) => ToldAsync("find", async () =>
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (SignInRules.WhyNot(connection) is string not)
        {
            throw new SignInException(not);
        }

        WebAddress server = connection.Web!.Address;
        bool isUsersOwn = connection.Ref.IsUsers;
        (SignInChallenge? now, bool isAsked, bool wasPrivate) = await ProbeAsync(server, new WebReach(isUsersOwn, server.IsThisComputer), cancellationToken).ConfigureAwait(false);
        if (!isAsked && heard is null)
        {
            throw new SignInException(SignInCodes.NotAskedFor);
        }

        if ((now ?? heard) is { IsReadable: false })
        {
            throw new SignInException(SignInCodes.DetailsRefused);
        }

        // From here on: into the private network only where the server itself was found (AC-4).
        WebReach reach = new(isUsersOwn && wasPrivate, server.IsThisComputer);
        (SignInResource said, bool isForMore) = await DetailsAsync(server, now?.ResourceMetadata ?? heard?.ResourceMetadata, reach, cancellationToken).ConfigureAwait(false);
        SignInService service = await ServiceAsync(said, reach, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<string> asked = heard is { WantsMore: true, Scopes.Count: > 0 } ? heard.Scopes : now is { Scopes.Count: > 0 } ? now.Scopes : heard is { Scopes.Count: > 0 } ? heard.Scopes : said.Scopes;
        return new SignInFound(server, isUsersOwn, said.Resource, service, asked) { IsForMore = isForMore, WasPrivate = wasPrivate };
    });

    public ISignInPort Listen() => new SignInPort(_time);

    public Task<SignInClient> RegisterAsync(SignInFound found, string returnAddress, CancellationToken cancellationToken) => ToldAsync("register", async () =>
    {
        ArgumentNullException.ThrowIfNull(found);
        if (found.Service.Registration is not WebAddress registration)
        {
            throw new SignInException(SignInCodes.WantsClientId);
        }

        Answer answer = await AskAsync(registration, ReachOf(found), HttpMethod.Post, new OnceContent(RegistrationOf(returnAddress)), null, cancellationToken).ConfigureAwait(false);
        return answer.Status is HttpStatusCode.Created or HttpStatusCode.OK && answer.Json is ReadOnlyMemory<byte> text && SignInDocuments.ReadClient(text, returnAddress) is SignInClient client
            ? client : throw new SignInException(SignInCodes.NotRegistered);
    });

    public Task<SignInTokens> ExchangeAsync(SignInFound found, SignInClient client, SecretText code, SecretText verifier, string returnAddress, CancellationToken cancellationToken) => ToldAsync("exchange", () =>
    {
        ArgumentNullException.ThrowIfNull(found);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(verifier);
        return TokensAsync(
            found.Service.Token, ReachOf(found), client,
            [("grant_type", "authorization_code"), ("code", code.Reveal()), ("redirect_uri", returnAddress), ("code_verifier", verifier.Reveal()), ("resource", found.Resource)], cancellationToken);
    });

    public Task<SignInTokens> RenewAsync(SignInEntry entry, bool isUsersOwn, CancellationToken cancellationToken) => ToldAsync("renew", () =>
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.Refresh is not SecretText refresh ? throw new SignInException(SignInCodes.NotGiven)
            : TokensAsync(entry.TokenAddress, ReachOf(entry, isUsersOwn), entry.Client, [("grant_type", "refresh_token"), ("refresh_token", refresh.Reveal()), ("resource", entry.Resource)], cancellationToken);
    });

    public async Task<bool> RevokeAsync(SignInEntry entry, bool isUsersOwn, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.RevocationAddress is not WebAddress at)
        {
            return false;
        }

        // The refresh token first: with it goes the way to get another access (RFC 7009, 2.1).
        bool isDone = true;
        foreach ((SecretText? token, string kind) in new[] { (entry.Refresh, "refresh_token"), (entry.Access, "access_token") })
        {
            isDone &= token is null || await WithdrawnAsync(at, entry, isUsersOwn, token, kind, cancellationToken).ConfigureAwait(false);
        }

        return isDone;
    }

    private async Task<bool> WithdrawnAsync(WebAddress at, SignInEntry entry, bool isUsersOwn, SecretText token, string kind, CancellationToken cancellationToken)
    {
        try
        {
            return await ToldAsync("revoke", async () =>
            {
                Answer answer = await SendFormAsync(at, ReachOf(entry, isUsersOwn), entry.Client, [("token", token.Reveal()), ("token_type_hint", kind)], cancellationToken).ConfigureAwait(false);
                return answer.Status == HttpStatusCode.OK ? true : throw new SignInException(SignInCodes.ServiceError);
            }).ConfigureAwait(false);
        }
        catch (SignInException)
        {
            return false;
        }
    }

    private static WebReach ReachOf(SignInFound found) => new(found.IsUsersOwn && found.WasPrivate, found.Server.IsThisComputer);

    private static WebReach ReachOf(SignInEntry entry, bool isUsersOwn) => new(isUsersOwn && entry.WasPrivate, SignInRules.ReadAddress(entry.Address)?.IsThisComputer == true);

    /// <summary>
    /// Asks the server as a connection would, with no key and no token, for what it says of a sign-in now. Whatever else it answers isn't looked at, and nothing is
    /// taken from it.
    /// </summary>
    /// <returns>What it asks for, if it says; whether it refused at all; and whether it was at an address of a private network.</returns>
    private async Task<(SignInChallenge? Challenge, bool IsAsked, bool WasPrivate)> ProbeAsync(WebAddress server, WebReach reach, CancellationToken cancellationToken)
    {
        Answer answer = await AskAsync(
            server, reach, HttpMethod.Post,
            new OnceContent("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"Saffron","version":"unstated"}}}"""u8.ToArray()),
            null, cancellationToken, isHeadOnly: true).ConfigureAwait(false);
        return answer.Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden && SignInChallenge.Read(answer.Challenges) is SignInChallenge challenge
            ? (challenge, true, answer.WentPrivate) : (null, answer.Status == HttpStatusCode.Unauthorized, answer.WentPrivate);
    }

    /// <summary>Whose details count, and where they may be read (AC-5).</summary>
    private async Task<(SignInResource Said, bool IsForMore)> DetailsAsync(WebAddress server, string? named, WebReach reach, CancellationToken cancellationToken)
    {
        if (named is not null)
        {
            return SignInRules.ReadAddress(named) is WebAddress address && SignInRules.IsOnSameSite(address, server)
                ? await JudgedAsync(address, server, reach, cancellationToken).ConfigureAwait(false)
                : throw new SignInException(SignInCodes.DetailsRefused);
        }

        SignInException? last = null;
        foreach (WebAddress place in SignInRules.ResourceDocuments(server))
        {
            try
            {
                return await JudgedAsync(place, server, reach, cancellationToken).ConfigureAwait(false);
            }
            catch (SignInException refused) when (refused.Code is SignInCodes.NoDetails or SignInCodes.DetailsRefused)
            {
                last = last?.Code == SignInCodes.DetailsRefused ? last : refused;
            }
        }

        throw last ?? new SignInException(SignInCodes.NoDetails);
    }

    private async Task<(SignInResource Said, bool IsForMore)> JudgedAsync(WebAddress place, WebAddress server, WebReach reach, CancellationToken cancellationToken)
    {
        SignInResource said = await ResourceAsync(place, reach, cancellationToken).ConfigureAwait(false);
        SignInResourceVerdict verdict = SignInRules.Judge(said.Resource, place, server, out WebAddress? accepted);
        if (verdict == SignInResourceVerdict.ParentReadElsewhere)
        {
            // Anyone with a part of the site could have said so there. What holds for all of it is read once where only the site itself can put it.
            place = SignInRules.ResourceDocumentOf(accepted!);
            said = await ResourceAsync(place, reach, cancellationToken).ConfigureAwait(false);
            verdict = SignInRules.Judge(said.Resource, place, server, out _);
        }

        return verdict is SignInResourceVerdict.Same or SignInResourceVerdict.Parent ? (said, verdict == SignInResourceVerdict.Parent) : throw new SignInException(SignInCodes.DetailsRefused);
    }

    private async Task<SignInResource> ResourceAsync(WebAddress place, WebReach reach, CancellationToken cancellationToken)
    {
        Answer answer = await AskAsync(place, reach, HttpMethod.Get, null, null, cancellationToken).ConfigureAwait(false);
        return answer.Status != HttpStatusCode.OK ? throw new SignInException(SignInCodes.NoDetails)
            : answer.Json is ReadOnlyMemory<byte> text && SignInDocuments.ReadResource(text) is SignInResource said ? said : throw new SignInException(SignInCodes.DetailsRefused);
    }

    /// <summary>The first service's details, at the protocol's addresses in its order (AC-6).</summary>
    private async Task<SignInService> ServiceAsync(SignInResource resource, WebReach reach, CancellationToken cancellationToken)
    {
        WebAddress issuer = SignInRules.ReadIssuer(resource.Issuer) ?? throw new SignInException(SignInCodes.ServiceRefused);
        string? problem = null;
        foreach (WebAddress place in SignInRules.ServiceDocuments(issuer))
        {
            Answer answer = await AskAsync(place, reach, HttpMethod.Get, null, null, cancellationToken).ConfigureAwait(false);
            if (answer.Status != HttpStatusCode.OK)
            {
                continue;
            }

            (SignInService? service, string? refused) = answer.Json is ReadOnlyMemory<byte> text ? SignInDocuments.ReadService(text, resource.Issuer, resource.Resource) : (null, SignInCodes.ServiceRefused);
            if (service is not null)
            {
                return service;
            }

            problem ??= refused;
        }

        throw new SignInException(problem ?? SignInCodes.NoService);
    }

    private static byte[] RegistrationOf(string returnAddress)
    {
        using MemoryStream text = new();
        using (Utf8JsonWriter json = new(text))
        {
            json.WriteStartObject();
            json.WriteString("client_name", "Saffron");
            json.WriteString("application_type", "native");
            json.WriteStartArray("redirect_uris");
            json.WriteStringValue(returnAddress);
            json.WriteEndArray();
            json.WriteStartArray("grant_types");
            json.WriteStringValue("authorization_code");
            json.WriteStringValue("refresh_token");
            json.WriteEndArray();
            json.WriteStartArray("response_types");
            json.WriteStringValue("code");
            json.WriteEndArray();
            json.WriteString("token_endpoint_auth_method", SignInDocuments.NoSecret);
            json.WriteEndObject();
        }

        return text.ToArray();
    }

    private async Task<SignInTokens> TokensAsync(WebAddress at, WebReach reach, SignInClient client, IReadOnlyList<(string Name, string Value)> form, CancellationToken cancellationToken)
    {
        Answer answer = await SendFormAsync(at, reach, client, form, cancellationToken).ConfigureAwait(false);
        if (answer.Status == HttpStatusCode.OK)
        {
            return answer.Json is ReadOnlyMemory<byte> text && SignInDocuments.ReadTokens(text) is SignInTokens tokens ? tokens : throw new SignInException(SignInCodes.NotUsable);
        }

        // Only the protocol's own refusal says that the access is over. Anything else may be a fault, or something on the way.
        bool isRefused = answer.Status is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized && answer.Json is ReadOnlyMemory<byte> error && SignInDocuments.IsRefusal(error);
        throw new SignInException(SignInCodes.NotGiven, isLasting: isRefused);
    }

    /// <summary>Asks as the app the service knows Saffron as (AC-9; RFC 6749, 2.3.1).</summary>
    private Task<Answer> SendFormAsync(WebAddress at, WebReach reach, SignInClient client, IReadOnlyList<(string Name, string Value)> form, CancellationToken cancellationToken)
    {
        bool isInHead = client is { Way: SignInDocuments.InHead, Secret: not null };
        List<(string Name, string Value)> all = [.. form];
        if (!isInHead)
        {
            all.Add(("client_id", client.Id));
        }

        if (client is { Way: SignInDocuments.InBody, Secret: SecretText secret })
        {
            all.Add(("client_secret", secret.Reveal()));
        }

        byte[] body = Encoding.ASCII.GetBytes(string.Join('&', all.Select(each => Encoded(each.Name) + "=" + Encoded(each.Value))));
        SecretText? basic = isInHead ? new SecretText("Basic " + Convert.ToBase64String(Encoding.ASCII.GetBytes(Encoded(client.Id) + ":" + Encoded(client.Secret!.Reveal())))) : null;
        return AskAsync(at, reach, HttpMethod.Post, new OnceContent(body, Form), basic, cancellationToken);

        static string Encoded(string text) => WebUtility.UrlEncode(text);
    }

    /// <summary>What was answered. Its text is a server's: never logged.</summary>
    /// <param name="Json">The body, when it is JSON and no longer than a document may be; else null.</param>
    private sealed record Answer(HttpStatusCode Status, ReadOnlyMemory<byte>? Json, IReadOnlyList<string> Challenges, bool WentPrivate)
    {
        public override string ToString() => nameof(Answer);
    }

    /// <param name="who">For the service's own header: who Saffron is to it.</param>
    /// <param name="isHeadOnly">The body isn't read: a server may never end it.</param>
    private async Task<Answer> AskAsync(
        WebAddress address, WebReach reach, HttpMethod method, HttpContent? content, SecretText? who, CancellationToken cancellationToken, bool isHeadOnly = false)
    {
        if (!address.IsEncrypted)
        {
            throw new SignInException(SignInCodes.NotEncrypted);
        }

        using CancellationTokenSource limit = new(ConnectionLimits.SignInAnswer, _time);
        using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, cancellationToken);
        try
        {
            using WebGate gate = new(address, reach, new Dictionary<string, SecretText>(), _plumbing, _time) { Lets = [method] };
            using HttpMessageInvoker way = new(gate);
            using HttpRequestMessage request = new(method, gate.Address) { Content = content };
            request.Headers.TryAddWithoutValidation("User-Agent", "Saffron");
            request.Headers.TryAddWithoutValidation("Accept", isHeadOnly ? Json + ", text/event-stream" : Json);
            if (who is not null)
            {
                request.Headers.TryAddWithoutValidation("Authorization", who.Reveal());
            }

            using HttpResponseMessage response = await way.SendAsync(request, either.Token).ConfigureAwait(false);
            ReadOnlyMemory<byte>? body = isHeadOnly || !IsPlainJson(response) ? null : await BodyAsync(response, either.Token).ConfigureAwait(false);
            return new Answer(response.StatusCode, body, response.Headers.TryGetValues("WWW-Authenticate", out IEnumerable<string>? challenges) ? [.. challenges] : [], gate.WentPrivate);
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (Exception failure)
        {
            // What was wrong can have the address in it, so only the code goes on.
            throw new SignInException(WebTransport.WhyNot(failure, wasBegun: false) switch
            {
                ConnectionCodes.PlaceRefused => SignInCodes.PlaceRefused,
                ConnectionCodes.NotTrusted => SignInCodes.NotTrusted,
                _ => SignInCodes.NotReached,
            }, isLasting: false);
        }
    }

    private static bool IsPlainJson(HttpResponseMessage response) =>
        string.Equals(response.Content.Headers.ContentType?.MediaType, Json, StringComparison.OrdinalIgnoreCase)
        && response.Content.Headers.ContentEncoding.All(how => string.Equals(how, "identity", StringComparison.OrdinalIgnoreCase));

    /// <summary>Null when there is more than a document may have.</summary>
    private static async Task<ReadOnlyMemory<byte>?> BodyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        Stream body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        byte[] text = new byte[SignInDocuments.MostBytes + 1];
        int length = await body.ReadAtLeastAsync(text, text.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        return length > SignInDocuments.MostBytes ? null : text.AsMemory(0, length);
    }

    private async Task<T> ToldAsync<T>(string step, Func<Task<T>> work)
    {
        try
        {
            T done = await work().ConfigureAwait(false);
            Done(_logger, step);
            return done;
        }
        catch (SignInException refused)
        {
            Refused(_logger, step, refused.Code, refused.IsLasting);
            throw;
        }
    }

    [LoggerMessage(EventId = 9015, Level = LogLevel.Information, Message = "Sign-in, {Step}: done")]
    private static partial void Done(ILogger logger, string step);

    [LoggerMessage(EventId = 9016, Level = LogLevel.Information, Message = "Sign-in, {Step}: {Code} (lasting: {IsLasting})")]
    private static partial void Refused(ILogger logger, string step, string code, bool isLasting);
}
