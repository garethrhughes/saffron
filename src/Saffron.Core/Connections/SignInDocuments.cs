using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Saffron.Bridge.Protocol;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;

namespace Saffron.Core.Connections;

/// <summary>What a server's details say of its sign-in (RFC 9728, 2). The text is the server's: never logged.</summary>
/// <param name="Resource">What an access is asked for, as written.</param>
/// <param name="Issuer">The first service it names, as written.</param>
/// <param name="Scopes">All it says there are.</param>
public sealed record SignInResource(string Resource, string Issuer, IReadOnlyList<string> Scopes)
{
    public override string ToString() => nameof(SignInResource);
}

/// <summary>What a service's details say of itself, checked (feature 0043, AC-6). The text is the service's: never logged.</summary>
/// <param name="Issuer">The name it goes by, as written.</param>
/// <param name="Page">The page the user signs in on.</param>
/// <param name="Token">Where a code and a refresh token are given back for an access.</param>
public sealed record SignInService(string Issuer, WebAddress Page, WebAddress Token)
{
    /// <summary>Where an app registers; null when it takes none.</summary>
    public WebAddress? Registration { get; init; }

    /// <summary>Where an access is withdrawn (RFC 7009); null when it can't be.</summary>
    public WebAddress? Revocation { get; init; }

    /// <summary>It says that it names itself in its answers (RFC 9207).</summary>
    public bool NamesItself { get; init; }

    /// <summary>It can give an access that lasts until it is withdrawn.</summary>
    public bool OffersOfflineAccess { get; init; }

    public override string ToString() => nameof(SignInService);
}

/// <summary>Who Saffron is to a service: what it was registered as, or what the user has there.</summary>
/// <param name="Way">How it says so, one of <see cref="SignInDocuments.Ways"/>.</param>
public sealed record SignInClient(string Id, SecretText? Secret, string Way)
{
    /// <summary>It was registered for this sign-in and is nobody else's.</summary>
    public bool IsOwn { get; init; }

    public override string ToString() => nameof(SignInClient);
}

/// <summary>What a service gave.</summary>
/// <param name="Lifetime">How long the access is good; null when it doesn't say.</param>
/// <param name="Scopes">What was granted; null when it is what was asked for.</param>
public sealed record SignInTokens(SecretText Access, SecretText? Refresh, TimeSpan? Lifetime, IReadOnlyList<string>? Scopes)
{
    public override string ToString() => nameof(SignInTokens);
}

/// <summary>
/// Reads what servers and sign-in services answer with (feature 0043, AC-5 to AC-9, AC-15, AC-17). Each is bounded, has no key twice, and is refused as a whole
/// when a part Saffron needs is of the wrong kind.
/// </summary>
public static class SignInDocuments
{
    public const int MostBytes = 64 * 1024;
    public const int MostScopes = 64;
    public const int MostScopeCharacters = 256;
    public const int MostClientIdCharacters = 2048;

    /// <summary>RFC 7591, 2: with no secret, in the request's head, or in its body.</summary>
    public const string NoSecret = "none";
    public const string InHead = "client_secret_basic";
    public const string InBody = "client_secret_post";

    public static IReadOnlyList<string> Ways { get; } = [NoSecret, InHead, InBody];

    private const string Proof = "S256";

    /// <summary>Longer than any access is good for, and no trouble to add to a time.</summary>
    private static readonly TimeSpan MostLifetime = TimeSpan.FromDays(3650);

    public static SignInResource? ReadResource(ReadOnlyMemory<byte> text) =>
        Parse(text) is Said said && said.Text("resource") is { Length: > 0 and <= WebAddress.MostLength } resource
            && said.List("authorization_servers") is [{ Length: > 0 } issuer, ..] && Scopes(said.List("scopes_supported")) is IReadOnlyList<string> scopes && !said.IsWrong
            ? new SignInResource(resource, issuer, scopes) : null;

    /// <param name="issuer">The service that was asked for.</param>
    /// <param name="resource">What the access is for, as written.</param>
    /// <returns>The service, or the code why there is none.</returns>
    public static (SignInService? Service, string? Problem) ReadService(ReadOnlyMemory<byte> text, string issuer, string resource)
    {
        if (Parse(text) is not Said said || !string.Equals(said.Text("issuer"), issuer, StringComparison.Ordinal))
        {
            return (null, SignInCodes.ServiceRefused);
        }

        IReadOnlyList<string>? proofs = said.List("code_challenge_methods_supported");
        IReadOnlyList<string>? resources = said.List("protected_resources");
        IReadOnlyList<string>? scopes = said.List("scopes_supported");
        WebAddress? registration = said.Address("registration_endpoint");
        WebAddress? revocation = said.Address("revocation_endpoint");
        bool namesItself = said.Flag("authorization_response_iss_parameter_supported");
        if (said.Address("authorization_endpoint") is not WebAddress page || said.Address("token_endpoint") is not WebAddress token || said.IsWrong || SignInRules.SaysWhatSaffronSays(page)
            || (said.Has("protected_resources") && resources?.Any(each => IsSameResource(each, resource)) != true))
        {
            return (null, SignInCodes.ServiceRefused);
        }

        return proofs?.Contains(Proof, StringComparer.Ordinal) != true ? (null, SignInCodes.NoProof)
            : (new SignInService(issuer, page, token)
            {
                Registration = registration,
                Revocation = revocation,
                NamesItself = namesItself,
                OffersOfflineAccess = scopes?.Contains(SignInRules.OfflineAccess, StringComparer.Ordinal) == true,
            }, null);
    }

    /// <summary>What a registration came to; null when it can't be used. Its own token and address are not read.</summary>
    public static SignInClient? ReadClient(ReadOnlyMemory<byte> text, string returnAddress)
    {
        if (Parse(text) is not Said said || said.Text("client_id") is not string id || !IsClientId(id)
            || said.List("redirect_uris")?.Contains(returnAddress, StringComparer.Ordinal) != true)
        {
            return null;
        }

        string? secret = said.Text("client_secret") is { Length: > 0 } given ? given : null;
        string way = said.Text("token_endpoint_auth_method") ?? (secret is null ? NoSecret : InHead);
        return said.IsWrong || !Ways.Contains(way, StringComparer.Ordinal) || (way != NoSecret && secret is null) || (secret is not null && !IsVisible(secret))
            ? null : new SignInClient(id, way == NoSecret || secret is null ? null : new SecretText(secret), way) { IsOwn = true };
    }

    public static bool IsClientId(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return id.Length is > 0 and <= MostClientIdCharacters && IsVisible(id);
    }

    /// <summary>What a service gave for a code or a refresh token; null when it can't be used. An identity token isn't looked at: it can hold a name and an email address.</summary>
    public static SignInTokens? ReadTokens(ReadOnlyMemory<byte> text)
    {
        if (Parse(text) is not Said said || said.Text("access_token") is not { Length: > 0 } access || !string.Equals(said.Text("token_type"), "Bearer", StringComparison.OrdinalIgnoreCase)
            || !IsBearer(access))
        {
            return null;
        }

        string? refresh = said.Text("refresh_token") is { Length: > 0 } given ? given : null;
        TimeSpan? lifetime = said.Seconds("expires_in", MostLifetime);
        IReadOnlyList<string>? granted = said.Has("scope") ? ScopesIn(said.Text("scope")) : null;
        return said.IsWrong || (said.Has("scope") && granted is null) || (refresh is not null && !IsVisible(refresh)) ? null
            : new SignInTokens(new SecretText(access), refresh is null ? null : new SecretText(refresh), lifetime, granted);
    }

    /// <summary>Whether a service's refusal says that the access is over: the user has to sign in again. Any other body is a fault.</summary>
    public static bool IsRefusal(ReadOnlyMemory<byte> text) => Parse(text)?.Text("error") is { Length: > 0 };

    /// <summary>What can stand after <c>Bearer</c> (RFC 6750, 2.1), and in a header at all.</summary>
    private static bool IsBearer(string token) =>
        token.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '.' or '_' or '~' or '+' or '/' or '=') && HeaderValue.WhyNot(new SecretText("Bearer " + token)) is null;

    private static bool IsVisible(string text) => text.All(character => character is >= ' ' and <= '~');

    /// <summary>The scopes in a list with spaces between them, none twice; null when one can't be a scope or there are too many.</summary>
    internal static IReadOnlyList<string>? ScopesIn(string? text) => Scopes(text?.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>RFC 6749, 3.3: anything that can be seen but a quotation mark and a backslash.</summary>
    private static string[]? Scopes(IReadOnlyList<string>? all)
    {
        string[] scopes = [.. (all ?? []).Distinct(StringComparer.Ordinal)];
        return scopes.Length <= MostScopes && scopes.All(scope => scope.Length is > 0 and <= MostScopeCharacters && scope.All(character => character is > ' ' and <= '~' and not ('"' or '\\'))) ? scopes : null;
    }

    private static bool IsSameResource(string listed, string resource) =>
        string.Equals(listed, resource, StringComparison.Ordinal) || (SignInRules.ReadAddress(resource) is WebAddress address && SignInRules.IsSameText(listed, address.Text) && SignInRules.IsSameText(resource, address.Text));

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The element is a copy of its own.")]
    private static Said? Parse(ReadOnlyMemory<byte> text)
    {
        if (text.Length > MostBytes)
        {
            return null;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(text, new JsonDocumentOptions { AllowDuplicateProperties = false });
            return document.RootElement.ValueKind == JsonValueKind.Object && JsonText.IsReadable(document.RootElement) ? new Said(document.RootElement.Clone()) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>One document's parts. One that is there and isn't what it should be makes the whole wrong; null is as good as absent.</summary>
    private sealed class Said(JsonElement all)
    {
        public bool IsWrong { get; private set; }

        public bool Has(string name) => all.TryGetProperty(name, out JsonElement value) && value.ValueKind != JsonValueKind.Null;

        public string? Text(string name) => Of(name, JsonValueKind.String)?.GetString();

        public bool Flag(string name)
        {
            JsonElement? value = Has(name) ? all.GetProperty(name) : null;
            IsWrong |= value is { ValueKind: not (JsonValueKind.True or JsonValueKind.False) };
            return value is { ValueKind: JsonValueKind.True };
        }

        public IReadOnlyList<string>? List(string name)
        {
            if (Of(name, JsonValueKind.Array) is not JsonElement list)
            {
                return null;
            }

            if (list.EnumerateArray().Any(each => each.ValueKind != JsonValueKind.String))
            {
                IsWrong = true;
                return null;
            }

            return [.. list.EnumerateArray().Select(each => each.GetString()!)];
        }

        /// <summary>An endpoint (AC-4, AC-6): one that can't be contacted makes the whole wrong, needed or not.</summary>
        public WebAddress? Address(string name)
        {
            if (Text(name) is not string written)
            {
                return null;
            }

            WebAddress? address = SignInRules.ReadAddress(written);
            IsWrong |= address is null;
            return address;
        }

        /// <summary>A number of seconds; some services write it as a text.</summary>
        public TimeSpan? Seconds(string name, TimeSpan most)
        {
            if (!Has(name))
            {
                return null;
            }

            JsonElement value = all.GetProperty(name);
            double seconds = 0;
            if (!(value.ValueKind == JsonValueKind.Number ? value.TryGetDouble(out seconds)
                : value.ValueKind == JsonValueKind.String && double.TryParse(value.GetString(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out seconds))
                || !(seconds >= 0))
            {
                IsWrong = true;
                return null;
            }

            return seconds < most.TotalSeconds ? TimeSpan.FromSeconds(seconds) : most;
        }

        private JsonElement? Of(string name, JsonValueKind kind)
        {
            if (!Has(name))
            {
                return null;
            }

            JsonElement value = all.GetProperty(name);
            IsWrong |= value.ValueKind != kind;
            return value.ValueKind == kind ? value : null;
        }
    }
}
