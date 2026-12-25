using System.Globalization;
using System.Text;
using Saffron.Contracts.Connections;
using Saffron.Core.Definitions;
using Saffron.Core.Text;

namespace Saffron.Core.Connections;

/// <param name="Text">The file's new text, the same as the old when there was nothing to do; null when it is not changed, and <paramref name="Outcome"/> says why.</param>
/// <param name="Line">Of the mistake in the file, when that is why.</param>
public sealed record ConnectionsEdit(string? Text, ConnectionChangeOutcome Outcome, string? Reason = null, int? Line = null)
{
    /// <summary>Of the file with this in it; null when nothing was done.</summary>
    public string? Version { get; init; }
}

/// <summary>
/// Changes one connection in the text of <c>connections.yml</c> (feature 0040, AC-9 and AC-10): the lines of that connection, or the words in
/// its brackets, and no other character. Everything written is quoted. The new text is read again, and is only given when that connection
/// is exactly what was meant and every other is what it was: so where a form is not one this knows, nothing changes. Pure.
/// </summary>
public static class ConnectionsFileEdit
{
    private const string NotByLines = "This connection is written in a way Saffron can't change by itself. Open the file to change it.";

    /// <summary>More than any one change of the page's takes: each step sets the command, all arguments or one tool, or adds or takes out one name.</summary>
    private const int MostSteps = 1024;

    /// <param name="meant">The connection as it is to be; null to take it out.</param>
    public static ConnectionsEdit Change(IYamlReader reader, string text, string id, ConnectionDefinition? meant)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(id);
        ConnectionsRead before = ConnectionsFile.Parse(reader, text);
        if (before.Problems.Count > 0)
        {
            return new ConnectionsEdit(null, ConnectionChangeOutcome.FileHasProblem, before.Problems[0].Reason, before.Problems[0].Line);
        }

        ConnectionDefinition? current = Find(before, id);
        if (meant is null)
        {
            return current is null ? new ConnectionsEdit(null, ConnectionChangeOutcome.Gone) : Checked(reader, Removed(text, Settings(reader, text, id)), before, id, null);
        }

        if (current is null)
        {
            if (!ConnectionToolNames.IsId(id))
            {
                return new ConnectionsEdit(null, ConnectionChangeOutcome.NotAccepted, ConnectionsFile.NotAName(id));
            }

            if (before.Connections.Count == ConnectionsFile.MaxConnections)
            {
                return new ConnectionsEdit(null, ConnectionChangeOutcome.NotAccepted, $"The file has {ConnectionsFile.MaxConnections} connections, and can't have more.");
            }
        }

        string? changed = current is null ? WithConnection(text, (YamlMap)reader.Read(text), meant) : text;
        for (int step = 0; changed is not null && step < MostSteps; step++)
        {
            if (Find(ConnectionsFile.Parse(reader, changed), id) is not ConnectionDefinition now || Same(now, meant))
            {
                break;
            }

            changed = Next(changed, (YamlMap)Settings(reader, changed, id).Value, now, meant);
        }

        return Checked(reader, changed, before, id, meant);
    }

    /// <summary>Adds connections that aren't there, one after another: all of them or none (feature 0042, AC-32).</summary>
    /// <returns>The new text, or why there is none and, when it is one connection's fault, which of <paramref name="added"/>.</returns>
    public static (ConnectionsEdit Edit, int? Stopped) Add(IYamlReader reader, string text, IReadOnlyList<ConnectionDefinition> added)
    {
        ArgumentNullException.ThrowIfNull(added);
        ConnectionsRead before = ConnectionsFile.Parse(reader, text);
        if (before.Problems.Count == 0 && before.Connections.Count + added.Count > ConnectionsFile.MaxConnections)
        {
            return (new ConnectionsEdit(null, ConnectionChangeOutcome.NotAccepted, $"The file can have {ConnectionsFile.MaxConnections} connections, and has {before.Connections.Count}. Choose fewer."), null);
        }

        ConnectionsEdit edit = new(text, ConnectionChangeOutcome.Done);
        for (int index = 0; index < added.Count; index++)
        {
            ConnectionDefinition one = added[index];
            if (Find(ConnectionsFile.Parse(reader, edit.Text!), one.Id) is not null)
            {
                return (new ConnectionsEdit(null, ConnectionChangeOutcome.NotAccepted, "There is a connection with this name already."), index);
            }

            edit = Change(reader, edit.Text!, one.Id, one);
            if (edit.Text is null)
            {
                return (edit, edit.Outcome == ConnectionChangeOutcome.NotAccepted ? index : null);
            }
        }

        return (edit, null);
    }

    /// <summary>The last word on an edit: what is read from the new text is what was meant, and nothing else is another.</summary>
    private static ConnectionsEdit Checked(IYamlReader reader, string? text, ConnectionsRead before, string id, ConnectionDefinition? meant)
    {
        if (text is null)
        {
            return new ConnectionsEdit(null, ConnectionChangeOutcome.FormNotChangeable, NotByLines);
        }

        if (Encoding.UTF8.GetByteCount(text) > ConnectionsFile.MaxBytes)
        {
            return new ConnectionsEdit(null, ConnectionChangeOutcome.NotAccepted, $"The file would be larger than {ConnectionsFile.MaxBytes / 1024} KiB.");
        }

        ConnectionsRead after = ConnectionsFile.Parse(reader, text);
        if (after.Problems.FirstOrDefault(problem => string.Equals(problem.Id, id, StringComparison.Ordinal)) is ConnectionProblem refused)
        {
            return new ConnectionsEdit(null, ConnectionChangeOutcome.NotAccepted, refused.Reason);
        }

        bool others = after.Connections.Where(each => each.Id != id).SequenceEqual(before.Connections.Where(each => each.Id != id), SameContent.Instance);
        bool changed = Find(after, id) is ConnectionDefinition now ? meant is not null && Same(now, meant) : meant is null;
        return after.Problems.Count == 0 && others && changed
            ? new ConnectionsEdit(text, ConnectionChangeOutcome.Done)
            : new ConnectionsEdit(null, ConnectionChangeOutcome.FormNotChangeable, NotByLines);
    }

    private static ConnectionDefinition? Find(ConnectionsRead read, string id) => read.Connections.FirstOrDefault(each => string.Equals(each.Id, id, StringComparison.Ordinal));

    private static bool Same(ConnectionDefinition one, ConnectionDefinition other) =>
        one.Id == other.Id && one.RunsAs(other)
        && one.Tools.Count == other.Tools.Count && one.Tools.All(tool => other.Tools.TryGetValue(tool.Key, out ConnectionSwitch set) && set == tool.Value)
        && one.Agents.SequenceEqual(other.Agents) && one.ProjectFolders.SequenceEqual(other.ProjectFolders, StringComparer.Ordinal);

    private sealed class SameContent : IEqualityComparer<ConnectionDefinition>
    {
        public static SameContent Instance { get; } = new();

        public bool Equals(ConnectionDefinition? x, ConnectionDefinition? y) => x is not null && y is not null && Same(x, y);

        public int GetHashCode(ConnectionDefinition obj) => StringComparer.Ordinal.GetHashCode(obj.Id);
    }

    /// <summary>The connection's own entry in the file, which is there.</summary>
    private static Entry Settings(IYamlReader reader, string text, string id)
    {
        YamlMap connections = (YamlMap)((YamlMap)reader.Read(text)).Find(ConnectionsFile.ConnectionsKey)!;
        int at = connections.Entries.ToList().FindIndex(entry => entry.Key.Value == id);
        return new Entry(connections, at, connections.Entries[at].Key, connections.Entries[at].Value);
    }

    private readonly record struct Entry(YamlMap In, int At, YamlScalar Key, YamlNode Value);

    // --- one step of a change

    private static string? Next(string text, YamlMap settings, ConnectionDefinition now, ConnectionDefinition meant)
    {
        if ((now.Web is null) != (meant.Web is null))
        {
            // One kind is not made of the other by lines: Remove and Add (feature 0042, AC-23).
            return null;
        }

        if (now.Web?.Address.Text != meant.Web?.Address.Text)
        {
            return WithText(text, settings.Find(ConnectionsFile.AddressKey), meant.Web!.Address.Text);
        }

        if (now.Command != meant.Command)
        {
            return WithText(text, settings.Find(ConnectionsFile.CommandKey), meant.Command);
        }

        if (!now.Arguments.SequenceEqual(meant.Arguments, StringComparer.Ordinal))
        {
            return WithArguments(text, settings, now.Arguments, meant.Arguments);
        }

        foreach ((string tool, ConnectionSwitch set) in meant.Tools)
        {
            if (!now.Tools.TryGetValue(tool, out ConnectionSwitch old) || old != set)
            {
                return WithSwitch(text, settings, tool, set);
            }
        }

        return WithNames(text, settings, ConnectionsFile.AgentsKey, [.. now.Agents.Select(ConnectionsFile.NameOf)], [.. meant.Agents.Select(ConnectionsFile.NameOf)])
            ?? WithNames(text, settings, ConnectionsFile.EnvironmentKey, now.EnvironmentNames, meant.EnvironmentNames)
            ?? WithNames(text, settings, ConnectionsFile.HeadersKey, now.Web?.Headers ?? [], meant.Web?.Headers ?? [], StringComparer.OrdinalIgnoreCase)
            ?? WithNames(text, settings, ConnectionsFile.ProjectFoldersKey, now.ProjectFolders, meant.ProjectFolders);
    }

    private static string? WithSwitch(string text, YamlMap settings, string tool, ConnectionSwitch set)
    {
        string word = set switch { ConnectionSwitch.Off => "off", ConnectionSwitch.Allow => "allow", _ => "ask" };
        string entry = Quoted(tool) + ": " + Quoted(word);
        return settings.Find(ConnectionsFile.ToolsKey) switch
        {
            null => WithEntry(text, settings, ConnectionsFile.ToolsKey + ": {" + entry + "}", [ConnectionsFile.ToolsKey + ":", "  " + entry]),
            YamlMap tools when tools.Find(tool) is YamlNode old => WithText(text, old, word),
            YamlMap tools => WithEntry(text, tools, entry, [entry]),
            _ => null,
        };
    }

    /// <summary>One value in the place of another; null when that one is written over several lines.</summary>
    private static string? WithText(string text, YamlNode? old, string meant) =>
        old is YamlScalar && !text[old.Start..old.End].Contains('\n', StringComparison.Ordinal) ? text[..old.Start] + Quoted(meant) + text[old.End..] : null;

    /// <summary>The first argument that is another, put in its place, taken out or put in, so that what stays keeps what is written beside it.</summary>
    private static string? WithArguments(string text, YamlMap settings, IReadOnlyList<string> now, IReadOnlyList<string> meant)
    {
        int at = settings.Entries.ToList().FindIndex(entry => entry.Key.Value == ConnectionsFile.ArgumentsKey);
        if (at < 0)
        {
            string whole = $"{ConnectionsFile.ArgumentsKey}: [{string.Join(", ", meant.Select(Quoted))}]";
            return WithEntry(text, settings, whole, [whole]);
        }

        (YamlScalar name, YamlNode value) = settings.Entries[at];
        if (value is not YamlList list)
        {
            return null;
        }

        int first = now.Zip(meant).TakeWhile(pair => pair.First == pair.Second).Count();
        if (first == now.Count)
        {
            return WithItem(text, list, Quoted(meant[first]));
        }

        int[,] common = InCommon(now, meant);
        int most = first == meant.Count ? 0 : common[first, first];
        return first < meant.Count && common[first + 1, first + 1] == most ? WithText(text, list.Items[first], meant[first])
            : common[first + 1, first] == most ? WithoutItem(text, name, list, first)
            : WithItemBefore(text, list, list.Items[first].Start, Quoted(meant[first]));
    }

    /// <summary>For each place in both, how many of the texts from there on can stay, in the order they are in: the longest common subsequence.</summary>
    private static int[,] InCommon(IReadOnlyList<string> one, IReadOnlyList<string> other)
    {
        int[,] common = new int[one.Count + 1, other.Count + 1];
        for (int row = one.Count - 1; row >= 0; row--)
        {
            for (int column = other.Count - 1; column >= 0; column--)
            {
                common[row, column] = one[row] == other[column] ? common[row + 1, column + 1] + 1 : Math.Max(common[row + 1, column], common[row, column + 1]);
            }
        }

        return common;
    }

    /// <summary>The list under <paramref name="key"/> with the first difference between the two gone; null when there is none, or it can't be.</summary>
    private static string? WithNames(string text, YamlMap settings, string key, IReadOnlyList<string> now, IReadOnlyList<string> meant, StringComparer? comparer = null)
    {
        string? gone = now.Except(meant, comparer ?? StringComparer.Ordinal).FirstOrDefault();
        string? added = meant.Except(now, comparer ?? StringComparer.Ordinal).FirstOrDefault();
        if (gone is null && added is null)
        {
            return null;
        }

        int at = settings.Entries.ToList().FindIndex(entry => entry.Key.Value == key);
        if (at < 0)
        {
            string whole = key + ": [" + Quoted(added!) + "]";
            return WithEntry(text, settings, whole, [whole]);
        }

        (YamlScalar name, YamlNode value) = settings.Entries[at];
        return value is not YamlList list ? null
            : gone is not null ? WithoutItem(text, name, list, list.Items.ToList().FindIndex(item => ((YamlScalar)item).Value == gone))
            : WithItem(text, list, Quoted(added!));
    }

    // --- adding

    private static string? WithConnection(string text, YamlMap root, ConnectionDefinition added)
    {
        string arguments = "[" + string.Join(", ", added.Arguments.Select(Quoted)) + "]";
        string id = Quoted(added.Id);
        string first = added.Web is null ? $"{ConnectionsFile.CommandKey}: {Quoted(added.Command)}" : $"{ConnectionsFile.AddressKey}: {Quoted(added.Web.Address.Text)}";
        List<string> lines = [id + ":", "  " + first];
        string whole = $"{id}: {{{first}";
        if (added.Arguments.Count > 0)
        {
            lines.Add($"  {ConnectionsFile.ArgumentsKey}: {arguments}");
            whole += $", {ConnectionsFile.ArgumentsKey}: {arguments}";
        }

        if (root.Entries.Count == 0)
        {
            string[] all = [ConnectionsFile.ConnectionsKey + ":", .. lines.Select(line => "  " + line)];
            return root.IsFlow ? null
                : text.Length == 0 || text.EndsWith('\n') ? text + string.Concat(all.Select(line => line + NewLine(text)))
                : WithLines(text, text.Length, all);
        }

        (YamlScalar key, YamlNode value) = root.Entries[0];
        if (value is YamlMap { Entries.Count: > 0 } connections)
        {
            return WithEntry(text, connections, whole + "}", lines);
        }

        if (value is YamlMap)
        {
            // {} on the heading's line: nothing is in it, and lines can go under the heading instead.
            int from = LineEnd(text, value.End) == value.End ? key.End + 1 : value.Start;
            if (text[from..value.End].Any(each => !char.IsWhiteSpace(each) && each is not ('{' or '}')))
            {
                // A comment by the braces or in them, which would go with them.
                return null;
            }

            text = text[..from] + text[value.End..];
        }

        return Indent(text, key.Start) is not "" ? null : WithLines(text, AfterItsComments(text, key.End, 1), [.. lines.Select(line => "  " + line)]);
    }

    /// <param name="whole">The entry on one line, for a map in brackets.</param>
    /// <param name="lines">The same in lines, for one that is.</param>
    private static string? WithEntry(string text, YamlMap map, string whole, IReadOnlyList<string> lines)
    {
        if (map.IsFlow)
        {
            return InBrackets(text, map.Start, map.Entries.Count == 0 ? null : map.Entries[^1].Value.End, whole);
        }

        return Indent(text, map.Entries[^1].Key.Start) is string indent ? WithLines(text, AfterItsComments(text, map.End, indent.Length), [.. lines.Select(line => indent + line)]) : null;
    }

    private static string? WithItem(string text, YamlList list, string item) =>
        list.IsFlow ? InBrackets(text, list.Start, list.Items.Count == 0 ? null : list.Items[^1].End, item)
        : Dash(text, list.Items[^1].Start) is string dash ? WithLines(text, AfterItsComments(text, list.End, dash.IndexOf('-', StringComparison.Ordinal)), [dash + item])
        : null;

    /// <param name="at">Where an item of the list begins.</param>
    private static string? WithItemBefore(string text, YamlList list, int at, string item) =>
        list.IsFlow ? text[..at] + item + ", " + text[at..]
        : Dash(text, at) is string dash ? text[..LineStart(text, at)] + dash + item + NewLine(text) + text[LineStart(text, at)..]
        : null;

    private static string InBrackets(string text, int start, int? lastEnd, string added) =>
        lastEnd is int end ? text[..end] + ", " + added + text[end..] : text[..(start + 1)] + added + text[(start + 1)..];

    /// <summary>The lines after the one <paramref name="at"/> is on. The file goes on ending with or without a new line, as it did.</summary>
    private static string WithLines(string text, int at, IReadOnlyList<string> lines)
    {
        string newLine = NewLine(text);
        int end = text.IndexOf('\n', at);
        return end < 0 ? text + string.Concat(lines.Select(line => newLine + line)) : text[..(end + 1)] + string.Concat(lines.Select(line => line + newLine)) + text[(end + 1)..];
    }

    // --- taking out

    private static string? Removed(string text, Entry entry)
    {
        if (entry.In.IsFlow)
        {
            return WithoutSpan(text, [.. entry.In.Entries.Select(each => (each.Key.Start, each.Value.End))], entry.At);
        }

        return Indent(text, entry.Key.Start) is string indent ? WithoutLines(text, entry.Key.Start, AfterItsComments(text, entry.Value.End, indent.Length + 1)) : null;
    }

    private static string? WithoutItem(string text, YamlScalar key, YamlList list, int at)
    {
        YamlNode item = list.Items[at];
        if (list.IsFlow)
        {
            return WithoutSpan(text, [.. list.Items.Select(each => (each.Start, each.End))], at);
        }

        if (Dash(text, item.Start) is null)
        {
            return null;
        }

        string without = WithoutLines(text, item.Start, LastOf(text, item.End));

        // With nothing in it the heading alone would be no list.
        int colon = list.Items.Count > 1 ? -1 : text.IndexOf(':', key.End);
        return colon < 0 ? without : without[..(colon + 1)] + " []" + without[(colon + 1)..];
    }

    /// <summary>One of several in brackets, with the one comma that goes with it; null when a comment would go too.</summary>
    private static string? WithoutSpan(string text, IReadOnlyList<(int Start, int End)> spans, int at)
    {
        (int from, int to) = spans[at];
        if (spans.Count == 1)
        {
            int next = to;
            while (next < text.Length && char.IsWhiteSpace(text[next]))
            {
                next++;
            }

            return text[..from] + text[(next < text.Length && text[next] == ',' ? next + 1 : to)..];
        }

        (int gapStart, int gapEnd) = at < spans.Count - 1 ? (to, spans[at + 1].Start) : (spans[at - 1].End, from);
        return text[gapStart..gapEnd].Trim() == "," ? text[..Math.Min(from, gapStart)] + text[Math.Max(to, gapEnd)..] : null;
    }

    private static string WithoutLines(string text, int from, int to)
    {
        int end = text.IndexOf('\n', to);
        return text[..LineStart(text, from)] + (end < 0 ? string.Empty : text[(end + 1)..]);
    }

    // --- lines

    private static string NewLine(string text) => text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

    private static int LineStart(string text, int at) => text.LastIndexOf('\n', Math.Max(at - 1, 0), at == 0 ? 0 : at) + 1;

    /// <summary>Where the line's text ends, its line end and the white space before it left out.</summary>
    private static int LineEnd(string text, int at)
    {
        int end = text.IndexOf('\n', at);
        end = end < 0 ? text.Length : end;
        return at + text.AsSpan(at, end - at).TrimEnd().Length;
    }

    /// <summary>What is before <paramref name="start"/> on its line when that is spaces only; null when it is anything else.</summary>
    private static string? Indent(string text, int start)
    {
        string before = text[LineStart(text, start)..start];
        return before.AsSpan().ContainsAnyExcept(' ') ? null : before;
    }

    /// <summary>As <see cref="Indent"/>, with the one dash of a list's item in it.</summary>
    private static string? Dash(string text, int start)
    {
        string before = text[LineStart(text, start)..start];
        string dash = before.Trim(' ');
        return dash == "-" && before.EndsWith(' ') ? before : null;
    }

    /// <summary>The last character that is not white space before <paramref name="end"/>: a text in lines ends after the line ends that are its own.</summary>
    private static int LastOf(string text, int end)
    {
        int last = end;
        while (last > 0 && char.IsWhiteSpace(text[last - 1]))
        {
            last--;
        }

        return last;
    }

    /// <summary>A place on the last line of what ends at <paramref name="end"/>, its comments included: the lines after it that hold only one, set in by at least <paramref name="indent"/>.</summary>
    private static int AfterItsComments(string text, int end, int indent)
    {
        int last = LastOf(text, end);
        for (int next = text.IndexOf('\n', last) + 1; next > 0 && next < text.Length; next = text.IndexOf('\n', next) + 1)
        {
            int to = LineEnd(text, next);
            int spaces = text.AsSpan(next, to - next).IndexOfAnyExcept(' ');
            if (spaces >= indent && text[next + spaces] == '#')
            {
                last = to;
            }
            else if (spaces >= 0)
            {
                break;
            }
        }

        return last;
    }

    /// <summary>
    /// As YAML's double-quoted text on one line. What draws as nothing, or moves what is around it, is an escape, so that the user sees it
    /// in the file.
    /// </summary>
    internal static string Quoted(string text)
    {
        StringBuilder quoted = new("\"", text.Length + 2);
        bool hasBase = false;
        foreach (Rune rune in text.EnumerateRunes())
        {
            bool hidden = HiddenCharacters.IsHidden(rune, hasBase);
            quoted.Append(rune.Value switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                _ when !hidden => rune.ToString(),
                <= 0xFFFF => string.Create(CultureInfo.InvariantCulture, $"\\u{rune.Value:X4}"),
                _ => string.Create(CultureInfo.InvariantCulture, $"\\U{rune.Value:X8}"),
            });
            hasBase = !hidden && !Rune.IsWhiteSpace(rune);
        }

        return quoted.Append('"').ToString();
    }
}
