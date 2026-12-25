using System.Globalization;
using Saffron.Contracts.Connections;
using Saffron.Core.Text;

namespace Saffron.Core.Connections;

/// <summary>
/// What the user is asked about a project's connections file (feature 0040, AC-19 and AC-20). All of it is said of one read of the file and of what
/// Saffron knows already: nothing the file names is looked at, but a bare command name on the user's own <c>PATH</c>.
/// </summary>
internal static class ConnectionQuestions
{
    /// <summary>Two names of these many characters or more that differ in one, or in two, are easily taken for each other. Shorter ones differ enough.</summary>
    private const int LengthForOne = 4;
    private const int LengthForTwo = 8;

    /// <param name="before">What the content accepted last says; null when there is none, or when it can't be read any more.</param>
    /// <param name="wasAccepted">A content was accepted before.</param>
    /// <param name="users">The user's own file, as it is now.</param>
    /// <param name="whereIs"><see cref="IConnectionServers.WhereIs"/>.</param>
    public static ConnectionQuestion Of(
        ProjectFileRead file, ConnectionsRead? before, bool wasAccepted, ConnectionsRead users, IReadOnlyList<KeptConnectionValue> values, Func<string, string?> whereIs)
    {
        IReadOnlyList<ConnectionDefinition> proposed = file.Proposed.Connections;
        string[] yours = [.. users.Connections.Select(connection => connection.Id).Concat(users.Problems.Select(problem => problem.Id).OfType<string>()).Distinct(StringComparer.Ordinal)];
        ProposedConnection[] shown = [.. proposed.Select(connection => Of(connection, before, yours, values, whereIs))];
        ConnectionQuestion question = new(file.Digest, shown)
        {
            Characters = proposed.Sum(CharactersOf),
            Lines = shown.Sum(connection => 1 + connection.Arguments.Count + connection.Values.Count),
            IsChanged = wasAccepted,
            Removed = [.. (before?.Connections ?? []).Select(connection => connection.Id).Where(id => proposed.All(connection => connection.Id != id)).Select(ServerText.OnOneLine)],
            ComparedWithYours = users.Problems.All(problem => problem.Id is not null),
        };

        // One that can't be accepted needs no word on what it would run, and is the longest to read.
        return question.IsTooLong ? question : question with { Connections = [.. shown.Select((connection, at) => connection with { Code = CodeOf(proposed[at]) })] };
    }

    /// <summary>The file has more than a user could read before they answer. Nothing else is worked out for it.</summary>
    public static bool IsTooLong(ProjectFileRead file) => new ConnectionQuestion(file.Digest, []) { Characters = file.Proposed.Connections.Sum(CharactersOf) }.IsTooLong;

    /// <summary>The characters of all that is drawn of it.</summary>
    private static int CharactersOf(ConnectionDefinition connection) => connection.Arguments.Concat(connection.WrittenNames).Append(connection.Id).Append(connection.Command)
        .Concat(connection.Web is { Address: WebAddress address } ? [address.Text, address.Host, address.ReadableHost ?? string.Empty] : []).Sum(text => ServerText.OnOneLine(text).Length);

    private static ConnectionCode CodeOf(ConnectionDefinition connection)
    {
        if (connection.Web is not null)
        {
            // Nothing of it runs here.
            return new ConnectionCode { CannotTell = false };
        }

        ConnectionCode code = CommandCode.Of(connection.Command, connection.Arguments);
        return code with { Packages = [.. code.Packages.Select(ServerText.OnOneLine)] };
    }

    private static ProposedConnection Of(ConnectionDefinition connection, ConnectionsRead? before, string[] yours, IReadOnlyList<KeptConnectionValue> values, Func<string, string?> whereIs)
    {
        ConnectionDefinition? was = before?.Connections.FirstOrDefault(each => each.Id == connection.Id);
        ProposedChange change = was is null ? ProposedChange.New : was.RunsAs(connection) ? ProposedChange.Same : ProposedChange.Changed;
        string? like = yours.FirstOrDefault(id => id == connection.Id) ?? yours.FirstOrDefault(id => AreAlike(id, connection.Id));
        bool isBare = connection.Web is null && !connection.Command.Contains('/', StringComparison.Ordinal);
        string runsAs = connection.RunsAsDigest();
        return new ProposedConnection(ServerText.OnOneLine(connection.Id), ServerText.OnOneLine(connection.Command), [.. connection.Arguments.Select(ServerText.OnOneLine)])
        {
            Likeness = like is null ? ConnectionLikeness.None : like == connection.Id ? ConnectionLikeness.Equal : ConnectionLikeness.Similar,
            LikeId = like is null ? null : ServerText.OnOneLine(like),
            Web = connection.Web is ConnectionWeb web ? ConnectionStates.Shown(web.Address) : null,
            Values = [.. connection.WrittenNames.Select(ServerText.OnOneLine)],
            IsBareName = isBare,
            FoundAt = isBare && whereIs(connection.Command) is string found ? ServerText.OnOneLine(found) : null,
            Letters = [.. connection.Arguments.Prepend(connection.Web?.Address.ReadableHost ?? connection.Command).SelectMany(LettersOf)],
            Ignored = connection.Ignored,
            Change = change,
            Before = change == ProposedChange.Changed ? new ProposedBefore(ServerText.OnOneLine(was!.Command), [.. was.Arguments.Select(ServerText.OnOneLine)], [.. was.WrittenNames.Select(ServerText.OnOneLine)]) { Address = was.Web?.Address.Text } : null,
            HasKeptValues = values.Any(value => value.MayServe(connection) && value.RunsAs.Length > 0 && value.RunsAs != runsAs && connection.ValueNames.Contains(value.Name, StringComparer.Ordinal)),
        };
    }

    private static IEnumerable<ProposedLetter> LettersOf(string text, int argument) =>
        text.EnumerateRunes().Where(rune => !rune.IsAscii).Distinct().Select(rune => new ProposedLetter(argument, ServerText.OnOneLine(rune.ToString()), "U+" + rune.Value.ToString("X4", CultureInfo.InvariantCulture)));

    /// <summary>Whether a user could take one id for the other: drawn nearly the same, a letter or two apart, or one being the other with a word before or after it.</summary>
    internal static bool AreAlike(string one, string other)
    {
        (string first, string second) = (Plain(one), Plain(other));
        int shorter = Math.Min(first.Length, second.Length);
        return first == second
            || HasWordMore(one, other) || HasWordMore(other, one)
            || (shorter >= LengthForOne && Distance(first, second) <= (shorter >= LengthForTwo ? 2 : 1));
    }

    private static bool HasWordMore(string longer, string shorter) => longer.StartsWith(shorter + "-", StringComparison.Ordinal) || longer.EndsWith("-" + shorter, StringComparison.Ordinal);

    /// <summary>Letters that are drawn alike as one, and no hyphens.</summary>
    private static string Plain(string id) => id
        .Replace("-", string.Empty, StringComparison.Ordinal).Replace("rn", "m", StringComparison.Ordinal).Replace("vv", "w", StringComparison.Ordinal)
        .Replace('0', 'o').Replace('1', 'l').Replace('i', 'l').Replace('5', 's').Replace('8', 'b');

    /// <summary>How many letters have to be put in, taken out, changed, or swapped with the next, to make one of the other.</summary>
    private static int Distance(string one, string other)
    {
        int[,] steps = new int[one.Length + 1, other.Length + 1];
        for (int row = 0; row <= one.Length; row++)
        {
            for (int column = 0; column <= other.Length; column++)
            {
                if (row == 0 || column == 0)
                {
                    steps[row, column] = row + column;
                    continue;
                }

                int same = one[row - 1] == other[column - 1] ? 0 : 1;
                int least = Math.Min(Math.Min(steps[row - 1, column] + 1, steps[row, column - 1] + 1), steps[row - 1, column - 1] + same);
                steps[row, column] = row > 1 && column > 1 && one[row - 1] == other[column - 2] && one[row - 2] == other[column - 1] ? Math.Min(least, steps[row - 2, column - 2] + 1) : least;
            }
        }

        return steps[one.Length, other.Length];
    }
}
