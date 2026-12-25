using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Saffron.Contracts.Threads;
using Saffron.Core.Text;

namespace Saffron.Core.Connections;

/// <summary>Why a text is no web server's address (feature 0042, AC-2).</summary>
public enum WebAddressFault
{
    None,
    TooLong,
    HiddenCharacter,
    NotWeb,
    HasUserName,
    HasFragment,
    TrailingDot,
    OddNumber,
    NotAnAddress,
    NotEncrypted,
    Unspecified,
    Version4InVersion6,
    KeyInQuery,
}

/// <summary>
/// A web server's address, in the one form that is shown, digested, stored and contacted (feature 0042, AC-2): <see cref="LinkAddress"/>'s canonical one, with
/// what a server's address can't have besides. Looks nothing up. The address is the user's or a repository's text: never logged, and no
/// <see cref="Sentence"/> repeats any of it.
/// </summary>
public sealed record WebAddress
{
    public const int MostLength = LinkAddress.MostLength;

    /// <summary>The one name that is this computer without being looked up.</summary>
    public const string ThisComputer = "localhost";

    private static readonly HashSet<string> KeyWords = new(StringComparer.Ordinal)
    {
        "key", "apikey", "token", "secret", "password", "passwd", "passphrase", "pass", "pwd", "credential", "credentials", "auth", "authorization", "bearer", "jwt",
        "sig", "signature", "session", "sessionid", "sid",
    };

    /// <summary>What no ordinary word holds, so that it counts wherever it is in a name.</summary>
    private static readonly string[] KeyParts = ["apikey", "accesskey", "token", "secret", "password", "credential"];

    /// <summary>A word of its own for a sign-in's one-time code, and an ordinary one beside others.</summary>
    private const string CodeWord = "code";

    private WebAddress(TextLink link)
    {
        // With nothing after the host both forms ask for the same, so there is one.
        Text = link.Address.IndexOf('/', LinkAddress.SchemeLength(link.Address, 0)) < 0 ? link.Address + "/" : link.Address;
        Host = link.Host;
        ReadableHost = link.ReadableHost;
        IsEncrypted = link.IsEncrypted;
        Port = link.Port ?? (link.IsEncrypted ? 443 : 80);
        Number = IPAddress.TryParse(link.Host, out IPAddress? number) ? number : null;
    }

    /// <summary>All of it.</summary>
    public string Text { get; }

    /// <summary>In ASCII and lower case; a version 6 address in its brackets.</summary>
    public string Host { get; }

    /// <summary>The host as it reads, when that isn't <see cref="Host"/>.</summary>
    public string? ReadableHost { get; }

    public int Port { get; }

    public bool IsEncrypted { get; }

    /// <summary>The host when it was typed as a number; null for a name.</summary>
    public IPAddress? Number { get; }

    /// <summary>This computer, told by the text alone: <c>localhost</c>, <c>127.0.0.0/8</c> or <c>::1</c>.</summary>
    public bool IsThisComputer => Host == ThisComputer || (Number is not null && IPAddress.IsLoopback(Number));

    /// <summary>Scheme, host and port, the port always there: what a key belongs to (AC-15).</summary>
    public string Origin => string.Create(CultureInfo.InvariantCulture, $"{(IsEncrypted ? "https" : "http")}://{Host}:{Port}");

    /// <summary>
    /// The address in <paramref name="written"/>, or why there is none. Reading a <see cref="Text"/> gives the same again.
    /// </summary>
    public static bool TryRead(string written, [NotNullWhen(true)] out WebAddress? address, out WebAddressFault fault)
    {
        ArgumentNullException.ThrowIfNull(written);
        fault = FaultOf(written, out address);
        address = fault == WebAddressFault.None ? address : null;
        return address is not null;
    }

    /// <summary>The same for an address a sign-in is told of (feature 0043): its query isn't the user's, so what looks like a key there is no mistake of theirs.</summary>
    internal static bool TryReadAnyQuery(string written, [NotNullWhen(true)] out WebAddress? address)
    {
        address = FaultOf(written, out address) is WebAddressFault.None or WebAddressFault.KeyInQuery ? address : null;
        return address is not null;
    }

    /// <summary>What the user is told, with nothing of the address in it.</summary>
    public static string Sentence(WebAddressFault fault) => fault switch
    {
        WebAddressFault.None => string.Empty,
        WebAddressFault.TooLong => $"The address is empty or longer than {MostLength} characters.",
        WebAddressFault.HiddenCharacter => "The address has a space, a backslash or a character that can't be seen.",
        WebAddressFault.NotWeb => "The address doesn't begin with https://.",
        WebAddressFault.HasUserName => "The address has a user name or a password in it. A secret belongs in a header, where Saffron keeps it in the keychain.",
        WebAddressFault.HasFragment => "The address has a # in it, and what comes after that is never sent to a server.",
        WebAddressFault.TrailingDot => "The address has a dot at the end of its host.",
        WebAddressFault.OddNumber => "The address names its host by a number in a form that programs read in different ways.",
        WebAddressFault.NotEncrypted => "The address begins with http://, which anyone on the way can read. That is only for a server on this computer: localhost, 127.0.0.1 or [::1].",
        WebAddressFault.Unspecified => "The address names no one computer.",
        WebAddressFault.Version4InVersion6 => "The address has an IPv4 address inside an IPv6 one. Write the IPv4 address itself.",
        WebAddressFault.KeyInQuery => "The address has what looks like a key after its question mark. A secret belongs in a header, where Saffron keeps it in the keychain.",
        _ => "This isn't an address of a web server that Saffron can use.",
    };

    /// <summary>
    /// Whether a name in an address's query looks like a key's. Whole words count, not parts of words, so <c>design</c> and <c>author</c> are none. A help and
    /// not a wall: a key under another name, or in the path, isn't seen.
    /// </summary>
    /// <param name="name">As it is written, percent-encoded.</param>
    public static bool IsKeysName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        string[] words = Words(Uri.UnescapeDataString(name.Replace('+', ' ')));
        string whole = string.Concat(words);
        return whole == CodeWord || words.Any(KeyWords.Contains) || KeyParts.Any(part => whole.Contains(part, StringComparison.Ordinal));
    }

    /// <summary>Split at all that is no letter or digit, and where a lower-case letter meets an upper-case one; in lower case.</summary>
    private static string[] Words(string name)
    {
        StringBuilder spaced = new(name.Length);
        char before = '\0';
        foreach (char character in name)
        {
            if (char.IsUpper(character) && char.IsLower(before))
            {
                spaced.Append(' ');
            }

            spaced.Append(char.IsLetterOrDigit(character) ? char.ToLowerInvariant(character) : ' ');
            before = character;
        }

        return spaced.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    private static WebAddressFault FaultOf(string written, out WebAddress? address)
    {
        address = null;
        if (written.Length is 0 or > MostLength)
        {
            return WebAddressFault.TooLong;
        }

        if (written.Contains('\\', StringComparison.Ordinal) || written.Any(char.IsWhiteSpace) || HiddenCharacters.Replace(written) != written)
        {
            return WebAddressFault.HiddenCharacter;
        }

        int scheme = LinkAddress.SchemeLength(written, 0);
        if (scheme == 0)
        {
            return WebAddressFault.NotWeb;
        }

        int end = written.AsSpan(scheme).IndexOfAny('/', '?', '#');
        string authority = end < 0 ? written[scheme..] : written.Substring(scheme, end);
        if (authority.Contains('@', StringComparison.Ordinal))
        {
            return WebAddressFault.HasUserName;
        }

        if (written.Contains('#', StringComparison.Ordinal))
        {
            return WebAddressFault.HasFragment;
        }

        string host = authority.StartsWith('[') ? authority : authority.Split(':')[0];
        if (host.EndsWith('.'))
        {
            return WebAddressFault.TrailingDot;
        }

        if (LinkAddress.Read(written) is not TextLink link)
        {
            return host.Length > 0 && host[(host.LastIndexOf('.') + 1)..] is { Length: > 0 } last && char.IsAsciiDigit(last[0]) ? WebAddressFault.OddNumber : WebAddressFault.NotAnAddress;
        }

        address = new WebAddress(link);
        return address.Number is IPAddress number && WebPlaces.IsUnspecified(number) ? WebAddressFault.Unspecified
            : address.Number is { AddressFamily: AddressFamily.InterNetworkV6 } six && WebPlaces.Version4In(six) is not null ? WebAddressFault.Version4InVersion6
            : !address.IsEncrypted && !address.IsThisComputer ? WebAddressFault.NotEncrypted
            : QueryNames(address.Text).Any(IsKeysName) ? WebAddressFault.KeyInQuery
            : WebAddressFault.None;
    }

    /// <summary>The names in an address's query, as they are written; some servers part them with a semicolon.</summary>
    private static IEnumerable<string> QueryNames(string text)
    {
        int query = text.IndexOf('?', StringComparison.Ordinal);
        return query < 0 ? [] : text[(query + 1)..].Split('&', ';').Select(part => part.Split('=')[0]);
    }

    /// <summary>Nothing of the user's.</summary>
    public override string ToString() => nameof(WebAddress);
}
