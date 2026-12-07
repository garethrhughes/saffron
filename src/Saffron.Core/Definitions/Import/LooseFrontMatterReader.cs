using System.Text.RegularExpressions;

namespace Saffron.Core.Definitions.Import;

/// <summary>
/// Claude-format front matter as that tool reads it (feature 0009, section 2): YAML first, and when YAML cannot parse it
/// (a description with an unquoted <c>: </c> in it, which the tool accepts), plain <c>key: value</c> lines, a value
/// continued on indented lines, <c>[a, b]</c> or <c>- a</c> lines under a key as a list. Only for import: Saffron's own
/// files stay strict YAML. A refusal of the YAML reader's own (an alias, too deep, too many values) is never read the
/// loose way.
/// </summary>
internal sealed partial class LooseFrontMatterReader(IYamlReader strict) : IYamlReader
{
    private const int MaxLines = 200;

    public YamlNode Read(string yaml)
    {
        try
        {
            return strict.Read(yaml);
        }
        catch (YamlReadException failure) when (failure.InnerException is not null && !failure.DuplicateKey)
        {
            return Loose(yaml) ?? throw new YamlReadException(failure.Line, duplicateKey: false, failure.Message, failure);
        }
    }

    /// <summary>The loose reading, or null when the text is not plain keys and values either.</summary>
    private static YamlMap? Loose(string yaml)
    {
        string[] lines = yaml.Split('\n');
        if (lines.Length > MaxLines)
        {
            return null;
        }

        List<LooseEntry> entries = [];
        for (int index = 0; index < lines.Length; index++)
        {
            string line = lines[index].TrimEnd('\r');
            if (line.Trim().Length == 0 || line.TrimStart().StartsWith('#'))
            {
                continue;
            }

            Match match = KeyLine().Match(line);
            Match item = ListItemLine().Match(line);
            if (match.Success)
            {
                string key = match.Groups["key"].Value;
                if (entries.Any(entry => entry.Key == key))
                {
                    return null;
                }

                entries.Add(new LooseEntry(key, index + 1, [match.Groups["value"].Value.Trim()]));
            }
            else if (item.Success && entries.Count > 0 && entries[^1].TakesItems)
            {
                // A block list (review 0001, 3c M-1): "- Bash" lines under a key with no value are its items, never one
                // value glued from them, so a list of forbidden tools stays a list.
                entries[^1].Items.Add(new YamlScalar(Unquoted(item.Groups["item"].Value.Trim()), index + 1));
            }
            else if (char.IsWhiteSpace(line[0]) && entries.Count > 0 && entries[^1].Items.Count == 0)
            {
                entries[^1].Parts.Add(line.Trim());
            }
            else
            {
                return null;
            }
        }

        return new YamlMap([.. entries.Select(entry => new KeyValuePair<YamlScalar, YamlNode>(new YamlScalar(entry.Key, entry.Line), entry.Node()))], 1);
    }

    private static YamlNode Value(string text, int line)
    {
        if (text.Length >= 2 && text[0] == '[' && text[^1] == ']')
        {
            return new YamlList([.. text[1..^1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(item => new YamlScalar(Unquoted(item), line))], line);
        }

        return new YamlScalar(Unquoted(text), line);
    }

    private static string Unquoted(string text) =>
        text.Length >= 2 && ((text[0] == '"' && text[^1] == '"') || (text[0] == '\'' && text[^1] == '\'')) ? text[1..^1] : text;

    [GeneratedRegex(@"^\s*-(?:\s+(?<item>.*))?$", RegexOptions.CultureInvariant)]
    private static partial Regex ListItemLine();

    [GeneratedRegex(@"^(?<key>[A-Za-z_][A-Za-z0-9_-]{0,63}):(?:\s(?<value>.*))?$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyLine();

    /// <summary>One key as read: its value's lines, or the items of a block list under it.</summary>
    private sealed record LooseEntry(string Key, int Line, List<string> Parts)
    {
        public List<YamlScalar> Items { get; } = [];

        /// <summary>A key with no value of its own, whose indented lines are not text, takes list items.</summary>
        public bool TakesItems => Parts is [{ Length: 0 }];

        public YamlNode Node() =>
            Items.Count > 0 ? new YamlList(Items, Line) : Value(string.Join(' ', Parts.Where(part => part.Length > 0)), Line);
    }
}
