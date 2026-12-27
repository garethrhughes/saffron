using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Core.Definitions;
using Saffron.Core.Text;

namespace Saffron.Core.Connections;

/// <summary>One form of a row as the engine holds it: what the page is shown of it, and what it would add. Has keys and values: never logged.</summary>
/// <param name="Definition">Under a name of no matter; null when it can't be added.</param>
/// <param name="Values">What the file has for the values it needs, by their names as written; one that is missing isn't there.</param>
/// <param name="Hidden">What each mark hides, as drawn.</param>
/// <param name="Keys">In the order of the marks; those in the command's name or an address have <see cref="FoundKey.Setting"/> null.</param>
internal sealed record ImportCandidate(
    ImportForm Shown, ConnectionDefinition? Definition, IReadOnlyDictionary<string, SecretText> Values, IReadOnlyList<string> Hidden, IReadOnlyList<FoundKey> Keys)
{
    public override string ToString() => nameof(ImportCandidate);
}

internal sealed record ImportCandidates(ImportRow Shown, ImportCandidate AsWritten, ImportCandidate? AsWebServer)
{
    public ImportCandidate? Of(ImportFormKind form) => form switch
    {
        ImportFormKind.AsWritten => AsWritten,
        ImportFormKind.AsWebServer => AsWebServer,
        _ => null,
    };

    public override string ToString() => nameof(ImportCandidates);
}

/// <summary>
/// Makes the list out of the servers of a picked file (feature 0042, AC-26 to AC-31). What one can't be here is a sentence with nothing of the file in it. Pure.
/// </summary>
internal static partial class ImportRows
{
    private const int LongestName = 64;
    private const int LongestId = 32;

    /// <summary>As many names as one list of them has; more are counted. A connection can't have more values.</summary>
    private const int MostNames = ConnectionsFile.MaxEnvironmentNames;

    private const string IdOfNoName = "server";

    /// <summary>For a definition while it is only looked at.</summary>
    private const string AnyId = "a";

    private const string RemotePackage = "mcp-remote";

    /// <summary>A number of an exact version, and a part of what follows its hyphen: neither begins with a 0 that says nothing.</summary>
    private const string Number = "(?:0|[1-9][0-9]*)";

    private const string Part = "(?:" + Number + "|[0-9]*[A-Za-z-][0-9A-Za-z-]*)";

    /// <param name="taken">The names the user's connections have.</param>
    public static IReadOnlyList<ImportCandidates> Of(IYamlReader yaml, IReadOnlyList<ImportedServer> servers, IEnumerable<string> taken, CancellationToken cancellationToken)
    {
        string[] ids = Ids([.. servers.Select(server => server.Name)], taken);
        List<ImportCandidates> rows = [];
        foreach (ImportedServer server in servers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            rows.Add(Row(yaml, server, rows.Count, ids[rows.Count]));
        }

        return rows;
    }

    private static ImportCandidates Row(IYamlReader yaml, ImportedServer server, int row, string id)
    {
        ImportCandidate written = server.HasAddress && !server.HasCommand ? Web(yaml, server) : Program(yaml, server);
        ImportCandidate? web = server.HasCommand && !server.HasAddress && WhyNotKind(server) is null ? Remote(yaml, server) : null;
        bool isWeb = server.HasAddress;
        string[] leftOut = [.. server.Others.Where(name => name switch
        {
            "args" => isWeb && server.Arguments is not { Count: 0 },
            "env" => isWeb && server.Environment is not { Count: 0 },
            "headers" => !isWeb && server.Headers is not { Count: 0 },
            _ => true,
        })];
        ImportRow shown = new(row, NameOf(server.Name), id, written.Shown)
        {
            AsWebServer = web?.Shown,
            LeftOut = [.. leftOut.Take(MostNames).Select(NameOf)],
            MoreLeftOut = Math.Max(0, leftOut.Length - MostNames),
        };
        return new ImportCandidates(shown, written, web);
    }

    // --- a program

    private static ImportCandidate Program(IYamlReader yaml, ImportedServer server)
    {
        string command = server.Command ?? string.Empty;
        IReadOnlyList<string> arguments = server.Arguments is { } all ? [.. all.Take(ConnectionsFile.MaxArguments)] : [];
        FoundKey[] keys = [.. ImportKeys.In(command).Select(key => key with { Setting = null }), .. ImportKeys.InArguments(command, arguments).Select(key => key with { Place = key.Place + 1 })];
        List<string> hidden = [];
        ImportText[] texts = server.HasCommand ? Marked([command, .. arguments], keys, hidden) : [];
        IReadOnlyList<ImportedValue> environment = server.Environment ?? [];
        ConnectionDefinition meant = new(AnyId, command, arguments, new Dictionary<string, ConnectionSwitch>(), [], [.. environment.Select(value => value.Name)]);
        string? refused = WhyNotProgram(server) ?? WhyNotWritten(yaml, meant);
        ImportForm form = new()
        {
            Refused = refused,
            Command = texts,
            Code = refused is null ? CodeOf(command, arguments) : null,
            Values = [.. environment.Take(MostNames).Select(value => new ImportValue(NameOf(value.Name), SourceOf(meant, value.Value)))],
            MoreValues = Math.Max(0, environment.Count - MostNames),
            Keys = refused is null ? [.. keys.Select((key, mark) => KeyOf(key, mark, meant, keys))] : [],
        };
        return new ImportCandidate(form, refused is null ? meant : null, Given(meant, environment), hidden, keys);
    }

    /// <summary>By the rules of the question about a project's file, with no key in what it names.</summary>
    private static ConnectionCode CodeOf(string command, IReadOnlyList<string> arguments)
    {
        ConnectionCode code = CommandCode.Of(command, arguments);
        return code with { Packages = [.. code.Packages.Select(package => ServerText.OnOneLine(WithoutKeys(package)))] };
    }

    private static string? WhyNotProgram(ImportedServer server) =>
        server.IsNoServer ? "It has no settings under it."
        : server.HasCommand && server.HasAddress ? "It has both a command and an address. It is either a program Saffron starts or a web server."
        : !server.HasCommand ? "It has no command and no url."
        : WhyNotKind(server) is string kind ? kind
        : server.Command is null ? "Its command is not one text."
        : server.Arguments is null ? "Its args are not a list of texts."
        : server.Arguments.Count > ConnectionsFile.MaxArguments ? $"It has more than {ConnectionsFile.MaxArguments} arguments."
        : server.Arguments.Prepend(server.Command).Any(ImportKeys.HasPlaceholder) ? NotFilledIn("Its command")
        : server.Environment is null || server.Environment.Any(value => value.IsNoValue) ? "Its env is not a set of names, each with one value."
        : server.Environment.Any(value => !ConnectionValueNames.HasForm(value.Name)) ? "It has a value whose name isn't letters, digits and underscores."
        : server.Environment.Any(value => ConnectionValueNames.IsRefused(value.Name)) ? "It has a value whose name can change how programs load or whom they talk to. Saffron gives a server no value of that name."
        : HasKeyAsName(server.Environment) ? "It has a value " + KeyAsName
        : null;

    /// <summary>What it says it is, against what it has.</summary>
    private static string? WhyNotKind(ImportedServer server) =>
        server.Kind is not string kind ? null
        : ImportFile.Kinds.IsOlder(kind) ? "Saffron doesn't connect over SSE. It can't be added."
        : !ImportFile.Kinds.IsKnown(kind) ? "It asks for a way to be reached that Saffron doesn't know."
        : ImportFile.Kinds.IsWeb(kind) != server.HasAddress ? "It says that it is one kind of server and has the settings of the other."
        : null;

    private static string NotFilledIn(string what) => what + " has a ${…} in it, which another tool fills in. Saffron doesn't.";

    /// <summary>The last word: whether the user's file could have it, by the rules it is read with.</summary>
    private static string? WhyNotWritten(IYamlReader yaml, ConnectionDefinition meant)
    {
        if (meant.Web is null && !ConnectionStates.CanEditCommand(meant))
        {
            return "The command or an argument has a line break or a character that can't be seen.";
        }

        ConnectionsEdit edit = ConnectionsFileEdit.Change(yaml, string.Empty, AnyId, meant);
        return edit.Text is null ? edit.Reason ?? "It can't be written into the connections file." : null;
    }

    private static ImportKey KeyOf(FoundKey key, int mark, ConnectionDefinition meant, IReadOnlyList<FoundKey> all) => new(mark, key.Name is null ? null : NameOf(key.Name))
    {
        CanMove = key.Setting is CommandSetting setting && !setting.IsRefused && !meant.EnvironmentNames.Contains(setting.Name, StringComparer.Ordinal)
            && all.Count(each => each.Setting?.Name == setting.Name) == 1 && ConnectionValues.WhyNot(meant, new SecretText(setting.ValueIn(meant.Arguments))) is null,
        OptionBefore = key.Setting?.OptionBefore is string option ? NameOf(option) : null,
    };

    // --- a web server

    private static ImportCandidate Web(IYamlReader yaml, ImportedServer server)
    {
        string? refused = WhyNotKind(server) ?? (server.Address is null ? "Its url is not one text."
            : ImportKeys.HasPlaceholder(server.Address) ? NotFilledIn("Its address")
            : server.Headers is null || server.Headers.Any(value => value.IsNoValue) ? "Its headers are not a set of names, each with one value."
            : null);
        ImportCandidate web = Web(yaml, server.Address ?? string.Empty, server.Headers ?? [], [], refused);
        return web with { Shown = web.Shown with { IsSse = server.Kind is string kind && ImportFile.Kinds.IsOlder(kind) } };
    }

    private static ImportCandidate Web(IYamlReader yaml, string written, IReadOnlyList<ImportedValue> headers, IReadOnlyList<IReadOnlyList<string>> filledFrom, string? refused)
    {
        bool isAddress = WebAddress.TryRead(written, out WebAddress? address, out WebAddressFault fault);
        ConnectionDefinition? meant = isAddress ? ConnectionDefinition.OfWeb(AnyId, new ConnectionWeb(address!, [.. headers.Select(header => header.Name)]), new Dictionary<string, ConnectionSwitch>(), []) : null;
        refused ??= meant is null ? WebAddress.Sentence(fault) : WhyNotHeaders(address!, headers) ?? WhyNotWritten(yaml, meant);
        string text = refused is null ? address!.Text : written;
        IReadOnlyList<FoundKey> keys = refused is null ? ImportKeys.InAddress(text) : ImportKeys.InRefusedAddress(text);
        List<string> hidden = [];
        ImportForm form = new()
        {
            Refused = refused,
            Address = Marked([text], keys, hidden)[0],
            Host = refused is null ? new ImportHost(address!.Host, address.ReadableHost, address.IsThisComputer, address.IsEncrypted) : null,
            Values = [.. headers.Take(MostNames).Select((header, at) => new ImportValue(NameOf(header.Name), meant is null ? ImportValueSource.Missing : SourceOf(meant, header.Value))
            {
                FilledFrom = [.. (filledFrom.ElementAtOrDefault(at) ?? []).Select(NameOf)],
            })],
            MoreValues = Math.Max(0, headers.Count - MostNames),
            Keys = refused is null ? [.. keys.Select((key, mark) => new ImportKey(mark, null))] : [],
        };
        return new ImportCandidate(form, refused is null ? meant : null, meant is null ? Given(null, []) : Given(meant, headers), hidden, keys);
    }

    private static string? WhyNotHeaders(WebAddress address, IReadOnlyList<ImportedValue> headers) =>
        headers.Any(header => !ConnectionHeaderNames.HasForm(header.Name)) ? "It has a header whose name can't be one."
        : headers.Any(header => ConnectionHeaderNames.IsRefused(header.Name)) ? "It has a header that isn't a key's: one that says how a message is read, where it goes or whom it is from."
        : headers.Select(header => ConnectionHeaderNames.Key(header.Name)).Distinct(StringComparer.Ordinal).Count() < headers.Count ? "It has a header twice. Upper and lower case are the same."
        : headers.Count > 0 && !address.IsEncrypted ? "A header's value " + ConnectionsFile.NoKeyOverHttp
        : HasKeyAsName(headers) ? "It has a header " + KeyAsName
        : null;

    private const string KeyAsName = "whose name looks like a key itself. Names are written into the connections file.";

    private static bool HasKeyAsName(IReadOnlyList<ImportedValue> values) => values.Take(MostNames).Any(value => ImportKeys.In(value.Name).Count > 0);

    /// <summary>
    /// The web server that a command of the one exact shape only reaches (AC-29): <c>npx</c>, perhaps <c>-y</c>, <c>mcp-remote</c>, one address, and headers. Null
    /// for anything else, also a value under <c>env</c> that no header uses.
    /// </summary>
    private static ImportCandidate? Remote(IYamlReader yaml, ImportedServer server)
    {
        if (server is not { Command: "npx", Arguments: { } arguments, Environment: { } environment } || environment.Any(value => value.IsNoValue))
        {
            return null;
        }

        int at = arguments is ["-y", ..] ? 1 : 0;
        if (arguments.Count < at + 2 || !RemoteAsPublished().IsMatch(arguments[at]) || ImportKeys.HasPlaceholder(arguments[at + 1]))
        {
            return null;
        }

        string address = arguments[at + 1];
        List<ImportedValue> headers = [];
        List<IReadOnlyList<string>> filledFrom = [];
        for (int next = at + 2; next < arguments.Count; next += 2)
        {
            if (arguments[next] != "--header" || next + 1 == arguments.Count || arguments[next + 1].IndexOf(':', StringComparison.Ordinal) is var colon && colon < 0)
            {
                return null;
            }

            string header = arguments[next + 1];
            (SecretText? value, IReadOnlyList<string> names) = Filled(header[(colon + 1)..].Trim(' '), environment);
            headers.Add(new ImportedValue(header[..colon], value));
            filledFrom.Add(names);
        }

        ImportCandidate web = Web(yaml, address, headers, filledFrom, refused: null);
        return web.Definition is not null && environment.All(value => filledFrom.Any(names => names.Contains(value.Name))) ? web : null;
    }

    /// <summary>A header's value with each <c>${NAME}</c> filled from the same entry, once: one that is itself such a place stays so, and is missing. Null when one isn't there; and the names, each once.</summary>
    private static (SecretText? Value, IReadOnlyList<string> Names) Filled(string value, IReadOnlyList<ImportedValue> environment)
    {
        List<string> names = [];
        bool isWhole = true;
        string filled = InBraces().Replace(value, match =>
        {
            string name = match.Groups["name"].Value;
            names.Add(name);
            if (environment.FirstOrDefault(each => each.Name == name)?.Value?.Reveal() is { Length: > 0 } text)
            {
                return text;
            }

            isWhole = false;
            return string.Empty;
        });
        return (isWhole ? new SecretText(filled) : null, [.. names.Distinct(StringComparer.Ordinal)]);
    }

    /// <summary>
    /// The package by its own name, with nothing, one exact version or one tag after it. What npm reads as a range, a place, a file (by its ending, whatever is
    /// before it) or another package is none.
    /// </summary>
    [GeneratedRegex(
        @"\A" + RemotePackage + @"(?:@(?![\s\S]*\.(?:[tT][gG][zZ]|[tT][aA][rR](?:\.[gG][zZ])?)\z)(?:" + Number + @"\." + Number + @"\." + Number + "(?:-" + Part + @"(?:\." + Part + ")*)?"
        + @"|(?![vV][0-9])(?![xX](?:\.|\z))[A-Za-z][A-Za-z0-9._-]*))?\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex RemoteAsPublished();

    [GeneratedRegex(@"\$\{(?<name>[^{}]*)\}", RegexOptions.CultureInvariant)]
    private static partial Regex InBraces();

    // --- values

    private static ImportValueSource SourceOf(ConnectionDefinition meant, SecretText? value) =>
        value is null || value.Reveal() is not { Length: > 0 } text || ImportKeys.HasPlaceholder(text) ? ImportValueSource.Missing
        : ConnectionValues.WhyNot(meant, value) is null ? ImportValueSource.File : ImportValueSource.Unusable;

    private static Dictionary<string, SecretText> Given(ConnectionDefinition? meant, IReadOnlyList<ImportedValue> values)
    {
        Dictionary<string, SecretText> given = new(StringComparer.Ordinal);
        foreach (ImportedValue value in values)
        {
            if (value.Value is SecretText text && SourceOf(meant!, text) == ImportValueSource.File)
            {
                given[value.Name] = text;
            }
        }

        return given;
    }

    // --- what is drawn

    /// <summary>The texts in pieces, each found key a mark; <paramref name="hidden"/> gets what the marks hide.</summary>
    private static ImportText[] Marked(IReadOnlyList<string> texts, IReadOnlyList<FoundKey> keys, List<string> hidden)
    {
        ImportText[] marked = new ImportText[texts.Count];
        for (int place = 0; place < texts.Count; place++)
        {
            string text = texts[place];
            List<ImportPiece> pieces = [];
            int at = 0;
            foreach (FoundKey key in keys.Where(key => key.Place == place))
            {
                if (key.Start > at)
                {
                    pieces.Add(new ImportPiece(ServerText.OnOneLine(text[at..key.Start])));
                }

                pieces.Add(new ImportPiece(string.Empty, hidden.Count));
                hidden.Add(ServerText.OnOneLine(text[key.Start..key.End]));
                at = key.End;
            }

            if (at < text.Length || pieces.Count == 0)
            {
                pieces.Add(new ImportPiece(ServerText.OnOneLine(text[at..])));
            }

            marked[place] = new ImportText(pieces);
        }

        return marked;
    }

    /// <summary>A name for the page: what looks like a key in it is left out, before it is cut, as half a key looks like none.</summary>
    private static string NameOf(string name) => Cut(WithoutKeys(name));

    private static string WithoutKeys(string text)
    {
        StringBuilder left = new();
        int at = 0;
        foreach (FoundKey key in ImportKeys.In(text))
        {
            left.Append(text, at, key.Start - at).Append('…');
            at = key.End;
        }

        return at == 0 && left.Length == 0 ? text : left.Append(text, at, text.Length - at).ToString();
    }

    private static string Cut(string name) => ServerText.OnOneLine(name.Length <= LongestName ? name : name[..LongestName] + "…");

    // --- ids

    /// <summary>Those that can keep their name do; the others get one made of it, with a number when it is taken. One with what looks like a key in it counts as no name.</summary>
    private static string[] Ids(IReadOnlyList<string> written, IEnumerable<string> taken)
    {
        string[] names = [.. written.Select(name => ImportKeys.In(name).Count == 0 ? name : string.Empty)];
        HashSet<string> used = new(taken, StringComparer.Ordinal);
        string?[] ids = [.. names.Select(name => ConnectionToolNames.IsId(name) && used.Add(name) ? name : null)];
        return [.. names.Select((name, row) => ids[row] ?? Free(IdOf(name), used))];
    }

    private static string IdOf(string name)
    {
        StringBuilder id = new();
        foreach (char character in name.AsSpan(0, Math.Min(name.Length, LongestName * 4)))
        {
            if (char.IsAsciiLetterOrDigit(character))
            {
                id.Append(char.ToLowerInvariant(character));
            }
            else if (id.Length > 0 && id[^1] != '-')
            {
                id.Append('-');
            }
        }

        string made = Fitted(id.ToString(), LongestId);
        return made.Length == 0 ? IdOfNoName : made;
    }

    private static string Fitted(string id, int length) => (id.Length <= length ? id : id[..length]).Trim('-');

    private static string Free(string id, HashSet<string> used)
    {
        string free = id;
        for (int number = 2; !used.Add(free); number++)
        {
            string ending = "-" + number.ToString(CultureInfo.InvariantCulture);
            free = Fitted(id, LongestId - ending.Length) + ending;
        }

        return free;
    }
}
