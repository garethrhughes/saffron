using System.Text.RegularExpressions;

namespace Saffron.Core.Definitions;

/// <summary>
/// The YAML front matter of an agent or skill file and the Markdown after it (feature 0007, sections 1.2 and 1.3).
/// Read through <see cref="IYamlReader"/> (V3a-4). Lines are the file's, 1-based.
/// </summary>
internal sealed partial class FrontMatter
{
    private const string Fence = "---";

    private readonly YamlMap _mapping;
    private readonly HashSet<string> _read = new(StringComparer.Ordinal);

    private FrontMatter(YamlMap mapping, string body)
    {
        _mapping = mapping;
        Body = body;
    }

    public string Body { get; }

    /// <summary>A definition's name: lower-case letters, digits and hyphens, starting with a letter or digit, at most 64.</summary>
    // \z, not $: $ also matches before a final newline (infosec 3d, I-2).
    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,63}\\z", RegexOptions.CultureInvariant)]
    public static partial Regex NamePattern();

    /// <summary>Splits <paramref name="text"/> into its front matter and body. Throws <see cref="DefinitionFormatException"/>.</summary>
    public static FrontMatter Parse(IYamlReader reader, string text)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(text);
        string normalised = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (normalised.Length > 0 && normalised[0] == '﻿')
        {
            normalised = normalised[1..];
        }

        string[] lines = normalised.Split('\n');
        if (lines.Length == 0 || lines[0].TrimEnd() != Fence)
        {
            throw new DefinitionFormatException(1, "The file does not start with front matter (a line of ---).");
        }

        int end = Array.FindIndex(lines, 1, line => line.TrimEnd() == Fence);
        if (end < 0)
        {
            throw new DefinitionFormatException(1, "The front matter has no closing line of ---.");
        }

        string yaml = string.Join('\n', lines[1..end]);
        string body = string.Join('\n', lines[(end + 1)..]).Trim('\n');
        YamlNode document;
        try
        {
            document = reader.Read(yaml);
        }
        catch (YamlReadException exception)
        {
            // An error found at the end of the input is shown on the last line of the front matter, not on the fence.
            int line = Math.Clamp(exception.Line + 1, 2, Math.Max(2, end));
            // A refusal of the reader's own (no inner exception: an alias, too deep, too many values) says which; a parse
            // error of the library is not shown, as its words are not Saffron's.
            string reason = exception.DuplicateKey ? "The front matter has a key more than once."
                : exception.InnerException is null ? $"The front matter is refused: {exception.Message}"
                : "The front matter is not valid YAML.";
            throw new DefinitionFormatException(line, reason, exception);
        }

        if (document is not YamlMap root)
        {
            throw new DefinitionFormatException(2, "The front matter is not a set of keys and values.");
        }

        return new FrontMatter(root, body);
    }

    /// <summary>The file's line for a node of the front matter: the YAML starts on the file's line 2.</summary>
    public static int FileLine(YamlNode node) => node.Line + 1;

    /// <summary>A required single-line text value.</summary>
    public string RequiredText(string key, int maxLength)
    {
        YamlNode node = Node(key) ?? throw new DefinitionFormatException(1, $"The front matter has no {key}.");
        return Text(node, key, maxLength);
    }

    public string? OptionalText(string key, int maxLength)
    {
        YamlNode? node = Node(key);
        return node is null ? null : Text(node, key, maxLength);
    }

    /// <summary>A list of names (<c>[a, b]</c> or one per line); a missing key is an empty list. Duplicates are refused.</summary>
    /// <paramref name="check"/> returns why a name is refused, or null.
    public IReadOnlyList<string> OptionalNames(string key, int maxCount, Func<string, string?> check)
    {
        YamlNode? node = Node(key);
        if (node is null)
        {
            return [];
        }

        if (node is not YamlList sequence)
        {
            throw new DefinitionFormatException(FileLine(node), $"{key} is not a list.");
        }

        if (sequence.Items.Count > maxCount)
        {
            throw new DefinitionFormatException(FileLine(node), $"{key} has more than {maxCount} entries.");
        }

        List<string> names = [];
        foreach (YamlNode child in sequence.Items)
        {
            string name = Text(child, key, 64);
            if (check(name) is string reason)
            {
                throw new DefinitionFormatException(FileLine(child), reason);
            }

            if (names.Contains(name, StringComparer.Ordinal))
            {
                throw new DefinitionFormatException(FileLine(child), $"{key} names {name} twice.");
            }

            names.Add(name);
        }

        return names;
    }

    /// <summary>A mapping value, or null when the key is missing.</summary>
    public YamlMap? OptionalMapping(string key)
    {
        YamlNode? node = Node(key);
        return node switch
        {
            null => null,
            YamlMap map => map,
            _ => throw new DefinitionFormatException(FileLine(node), $"{key} is not a set of keys and values."),
        };
    }

    /// <summary>The file's line of <paramref name="key"/>'s value, or null when the key is missing (review 0001, 3a m-3).</summary>
    public int? LineOf(string key) => _mapping.Find(key) is YamlNode node ? FileLine(node) : null;

    /// <summary>The value of <paramref name="key"/> as read, or null; for another tool's format (feature 0009).</summary>
    public YamlNode? Value(string key) => Node(key);

    /// <summary>Marks <paramref name="key"/> as known without reading it. True when present.</summary>
    public bool Reserve(string key) => Node(key) is not null;

    /// <summary>Refuses any key no reader asked for, so a typo is not silently ignored (section 1.2).</summary>
    public void RefuseUnknownKeys()
    {
        foreach ((YamlScalar key, _) in _mapping.Entries)
        {
            if (!_read.Contains(key.Value))
            {
                throw new DefinitionFormatException(FileLine(key), $"Unknown key {key.Value}.");
            }
        }
    }

    /// <summary>A scalar's text, on one line, not empty, at most <paramref name="maxLength"/> characters.</summary>
    public static string Text(YamlNode node, string what, int maxLength)
    {
        if (node is not YamlScalar scalar || string.IsNullOrWhiteSpace(scalar.Value))
        {
            throw new DefinitionFormatException(FileLine(node), $"{what} is not a value.");
        }

        string value = scalar.Value.Trim();
        if (value.Contains('\n', StringComparison.Ordinal))
        {
            throw new DefinitionFormatException(FileLine(node), $"{what} is more than one line.");
        }

        // Infosec review of 3a, L-1: a value can reach a log line or an argument; no control character gets there.
        if (value.Any(char.IsControl))
        {
            throw new DefinitionFormatException(FileLine(node), $"{what} has a control character.");
        }

        if (value.Length > maxLength)
        {
            throw new DefinitionFormatException(FileLine(node), string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{what} is longer than {maxLength:N0} characters."));
        }

        return value;
    }

    private YamlNode? Node(string key)
    {
        _read.Add(key);
        return _mapping.Find(key);
    }
}
