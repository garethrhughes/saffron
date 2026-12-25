using System.Collections.Frozen;

namespace Saffron.Contracts.Connections;

/// <summary>
/// The rule for the name of a header a web server is sent with every request (feature 0042, AC-3), one for the engine and the page. The value is in the
/// keychain and never in the file. <see cref="IsRefused"/> has the names that say how a message is read, where it goes or whom it is from, which are
/// not a key's to set, and those .NET sends with no request that has them. Names are compared without case.
/// </summary>
public static class ConnectionHeaderNames
{
    public const string Authorization = "Authorization";

    /// <summary>As many as one connection can list.</summary>
    public const int MostOfAConnection = 16;

    /// <summary>The most characters a name can have.</summary>
    public const int MostCharacters = 64;

    /// <summary>What a token of HTTP can hold besides letters and digits (RFC 9110, 5.6.2).</summary>
    private const string TokenMarks = "!#$%&'*+-.^_`|~";

    private static readonly FrozenSet<string> Names = new[]
    {
        "Host", "Connection", "Keep-Alive", "Transfer-Encoding", "TE", "Upgrade", "Trailer", "Expect", "Via", "Range",
        "Cookie", "Set-Cookie", "Origin", "Referer", "User-Agent", "Alt-Svc", "Forwarded", "X-Real-IP",
        "X-HTTP-Method-Override", "X-HTTP-Method", "X-Method-Override", "X-Original-URL", "X-Rewrite-URL",
        "traceparent", "tracestate", "baggage", "Last-Event-ID",

        // .NET takes these for a body's own and leaves them out of a request: the key would not be sent, with nothing to say so.
        "Allow", "Expires", "Last-Modified",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly string[] Prefixes = ["Content-", "Accept", "If-", "Proxy-", "Sec-", "X-Forwarded-", "Mcp-"];

    /// <summary>Whether <paramref name="name"/> has the form of a header's name. It can be refused all the same.</summary>
    public static bool HasForm(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.Length is > 0 and <= MostCharacters && name.All(character => char.IsAsciiLetterOrDigit(character) || TokenMarks.Contains(character, StringComparison.Ordinal));
    }

    public static bool IsRefused(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Names.Contains(name) || Prefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The one form of a name, for what is kept under it and compared.</summary>
    public static string Key(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.ToLowerInvariant();
    }
}
