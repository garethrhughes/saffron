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

        string[] now = [proposed.Command, .. proposed.Arguments];
        string[] before = proposed.Before is { } was ? [was.Command, .. was.Arguments] : now;
        foreach (QuestionLine word in Words(now, before, ConnectionSentences.WordNew))
        {
            yield return word;
        }

        foreach (QuestionLine line in OfTheProgram(proposed))
        {
            yield return line;
        }

        if (proposed.Values.Count > 0)
        {
            yield return Note(ConnectionSentences.ValuesAsked);
            foreach (string name in proposed.Values)
            {
                yield return Value(name, proposed.Before is { } earlier && !earlier.Values.Contains(name, StringComparer.Ordinal) ? ConnectionSentences.WordNew : string.Empty);
            }
        }

        if (proposed.HasKeptValues)
        {
            yield return Note(ConnectionSentences.KeptForAnother);
        }

        if (proposed.Ignored.Count > 0)
        {
            yield return Note(ConnectionSentences.IgnoredText(proposed.Ignored));
        }

        if (proposed.Before is { } old)
        {
            yield return Heading(ConnectionSentences.Before);
            foreach (QuestionLine word in Words(before, now, ConnectionSentences.WordGone))
            {
                yield return word;
            }

            foreach (string name in old.Values)
            {
                yield return Value(name, proposed.Values.Contains(name, StringComparer.Ordinal) ? string.Empty : ConnectionSentences.WordGone);
            }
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

        ConnectionCode code = proposed.Code;
        if (code.Fetches)
        {
            yield return Warning(code.Packages.Count == 0 ? ConnectionSentences.FetchesUnknown : code.IsFixed ? ConnectionSentences.FetchesFixed : ConnectionSentences.FetchesThis);
            foreach (string package in code.Packages)
            {
                yield return new QuestionLine(QuestionLineKind.Word, package) { Label = ConnectionSentences.PackageLabel };
            }

            if (code is { IsFixed: true, Packages: [string one] })
            {
                yield return Warning(ConnectionSentences.FixedVersion(one));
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

        if (proposed.Letters.Count > 0)
        {
            yield return Warning(ConnectionSentences.LettersText);
            foreach (IGrouping<int, ProposedLetter> there in proposed.Letters.GroupBy(letter => letter.Argument))
            {
                yield return new QuestionLine(QuestionLineKind.Word, string.Join("  ", there.Select(letter => $"{letter.Drawn} {letter.CodePoint}"))) { Label = LabelOf(there.Key) };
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

    private static string LabelOf(int argument) => argument == 0 ? ConnectionSentences.CommandLabel : argument.ToString(CultureInfo.CurrentCulture);

    private static QuestionLine Value(string name, string tag) => new(QuestionLineKind.Word, name) { Label = ConnectionSentences.ValueWord, Tag = tag };

    private static QuestionLine Said(QuestionLine word) => word.Text.Length > 0 ? word : word with { Text = ConnectionSentences.EmptyArgument, IsEmpty = true };

    private static QuestionLine Heading(string text) => new(QuestionLineKind.Heading, text);

    private static QuestionLine Warning(string text) => new(QuestionLineKind.Warning, text);

    private static QuestionLine Note(string text) => new(QuestionLineKind.Note, text);
}
