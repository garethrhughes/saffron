using System.Globalization;
using System.Net;

namespace Saffron.Core.Commands.Registry;

/// <summary>An entry as it is kept (<paramref name="Entry"/>), or why it is refused (<paramref name="Refusal"/>, a sentence); one of the two is null.</summary>
public sealed record RegistryEntryCheck(string? Entry, string? Refusal);

/// <summary>
/// Feature 0025, AC-1 and AC-3 (ADR 0068, points 4 and 6): the host names of the registry list and of a proxy request. An entry
/// is an exact host name, or <c>*.</c> followed by a name, which matches that name's subdomains only, never the name itself.
/// Both are compared lower-cased, after IDNA conversion (UTS 46, STD3 rules), with no trailing dot. An IP literal, a port, a
/// scheme, a path, a bare <c>*</c>, a single label, and this computer's own names are refused when an entry is saved, each with
/// its reason. Pure: nothing is resolved here.
/// </summary>
public static class RegistryHosts
{
    /// <summary>The public npm, NuGet, PyPI and crates.io hosts: the list until the user changes it (AC-1).</summary>
    public static IReadOnlyList<string> Defaults { get; } =
    [
        "registry.npmjs.org", "api.nuget.org", "globalcdn.nuget.org", "pypi.org", "files.pythonhosted.org", "index.crates.io",
        "static.crates.io",
    ];

    /// <summary>The longest host name DNS carries, without its trailing dot.</summary>
    public const int LongestName = 253;

    private const int LongestLabel = 63;
    private const string Star = "*.";

    public const string EmptyRefusal = "Type a host name, such as registry.npmjs.org.";
    public const string AnyHostRefusal = "A bare * would let commands reach any host. Type a host name, or *. and a name, such as *.example.com.";
    public const string SchemeRefusal = "Type the host name only, without https://.";
    public const string PathRefusal = "Type the host name only, without a path.";
    public const string PortRefusal = "Type the host name only, without a port: commands reach registries on port 443 only.";
    public const string AddressRefusal = "An IP address can't be listed. Type the registry's host name.";
    public const string StarRefusal = "A * may only begin an entry, as in *.example.com.";
    public const string SingleLabelRefusal = "Type a full host name with a dot, such as registry.npmjs.org; *. must be followed by one too.";
    public const string OwnNameRefusal = "That name is this computer's own, or reserved, and can't be listed.";
    public const string SharedSuffixRefusal = "*. can't be followed by a name many unrelated sites share, such as co.uk or github.io. List the registry's own host name.";
    public const string NotANameRefusal = "That isn't a host name. Use letters, digits, hyphens and dots, such as registry.npmjs.org.";

    /// <summary>Names that are this computer's own or never resolve publicly: never an entry, so the self-test's host is never listed.</summary>
    private static readonly string[] OwnNames = ["localhost", "invalid"];

    /// <summary>
    /// Names that mean the local network (feature 0046, AC-6.3). The list may hold one (a company's own registry); a site a command names may not. The one place they are.
    /// </summary>
    private static readonly string[] LocalSuffixes = [".local", ".localdomain", ".internal", ".intranet", ".corp", ".lan", ".home", ".home.arpa", ".test"];

    /// <summary>Whether <paramref name="canonical"/> (<see cref="Canonical"/>) is a name of the local network, such as <c>nas.local</c>.</summary>
    public static bool IsLocalName(string canonical)
    {
        ArgumentNullException.ThrowIfNull(canonical);
        return LocalSuffixes.Any(suffix => canonical.EndsWith(suffix, StringComparison.Ordinal) || canonical.AsSpan().SequenceEqual(suffix.AsSpan(1)));
    }

    private static readonly IdnMapping Idn = new() { AllowUnassigned = false, UseStd3AsciiRules = true };

    /// <summary>The entry as it is kept, or why it is refused (AC-1).</summary>
    public static RegistryEntryCheck Check(string entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        string typed = entry.Trim();
        if (typed.Length == 0)
        {
            return Refused(EmptyRefusal);
        }

        if (typed is "*" or Star)
        {
            return Refused(AnyHostRefusal);
        }

        if (typed.Contains("://", StringComparison.Ordinal))
        {
            return Refused(SchemeRefusal);
        }

        if (typed.Contains('/', StringComparison.Ordinal))
        {
            return Refused(PathRefusal);
        }

        if (IsAddress(typed.Trim('[', ']')) || IsAddress(typed.TrimEnd('.')))
        {
            return Refused(AddressRefusal);
        }

        if (typed.Contains(':', StringComparison.Ordinal))
        {
            return Refused(PortRefusal);
        }

        bool wildcard = typed.StartsWith(Star, StringComparison.Ordinal);
        string name = wildcard ? typed[Star.Length..] : typed;
        if (name.Contains('*', StringComparison.Ordinal))
        {
            return Refused(StarRefusal);
        }

        if (Canonical(name) is not string canonical)
        {
            return Refused(AllDigitsLast(name) ? AddressRefusal : NotANameRefusal);
        }

        if (OwnNames.Any(own => canonical == own || canonical.EndsWith("." + own, StringComparison.Ordinal)))
        {
            return Refused(OwnNameRefusal);
        }

        if (!canonical.Contains('.', StringComparison.Ordinal))
        {
            return Refused(SingleLabelRefusal);
        }

        return wildcard && IsSharedSuffix(canonical) ? Refused(SharedSuffixRefusal) : new RegistryEntryCheck(wildcard ? Star + canonical : canonical, null);
    }

    /// <summary>
    /// Infosec L-1: suffixes under which unrelated people's sites live, so a <c>*.</c> entry over one would reach all of them. A
    /// built-in list, not the whole public suffix list: the common second-level forms of a country's domain (<c>co.uk</c>,
    /// <c>com.au</c>, <c>ne.jp</c> and the like) and the shared hosting names below.
    /// </summary>
    private static readonly HashSet<string> SharedHosting = new(StringComparer.Ordinal)
    {
        "github.io", "gitlab.io", "s3.amazonaws.com", "cloudfront.net", "workers.dev", "pages.dev", "vercel.app", "netlify.app",
        "herokuapp.com", "azurewebsites.net", "appspot.com", "web.app", "firebaseapp.com", "blob.core.windows.net",

        // Infosec round 2, R2-3.
        "amazonaws.com", "githubusercontent.com", "googleapis.com", "googleusercontent.com", "azureedge.net", "azurefd.net",
        "fastly.net", "akamaized.net", "r2.dev", "on.aws", "fly.dev", "onrender.com", "ngrok-free.app", "ngrok.io",
        "trycloudflare.com", "readthedocs.io", "blogspot.com",
    };

    /// <summary>The second-level labels countries commonly register under (as in co.uk, com.au, ne.jp).</summary>
    private static readonly HashSet<string> CountrySecondLevels = new(StringComparer.Ordinal)
    {
        "co", "com", "net", "org", "ac", "gov", "edu", "ne", "or", "go", "ltd", "plc", "me", "gob", "mil", "nom", "sch",
    };

    /// <summary>One whose label is common under no other country: <c>id.me</c> is a site of its own.</summary>
    private const string AustralianPersons = "id.au";

    private const int CountryCodeLength = 2;

    /// <summary>Whether unrelated people have names under <paramref name="name"/>, canonical, or it is itself under such a name.</summary>
    internal static bool IsSharedSuffix(string name) => IsSharedHosting(name) || IsCountrySecondLevel(name);

    /// <summary>Whether <paramref name="name"/> itself is one that unrelated people have names under, and not one further down.</summary>
    internal static bool IsSuffixItself(string name) => SharedHosting.Contains(name) || IsCountrySecondLevel(name);

    private static bool IsCountrySecondLevel(string name)
    {
        string[] labels = name.Split('.');
        return name == AustralianPersons || (labels.Length == 2 && labels[1].Length == CountryCodeLength && CountrySecondLevels.Contains(labels[0]));
    }

    /// <summary>Infosec round 2, R2-3: whether <paramref name="name"/> is a shared host's, or any name under one (each user's or region's name there is shared too).</summary>
    internal static bool IsSharedHosting(string name) =>
        SharedHosting.Contains(name) || SharedHosting.Any(parent => name.EndsWith("." + parent, StringComparison.Ordinal));

    /// <summary>
    /// A host name as it is compared (AC-3): one trailing dot dropped, converted by IDNA with STD3 rules, lower-cased; null for
    /// anything that is not a host name, an IP literal in any form included (a last label of digits only, or what parses as an address).
    /// </summary>
    public static string? Canonical(string host)
    {
        ArgumentNullException.ThrowIfNull(host);
        string name = host.EndsWith('.') ? host[..^1] : host;
        if (name.Length == 0 || name.Length > LongestName * 4 || name.Any(character => character <= ' ' || character == '\u007f' || character == '%'))
        {
            return null;
        }

        string ascii;
        try
        {
            ascii = Idn.GetAscii(name).ToLowerInvariant();
        }
        catch (ArgumentException)
        {
            return null;
        }

        if (ascii.Length > LongestName || IsAddress(ascii) || AllDigitsLast(ascii))
        {
            return null;
        }

        foreach (string label in ascii.Split('.'))
        {
            if (label.Length is 0 or > LongestLabel || label[0] == '-' || label[^1] == '-' || !label.All(IsNameCharacter))
            {
                return null;
            }
        }

        return ascii;
    }

    private static bool IsNameCharacter(char character) => character is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-';

    private static bool IsAddress(string text) => text.Length > 0 && IPAddress.TryParse(text, out _);

    /// <summary>A name whose last label is digits only reads as an address to a resolver (<c>1.2.3.4.5</c>, <c>167772161</c>).</summary>
    private static bool AllDigitsLast(string name)
    {
        string last = name.TrimEnd('.').Split('.')[^1];
        return last.Length > 0 && last.All(char.IsAsciiDigit);
    }

    private static RegistryEntryCheck Refused(string reason) => new(null, reason);
}

/// <summary>
/// The registry list as the proxy reads it (AC-3): each entry that passes <see cref="RegistryHosts.Check"/>, once, in order; an
/// entry that does not is left out. <see cref="Allows"/> takes a canonical host (<see cref="RegistryHosts.Canonical"/>).
/// </summary>
public sealed class RegistryList
{
    private readonly HashSet<string> _exact = new(StringComparer.Ordinal);
    private readonly List<string> _suffixes = [];

    public RegistryList(IEnumerable<string> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        List<string> kept = [];
        foreach (string entry in entries)
        {
            if (RegistryHosts.Check(entry).Entry is not string checkedEntry || kept.Contains(checkedEntry, StringComparer.Ordinal))
            {
                continue;
            }

            kept.Add(checkedEntry);
            if (checkedEntry.StartsWith("*.", StringComparison.Ordinal))
            {
                _suffixes.Add(checkedEntry[1..]);
            }
            else
            {
                _exact.Add(checkedEntry);
            }
        }

        Entries = kept;
    }

    public static RegistryList Empty { get; } = new([]);

    /// <summary>The entries kept, in order.</summary>
    public IReadOnlyList<string> Entries { get; }

    /// <summary>Whether <paramref name="host"/>, canonical, is an exact entry or a subdomain of a <c>*.</c> entry.</summary>
    public bool Allows(string host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return RegistryHosts.Canonical(host) is string canonical
            && (_exact.Contains(canonical) || _suffixes.Any(suffix => canonical.EndsWith(suffix, StringComparison.Ordinal)));
    }
}
