using System.Globalization;
using Saffron.Contracts.Connections;

namespace Saffron.UI.Settings;

public enum QuestionLineKind
{
    /// <summary>A connection's name, over all that is said of it.</summary>
    Name,
    Heading,

    /// <summary>One text of the file, whole, with its place in front: the command, an argument by its number, a value's name.</summary>
    Word,
    Warning,
    Note,

    /// <summary>A word of an imported file with a part of it hidden.</summary>
    Marked,
}

/// <summary>One line of the question about a project's file, as it is drawn.</summary>
/// <param name="Text">For a <see cref="QuestionLineKind.Word"/> the file's own, else Saffron's.</param>
public sealed record QuestionLine(QuestionLineKind Kind, string Text)
{
    /// <summary>What a word is, in Saffron's words or its number.</summary>
    public string Label { get; init; } = string.Empty;

    /// <summary>What became of it since the content accepted before.</summary>
    public string Tag { get; init; } = string.Empty;

    public bool HasTag => Tag.Length > 0;

    /// <summary>The file has nothing there, which is said in Saffron's words.</summary>
    public bool IsEmpty { get; init; }

    /// <summary>What a <see cref="QuestionLineKind.Marked"/> one is made of, in order.</summary>
    public IReadOnlyList<ImportLinePart> Parts { get; init; } = [];

    internal int Length => Text.Length + Parts.Sum(part => part.Length);
}

/// <summary>
/// What the page says of each connection a project's file proposes (feature 0040, AC-19 to AC-21): every text of the file whole and on a line of its own,
/// and every statement about it that holds. In one flat list, so that a file of thousands of lines can be drawn a part at a time.
/// </summary>
internal static class ConnectionQuestionLines
{
    public static IReadOnlyList<QuestionLine> Of(ConnectionQuestion question) => question.IsTooLong ? [] : [.. question.Connections.SelectMany(each => Of(each, question.IsChanged))];

    /// <summary>A command by itself: it, then each argument by its number.</summary>
    public static IReadOnlyList<QuestionLine> OfCommand(string command, IReadOnlyList<string> arguments)
    {
        string[] words = [command, .. arguments];
        return [.. Words(words, words, string.Empty)];
    }

    /// <summary>A line that was typed as one: its first word by what it is.</summary>
    public static IReadOnlyList<QuestionLine> OfLine(string program, IReadOnlyList<string> arguments)
    {
        IReadOnlyList<QuestionLine> words = OfCommand(program, arguments);
        return [words[0] with { Label = ConnectionSentences.LineProgram }, .. words.Skip(1)];
    }

    private static IEnumerable<QuestionLine> Of(ProposedConnection proposed, bool isChanged)
    {
        yield return new QuestionLine(QuestionLineKind.Name, proposed.Id)
        {
            Tag = !isChanged ? string.Empty : proposed.Change switch
            {
                ProposedChange.New => ConnectionSentences.TagNew,
                ProposedChange.Same => ConnectionSentences.TagSame,
                _ => ConnectionSentences.TagChanged,
            },
        };

        if (proposed.Likeness != ConnectionLikeness.None)
        {
            yield return Warning(ConnectionSentences.LikeYours(proposed.Likeness, proposed.LikeId));
        }

        if (proposed.Before is not null)
        {
            yield return Heading(ConnectionSentences.Now);
        }

        string[]? now = proposed.Web is null ? [proposed.Command, .. proposed.Arguments] : null;
        string[]? before = proposed.Before switch
        {
            null => now,
            { Address: not null } => null,
            { } was => [was.Command, .. was.Arguments],
        };
        foreach (QuestionLine line in proposed.Web is { } web ? OfTheServer(proposed, web) : [.. Words(now!, before ?? [], ConnectionSentences.WordNew), .. BecameProgram(proposed), .. OfTheProgram(proposed)])
        {
            yield return line;
        }

        if (proposed.Values.Count > 0)
        {
            yield return Note(proposed.Web is null ? ConnectionSentences.ValuesAsked : ConnectionSentences.KeysAsked);
            foreach (string name in proposed.Values)
            {
                yield return Value(name, proposed.Web is not null, proposed.Before is { } earlier && !(IsSameKind(proposed) && earlier.Values.Contains(name, StringComparer.Ordinal)) ? ConnectionSentences.WordNew : string.Empty);
            }
        }

        if (proposed.HasKeptValues)
        {
            yield return Note(proposed.Web is null ? ConnectionSentences.KeptForAnother : ConnectionSentences.KeptForAnotherAddress);
        }

        if (proposed.Ignored.Count > 0)
        {
            yield return Note(ConnectionSentences.IgnoredText(proposed.Ignored));
        }

        if (proposed.Before is { } old)
        {
            yield return Heading(ConnectionSentences.Before);
            foreach (QuestionLine word in old.Address is { } address ? [Address(address, address == proposed.Web?.Address ? string.Empty : ConnectionSentences.WordGone)] : Words(before!, now ?? [], ConnectionSentences.WordGone))
            {
                yield return word;
            }

            foreach (string name in old.Values)
            {
                yield return Value(name, old.Address is not null, IsSameKind(proposed) && proposed.Values.Contains(name, StringComparer.Ordinal) ? string.Empty : ConnectionSentences.WordGone);
            }
        }
    }

    private static bool IsSameKind(ProposedConnection proposed) => proposed.Before is null || proposed.Before.Address is null == proposed.Web is null;

    private static QuestionLine Address(string address, string tag) => new(QuestionLineKind.Word, address) { Label = ConnectionSentences.AddressLabel, Tag = tag };

    private static IEnumerable<QuestionLine> BecameProgram(ProposedConnection proposed) => IsSameKind(proposed) ? [] : [Warning(ConnectionSentences.BecameProgram)];

    /// <summary>A web server: its whole address, its host apart as it is contacted and as it reads, and who gets the calls when that is this computer (feature 0042, AC-18, AC-19).</summary>
    private static IEnumerable<QuestionLine> OfTheServer(ProposedConnection proposed, ConnectionWebRow web)
    {
        yield return Address(web.Address, proposed.Before is { } was && was.Address != web.Address ? ConnectionSentences.WordNew : string.Empty);
        yield return new QuestionLine(QuestionLineKind.Word, web.Host) { Label = ConnectionSentences.SiteLabel };
        if (web.ReadableHost is string readable)
        {
            yield return new QuestionLine(QuestionLineKind.Word, readable) { Label = ConnectionSentences.ReadsAsLabel };
        }

        if (!IsSameKind(proposed))
        {
            yield return Warning(ConnectionSentences.BecameWeb);
        }

        if (web.IsThisComputer)
        {
            yield return Warning(ConnectionSentences.OnThisComputer);
        }

        foreach (QuestionLine line in OfTheLetters(proposed, _ => ConnectionSentences.SiteLabel))
        {
            yield return line;
        }
    }

    private static IEnumerable<QuestionLine> OfTheProgram(ProposedConnection proposed)
    {
        if (proposed.IsBareName && proposed.FoundAt is string place)
        {
            yield return Note(ConnectionSentences.NameOnly);
            yield return new QuestionLine(QuestionLineKind.Word, place) { Label = ConnectionSentences.FoundLabel };
        }
        else if (proposed.IsBareName)
        {
            yield return Note(ConnectionSentences.NotFound);
        }

        foreach (QuestionLine line in OfTheCode(proposed.Code, ConnectionSentences.FetchesThis, ConnectionSentences.FetchesUnknown, ConnectionSentences.FixedVersion))
        {
            yield return line;
        }

        foreach (QuestionLine line in OfTheLetters(proposed, LabelOf))
        {
            yield return line;
        }
    }

    /// <summary>What a command runs. That a version is fixed never stands alone: it isn't a word for its being safe (feature 0042, AC-47).</summary>
    /// <param name="known">Said over the packages it fetches, when no version is fixed.</param>
    /// <param name="unknown">Said when Saffron can't tell what is fetched.</param>
    /// <param name="isFixed">Said of the one package whose version is.</param>
    internal static IEnumerable<QuestionLine> OfTheCode(ConnectionCode code, string known, string unknown, Func<string, string> isFixed)
    {
        if (code.Fetches)
        {
            yield return Warning(code.Packages.Count == 0 ? unknown : code.IsFixed ? ConnectionSentences.FetchesFixed : known);
            foreach (string package in code.Packages)
            {
                yield return new QuestionLine(QuestionLineKind.Word, package) { Label = ConnectionSentences.PackageLabel };
            }

            if (code is { IsFixed: true, Packages: [string one] })
            {
                yield return Warning(isFixed(one));
            }
        }

        if (code.HasCode)
        {
            yield return Warning(ConnectionSentences.HasCode);
        }

        // One of them always holds. If ever none did, silence would look like a word for it.
        if (code.CannotTell || code is { Fetches: false, HasCode: false })
        {
            yield return Warning(ConnectionSentences.CannotTell);
        }
    }

    private static IEnumerable<QuestionLine> OfTheLetters(ProposedConnection proposed, Func<int, string> labelOf)
    {
        if (proposed.Letters.Count > 0)
        {
            yield return Warning(ConnectionSentences.LettersText);
            foreach (IGrouping<int, ProposedLetter> there in proposed.Letters.GroupBy(letter => letter.Argument))
            {
                yield return new QuestionLine(QuestionLineKind.Word, string.Join("  ", there.Select(letter => $"{letter.Drawn} {letter.CodePoint}"))) { Label = labelOf(there.Key) };
            }
        }
    }

    /// <summary>The command, then each argument by its number.</summary>
    /// <param name="other">The same in the other content: what isn't in the part both begin with, or both end with, is marked.</param>
    private static IEnumerable<QuestionLine> Words(string[] words, string[] other, string tag)
    {
        int most = Math.Min(words.Length, other.Length);
        int first = 0;
        while (first < most && words[first] == other[first])
        {
            first++;
        }

        int last = 0;
        while (last < most - first && words[^(last + 1)] == other[^(last + 1)])
        {
            last++;
        }

        return words.Select((word, at) => Said(new QuestionLine(QuestionLineKind.Word, word) { Label = LabelOf(at), Tag = at >= first && at < words.Length - last ? tag : string.Empty }));
    }

    internal static string LabelOf(int argument) => argument == 0 ? ConnectionSentences.CommandLabel : argument.ToString(CultureInfo.CurrentCulture);

    private static QuestionLine Value(string name, bool isHeader, string tag) => new(QuestionLineKind.Word, name) { Label = isHeader ? ConnectionSentences.HeaderLabel : ConnectionSentences.ValueWord, Tag = tag };

    private static QuestionLine Said(QuestionLine word) => word.Text.Length > 0 ? word : word with { Text = ConnectionSentences.EmptyArgument, IsEmpty = true };

    private static QuestionLine Heading(string text) => new(QuestionLineKind.Heading, text);

    private static QuestionLine Warning(string text) => new(QuestionLineKind.Warning, text);

    private static QuestionLine Note(string text) => new(QuestionLineKind.Note, text);
}
