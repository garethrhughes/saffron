using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;

namespace Saffron.Core.Connections;

/// <summary>What a <c>resource</c> in a server's details comes to (feature 0043, AC-5).</summary>
public enum SignInResourceVerdict
{
    /// <summary>It is for something else.</summary>
    Refused,

    /// <summary>It is the connection's address.</summary>
    Same,

    /// <summary>It is a part of the site the address is in, and was read where that part's own details are.</summary>
    Parent,

    /// <summary>The same, but read elsewhere: whoever has a place on the site could have written it. What the part's own place says is what counts.</summary>
    ParentReadElsewhere,
}

/// <summary>
/// The rules of a sign-in that need no network (feature 0043, AC-4 to AC-6, AC-10, AC-15): which addresses are asked, whose details count, and the address the
/// browser is opened with.
/// </summary>
public static class SignInRules
{
    /// <summary>The most characters of the address the browser is opened with.</summary>
    public const int MostPageCharacters = 8192;

    /// <summary>What is registered with a service when the user has a client id of their own there: any port is meant (RFC 8252, 7.3).</summary>
    public const string FixedReturnPath = "/callback";
    public const string ReturnHost = "127.0.0.1";
    public const string OfflineAccess = "offline_access";

    private const string ResourceDocument = "/.well-known/oauth-protected-resource";
    private const string ServiceDocument = "/.well-known/oauth-authorization-server";
    private const string OpenIdDocument = "/.well-known/openid-configuration";

    /// <summary>All that Saffron says in the address the browser is opened with.</summary>
    private static readonly string[] PageParameters = ["response_type", "client_id", "redirect_uri", "scope", "state", "code_challenge", "code_challenge_method", "resource"];

    /// <summary>Why <paramref name="connection"/> can't be signed in to at all (AC-2, AC-4), as one of <see cref="SignInCodes"/>; null when it can.</summary>
    public static string? WhyNot(ConnectionDefinition connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return connection.Web is not ConnectionWeb web ? SignInCodes.NotAskedFor
            : !web.Address.IsEncrypted ? SignInCodes.NotEncrypted
            : web.HeaderKeys.Contains(ConnectionHeaderNames.Key(ConnectionHeaderNames.Authorization), StringComparer.Ordinal) ? SignInCodes.HasKey
            : null;
    }

    /// <summary>
    /// An address of a sign-in in the form it is contacted, or null when it can't be one: https, with no user name, password or fragment, at most 2,048 characters,
    /// and with no part of its path that programs read in different ways.
    /// </summary>
    public static WebAddress? ReadAddress(string? written) =>
        written is not null && WebAddress.TryReadAnyQuery(written, out WebAddress? address) && address.IsEncrypted && !HasOddPath(written) ? address : null;

    /// <summary>The name of a service: an address with no query either (RFC 8414, 2).</summary>
    public static WebAddress? ReadIssuer(string? written) => written is not null && !written.Contains('?', StringComparison.Ordinal) ? ReadAddress(written) : null;

    /// <summary>A slash, a backslash or a dot segment, encoded or not: one reader takes them for the path's own, another for part of a name.</summary>
    internal static bool HasOddPath(string address)
    {
        string path = PathOf(address);
        return path.Contains("%2f", StringComparison.OrdinalIgnoreCase) || path.Contains("%5c", StringComparison.OrdinalIgnoreCase) || path.Contains('\\', StringComparison.Ordinal)
            || path.Split('/').Any(part => part.Replace("%2e", ".", StringComparison.OrdinalIgnoreCase) is "." or "..");
    }

    // --- whose details (AC-5)

    /// <summary>Where the details of <paramref name="server"/> are when it doesn't say (RFC 9728, 3.1): for its own path, then for the whole site.</summary>
    public static IReadOnlyList<WebAddress> ResourceDocuments(WebAddress server)
    {
        ArgumentNullException.ThrowIfNull(server);
        WebAddress own = ResourceDocumentOf(server);
        WebAddress whole = At(server, ResourceDocument);
        return own == whole ? [own] : [own, whole];
    }

    /// <summary>The one place where the details of <paramref name="resource"/> itself are.</summary>
    public static WebAddress ResourceDocumentOf(WebAddress resource)
    {
        ArgumentNullException.ThrowIfNull(resource);
        string rest = RestOf(resource.Text);
        return At(resource, ResourceDocument + (rest is "/" or ['/', '?', ..] ? rest[1..] : rest));
    }

    /// <summary>Whether <paramref name="document"/>, which the server named, is on the server's own scheme, host and port.</summary>
    public static bool IsOnSameSite(WebAddress document, WebAddress server)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(server);
        return string.Equals(document.Origin, server.Origin, StringComparison.Ordinal);
    }

    /// <param name="resource">As the document has it.</param>
    /// <param name="readAt">Where the document was read.</param>
    /// <param name="accepted">The same resource as an address, when it isn't refused.</param>
    public static SignInResourceVerdict Judge(string resource, WebAddress readAt, WebAddress server, out WebAddress? accepted)
    {
        ArgumentNullException.ThrowIfNull(resource);
        ArgumentNullException.ThrowIfNull(readAt);
        ArgumentNullException.ThrowIfNull(server);
        accepted = ReadAddress(resource);
        if (accepted is null || HasOddPath(server.Text) || !IsSameText(resource, accepted.Text))
        {
            accepted = null;
            return SignInResourceVerdict.Refused;
        }

        if (accepted.Text == server.Text)
        {
            return SignInResourceVerdict.Same;
        }

        if (!IsParent(accepted, server))
        {
            accepted = null;
            return SignInResourceVerdict.Refused;
        }

        return ResourceDocumentOf(accepted).Text == readAt.Text ? SignInResourceVerdict.Parent : SignInResourceVerdict.ParentReadElsewhere;
    }

    /// <summary>The very text; with nothing after the host, with or without its slash.</summary>
    internal static bool IsSameText(string written, string address) =>
        string.Equals(written, address, StringComparison.Ordinal) || (PathOf(address) == "/" && address.EndsWith('/') && string.Equals(written + "/", address, StringComparison.Ordinal));

    /// <summary>Whether the path of <paramref name="part"/> holds that of <paramref name="server"/>, by whole segments. One with a query of its own never does: the other's path has none.</summary>
    private static bool IsParent(WebAddress part, WebAddress server)
    {
        string holder = RestOf(part.Text);
        string held = PathOf(server.Text);
        return IsOnSameSite(part, server)
            && (holder == held || held.StartsWith(holder.EndsWith('/') ? holder : holder + "/", StringComparison.Ordinal));
    }

    // --- the service (AC-6)

    /// <summary>Where the details of the service <paramref name="issuer"/> are, in the protocol's order.</summary>
    public static IReadOnlyList<WebAddress> ServiceDocuments(WebAddress issuer)
    {
        ArgumentNullException.ThrowIfNull(issuer);
        string path = PathOf(issuer.Text).TrimEnd('/');
        return path.Length == 0 ? [At(issuer, ServiceDocument), At(issuer, OpenIdDocument)]
            : [At(issuer, ServiceDocument + path), At(issuer, OpenIdDocument + path), At(issuer, path + OpenIdDocument)];
    }

    /// <summary>Whether the address of the service's page has something in its query that Saffron says itself: which of the two counts, nobody could tell.</summary>
    internal static bool SaysWhatSaffronSays(WebAddress page)
    {
        int query = page.Text.IndexOf('?', StringComparison.Ordinal);
        return query >= 0 && page.Text[(query + 1)..].Split('&', ';').Select(each => Decoded(each.Split('=')[0]).Trim())
            .Any(name => PageParameters.Any(said => string.Equals(name, said, StringComparison.OrdinalIgnoreCase) || name.StartsWith(said + "[", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>A form's text as it was meant: a plus is a space.</summary>
    internal static string Decoded(string text) => Uri.UnescapeDataString(text.Replace('+', ' '));

    // --- the browser (AC-10, AC-15)

    /// <summary>
    /// The address the browser is opened with; null when it is too long. It has the <c>state</c> in it, so it is given to the opener and to nothing else.
    /// </summary>
    public static SecretText? PageAddress(WebAddress page, string clientId, SignInSecrets secrets, string returnAddress, string resource, IReadOnlyList<string> scopes)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(secrets);
        ArgumentNullException.ThrowIfNull(scopes);
        List<(string Name, string Value)> said =
        [
            ("response_type", "code"), ("client_id", clientId), ("redirect_uri", returnAddress), ("state", secrets.State.Reveal()),
            ("code_challenge", secrets.Challenge), ("code_challenge_method", "S256"), ("resource", resource),
        ];
        if (scopes.Count > 0)
        {
            said.Add(("scope", string.Join(' ', scopes)));
        }

        string own = page.Text.Contains('?', StringComparison.Ordinal) ? page.Text[^1] is '?' or '&' ? string.Empty : "&" : "?";
        string address = page.Text + own + string.Join('&', said.Select(each => $"{each.Name}={Uri.EscapeDataString(each.Value)}"));
        return address.Length <= MostPageCharacters ? new SecretText(address) : null;
    }

    private static WebAddress At(WebAddress site, string rest)
    {
        string host = site.Text[..(site.Text.Length - RestOf(site.Text).Length)];
        return WebAddress.TryReadAnyQuery(host + rest, out WebAddress? address) ? address : throw new SignInException(SignInCodes.DetailsRefused);
    }

    /// <summary>All after the host and port.</summary>
    private static string RestOf(string address)
    {
        int host = address.IndexOf("://", StringComparison.Ordinal) + 3;
        int end = address.AsSpan(host).IndexOfAny('/', '?');
        return end < 0 ? string.Empty : address[(host + end)..];
    }

    private static string PathOf(string address) => RestOf(address).Split('?')[0];
}

/// <summary>
/// What one sign-in is recognised by, made anew for each (AC-12, AC-15): the <c>state</c> of 256 bits and the path of 128 that the answer must come with, and the
/// verifier that only who began it has (RFC 7636).
/// </summary>
public sealed class SignInSecrets
{
    private const int StateBytes = 32;
    private const int VerifierBytes = 32;
    private const int PathBytes = 16;

    public SecretText State { get; } = Random(StateBytes);

    public SecretText Verifier { get; } = Random(VerifierBytes);

    /// <summary>For a return address that is registered for this sign-in alone.</summary>
    public string Path { get; } = "/" + Random(PathBytes).Reveal();

    /// <summary>The verifier's digest, which the service is told first.</summary>
    [field: AllowNull]
    public string Challenge => field ??= Text(SHA256.HashData(Encoding.ASCII.GetBytes(Verifier.Reveal())));

    private static SecretText Random(int bytes) => new(Text(RandomNumberGenerator.GetBytes(bytes)));

    private static string Text(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
