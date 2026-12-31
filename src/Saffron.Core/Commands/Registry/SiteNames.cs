using System.Globalization;
using System.Text.Json;

namespace Saffron.Core.Commands.Registry;

/// <summary>Why the sites of a command are refused (feature 0056, AC-15): a closed set. <see cref="SiteRefusal.Message"/> says each in words.</summary>
public enum SiteRefusalReason
{
    /// <summary><c>sites</c> is there and <c>network</c> isn't true.</summary>
    WithoutNetwork,

    /// <summary><c>sites</c> or <c>network</c> is there more than once.</summary>
    RepeatedKey,

    /// <summary>A key that is no text (half a surrogate pair), so it can't be told from <c>sites</c>.</summary>
    UnreadableKey,

    /// <summary><c>sites</c> isn't a list of strings.</summary>
    NotAList,

    /// <summary>More than <see cref="SiteNames.Most"/> names.</summary>
    TooMany,

    /// <summary>A name longer than <see cref="SiteNames.LongestName"/>, as written or in its canonical form.</summary>
    TooLong,

    /// <summary>The names are longer than <see cref="SiteNames.LongestTogether"/> together.</summary>
    TooLongTogether,

    /// <summary>A name with nothing in it.</summary>
    Empty,

    /// <summary>A <c>*</c> anywhere in a name.</summary>
    Star,

    Scheme,
    Path,
    Port,

    /// <summary>An IP address in any form.</summary>
    Address,

    /// <summary>This computer's own name, a reserved one, or one of the local network (<see cref="RegistryHosts.IsLocalName"/>).</summary>
    LocalName,

    /// <summary>A name with no dot.</summary>
    SingleLabel,

    /// <summary>Anything else that isn't a host name, a user part among them.</summary>
    NotAName,
}

/// <summary>A refusal of a command's sites. <paramref name="Message"/> is for the agent, whole; the name it quotes, the agent's own text, can't end its quotes or begin a line.</summary>
public sealed record SiteRefusal(SiteRefusalReason Reason, string Message);

/// <summary>
/// The sites of a command, or why they are refused. <see cref="Sites"/>: canonical ASCII names, sorted, each once; empty when the agent named none on purpose; null when
/// it gave no <c>sites</c> at all, or they are refused.
/// </summary>
public sealed record SiteCheck(IReadOnlyList<string>? Sites, SiteRefusal? Refusal);

/// <summary>
/// Feature 0056, AC-15: the sites an agent names for one command. Each passes <see cref="RegistryHosts.Check"/>, is no pattern and no name of the local network. Pure:
/// nothing is resolved here, nor anywhere before a yes.
/// </summary>
public static class SiteNames
{
    /// <summary>The most names in a list, the same one twice as two.</summary>
    public const int Most = 10;

    /// <summary>The most characters of a name.</summary>
    public const int LongestName = 100;

    /// <summary>The most characters of all the names, in their canonical form.</summary>
    public const int LongestTogether = 400;

    private const string SitesField = "sites";
    private const string NetworkField = "network";

    /// <summary>
    /// The sites of a <c>run</c> call's arguments, which are an object. Null without a refusal: it named none, and that isn't the same as the empty list, which says that the
    /// agent can't know them.
    /// </summary>
    public static SiteCheck Read(JsonElement arguments)
    {
        try
        {
            return ReadKeys(arguments);
        }
        catch (InvalidOperationException)
        {
            // A key holds half a surrogate pair: the values are read apart, below.
            return Refused(SiteRefusalReason.UnreadableKey);
        }
    }

    private static SiteCheck ReadKeys(JsonElement arguments)
    {
        JsonElement? sites = null;
        JsonElement? network = null;
        foreach (JsonProperty property in arguments.EnumerateObject())
        {
            if (property.NameEquals(SitesField))
            {
                if (sites is not null)
                {
                    return Refused(SiteRefusalReason.RepeatedKey);
                }

                sites = property.Value;
            }
            else if (property.NameEquals(NetworkField))
            {
                if (network is not null)
                {
                    return Refused(SiteRefusalReason.RepeatedKey);
                }

                network = property.Value;
            }
        }

        if (sites is not { } given)
        {
            return new SiteCheck(null, null);
        }

        if (network is not { ValueKind: JsonValueKind.True })
        {
            return Refused(SiteRefusalReason.WithoutNetwork);
        }

        if (given.ValueKind != JsonValueKind.Array || given.EnumerateArray().Any(name => name.ValueKind != JsonValueKind.String))
        {
            return Refused(SiteRefusalReason.NotAList);
        }

        // Before any is read: the list can be of any length.
        if (given.GetArrayLength() > Most)
        {
            return Refused(SiteRefusalReason.TooMany, count: given.GetArrayLength());
        }

        try
        {
            return Check([.. given.EnumerateArray().Select(name => name.GetString()!)]);
        }
        catch (InvalidOperationException)
        {
            // Half a surrogate pair: no text at all.
            return Refused(SiteRefusalReason.NotAList);
        }
    }

    /// <summary>As <see cref="Read"/>, of the names alone.</summary>
    public static SiteCheck Check(IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (names.Count > Most)
        {
            return Refused(SiteRefusalReason.TooMany, count: names.Count);
        }

        SortedSet<string> sites = new(StringComparer.Ordinal);
        int together = 0;
        foreach (string name in names)
        {
            (string? site, SiteRefusalReason reason) = Canonical(name);
            if (site is null)
            {
                return Refused(reason, name);
            }

            together += site.Length;
            sites.Add(site);
        }

        return together > LongestTogether ? Refused(SiteRefusalReason.TooLongTogether, count: together) : new SiteCheck([.. sites], null);
    }

    private static (string? Site, SiteRefusalReason Reason) Canonical(string name)
    {
        if (name.Contains('*', StringComparison.Ordinal))
        {
            return (null, SiteRefusalReason.Star);
        }

        RegistryEntryCheck check = RegistryHosts.Check(name);
        if (check.Entry is not string site)
        {
            return (null, check.Refusal switch
            {
                RegistryHosts.EmptyRefusal => SiteRefusalReason.Empty,
                RegistryHosts.SchemeRefusal => SiteRefusalReason.Scheme,
                RegistryHosts.PathRefusal => SiteRefusalReason.Path,
                RegistryHosts.PortRefusal => SiteRefusalReason.Port,
                RegistryHosts.AddressRefusal => SiteRefusalReason.Address,
                RegistryHosts.OwnNameRefusal => SiteRefusalReason.LocalName,
                RegistryHosts.SingleLabelRefusal => SiteRefusalReason.SingleLabel,
                _ => SiteRefusalReason.NotAName,
            });
        }

        return RegistryHosts.IsLocalName(site) ? (null, SiteRefusalReason.LocalName)
            : name.Length > LongestName || site.Length > LongestName ? (null, SiteRefusalReason.TooLong)
            : (site, default);
    }

    private static SiteCheck Refused(SiteRefusalReason reason, string name = "", int count = 0) => new(null, new SiteRefusal(reason, MessageFor(reason, name, count)));

    /// <summary>PLACEHOLDER wording (feature 0056): the agent's sentence for a reason.</summary>
    /// <param name="name">The name at fault, as the agent wrote it; not read for a reason that is the list's.</param>
    /// <param name="count">How many there were, or how long they are, for a reason with a limit.</param>
    internal static string MessageFor(SiteRefusalReason reason, string name, int count) => "Saffron didn't run this command: " + reason switch
    {
        SiteRefusalReason.WithoutNetwork => "it names sites without asking for the network. Set network to true with sites, or leave sites out.",
        SiteRefusalReason.RepeatedKey => "sites or network is in its arguments more than once. Give each once.",
        SiteRefusalReason.UnreadableKey => "the name of one of its arguments can't be read. Give only the arguments this tool has.",
        SiteRefusalReason.NotAList => "sites must be a list of host names, such as [\"nodejs.org\"].",
        SiteRefusalReason.TooMany => string.Create(CultureInfo.InvariantCulture, $"sites holds {count} names, and at most {Most} can be named. Name only those this command needs."),
        SiteRefusalReason.TooLongTogether => string.Create(
            CultureInfo.InvariantCulture, $"the names in sites are {count} characters together, and at most {LongestTogether} are taken. Name only those this command needs."),
        SiteRefusalReason.Empty => "a name in sites is empty. Give a host name, such as nodejs.org.",
        SiteRefusalReason.TooLong => string.Create(CultureInfo.InvariantCulture, $"{Named(name)} is too long. A name can have at most {LongestName} characters."),
        SiteRefusalReason.Star => Named(name) + " holds a *. Name each site in full.",
        SiteRefusalReason.Scheme => Named(name) + " is an address. Give the host name only, without https://.",
        SiteRefusalReason.Path => Named(name) + " has a path. Give the host name only.",
        SiteRefusalReason.Port => Named(name) + " has a port. Give the host name only: sites are reached on port 443.",
        SiteRefusalReason.Address => Named(name) + " is an IP address. Give the site's host name.",
        SiteRefusalReason.LocalName => Named(name) + " is a name of this computer or of a local network. Only public sites can be named.",
        SiteRefusalReason.SingleLabel => Named(name) + " has no dot. Give the full host name, such as nodejs.org.",
        _ => Named(name) + " isn't a host name. Use letters, digits, hyphens and dots, such as nodejs.org.",
    };

    /// <summary>The agent's own text, which it may have read somewhere: quoted so that it can't end the quotes or begin a line, and cut.</summary>
    private static string Named(string name)
    {
        string shown = name;
        if (name.Length > LongestName)
        {
            int cut = char.IsHighSurrogate(name[LongestName - 1]) ? LongestName - 1 : LongestName;
            shown = name[..cut] + "\u2026";
        }

        return SandboxMessages.Quoted(shown) + " in sites";
    }
}
