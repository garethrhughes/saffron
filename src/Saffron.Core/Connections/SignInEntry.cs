using System.Text.Json;
using System.Text.Json.Serialization;
using Saffron.Contracts.Common;

namespace Saffron.Core.Connections;

/// <summary>
/// All that is kept of one connection's sign-in, as the one text its keychain item has (feature 0043, AC-16). Renewal and withdrawal go by this alone.
/// </summary>
/// <param name="Address">The connection's address it was given for, and the only one it is sent to.</param>
/// <param name="Resource">What it was asked for as, the same each time.</param>
public sealed record SignInEntry(string Address, string Issuer, string Resource, SignInClient Client, WebAddress TokenAddress, SecretText Access)
{
    public WebAddress? RevocationAddress { get; init; }

    public SecretText? Refresh { get; init; }

    /// <summary>From when on it is renewed before it is used; null when the service didn't say.</summary>
    public DateTimeOffset? Until { get; init; }

    public IReadOnlyList<string> Scopes { get; init; } = [];

    /// <summary>The server was at an address of a private network when the user signed in (AC-4).</summary>
    public bool WasPrivate { get; init; }

    public DateTimeOffset Since { get; init; }

    /// <summary>How long before its end an access is renewed, at most: so that it doesn't run out on its way.</summary>
    private static readonly TimeSpan Early = TimeSpan.FromSeconds(30);

    /// <summary>The same sign-in with what the service gave now. One that gives no new refresh token leaves the old one good (RFC 6749, 6).</summary>
    public SignInEntry With(SignInTokens tokens, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        return this with { Access = tokens.Access, Refresh = tokens.Refresh ?? Refresh, Until = UntilOf(tokens, now), Scopes = tokens.Scopes ?? Scopes };
    }

    internal static DateTimeOffset? UntilOf(SignInTokens tokens, DateTimeOffset now) =>
        tokens.Lifetime is TimeSpan lifetime ? now + lifetime - TimeSpan.FromTicks(Math.Min(Early.Ticks, lifetime.Ticks / 10)) : null;

    internal SecretText ToText() => new(JsonSerializer.Serialize(
        new Row(
            Address, Issuer, Resource, Client.Id, Client.Secret?.Reveal(), Client.Way, Client.IsOwn, TokenAddress.Text, RevocationAddress?.Text, Access.Reveal(), Refresh?.Reveal(), Until, [.. Scopes], WasPrivate, Since),
        SignInEntryJson.Default.Row));

    /// <summary>Null for a text that isn't one: then there is no access.</summary>
    internal static SignInEntry? Read(SecretText text)
    {
        try
        {
            Row? row = JsonSerializer.Deserialize(text.Reveal(), SignInEntryJson.Default.Row);
            if (row is not { Address: string address, Issuer: string issuer, Resource: string resource, ClientId: string client, ClientWay: string way, AccessToken: string access, Scopes: string[] scopes }
                || !SignInDocuments.Ways.Contains(way, StringComparer.Ordinal) || SignInRules.ReadAddress(row.TokenAddress) is not WebAddress token)
            {
                return null;
            }

            return new SignInEntry(address, issuer, resource, new SignInClient(client, Secret(row.ClientSecret), way) { IsOwn = row.ClientIsOwn }, token, new SecretText(access))
            {
                RevocationAddress = SignInRules.ReadAddress(row.RevocationAddress),
                Refresh = Secret(row.RefreshToken),
                Until = row.Until,
                Scopes = scopes,
                WasPrivate = row.WasPrivate,
                Since = row.Since,
            };
        }
        catch (JsonException)
        {
            return null;
        }

        static SecretText? Secret(string? value) => value is null ? null : new SecretText(value);
    }

    public override string ToString() => nameof(SignInEntry);

    internal sealed record Row(
        string? Address, string? Issuer, string? Resource, string? ClientId, string? ClientSecret, string? ClientWay, bool ClientIsOwn, string? TokenAddress, string? RevocationAddress, string? AccessToken,
        string? RefreshToken, DateTimeOffset? Until, string[]? Scopes, bool WasPrivate, DateTimeOffset Since)
    {
        public override string ToString() => nameof(Row);
    }
}

[JsonSerializable(typeof(SignInEntry.Row))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
internal sealed partial class SignInEntryJson : JsonSerializerContext;
