using Saffron.Core.Definitions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.Core.Tokens;
using YamlDotNet.RepresentationModel;
using AnchorAlias = YamlDotNet.Core.Events.AnchorAlias;
using CoreYamlNode = Saffron.Core.Definitions.YamlNode;
using DocumentStart = YamlDotNet.Core.Events.DocumentStart;
using DotNetYamlNode = YamlDotNet.RepresentationModel.YamlNode;
using Scalar = YamlDotNet.Core.Events.Scalar;

namespace Saffron.Yaml;

/// <summary>
/// Reads YAML through YamlDotNet's representation model (feature 0007, V3a-4): no reflection, so trim- and AOT-clean.
/// Anchors and aliases are refused (infosec review of 3a, M-3: the model points every alias at one node, so a file of
/// aliases of aliases would be walked as a tree of billions); so is nesting deeper than <see cref="MaxDepth"/>, and more
/// than <see cref="MaxNodes"/> nodes. All three are refused from the text's events, before the model is built: the model hashes
/// each key with all that is under it, so an alias as a key cost it time without end, which nothing could stop.
/// Directives and tags are refused as well: nothing here reads them, and each value a <c>%TAG</c> names keeps a copy of its whole prefix.
/// </summary>
public sealed class YamlDotNetReader : IYamlReader
{
    public const int MaxDepth = 32;
    public const int MaxNodes = 10_000;

    public CoreYamlNode Read(string yaml)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        YamlStream stream = [];
        try
        {
            Check(yaml);
            stream.Load(new StringReader(yaml));
        }
        catch (InvalidOperationException exception)
        {
            // Not only the library's limit on nesting, which Scan's comes before: whatever it meets, the text's problem and no more.
            throw new YamlReadException(1, duplicateKey: false, Unread, exception);
        }
        catch (YamlException exception)
        {
            bool duplicate = exception.Message.Contains("Duplicate key", StringComparison.OrdinalIgnoreCase);
            throw new YamlReadException(Line(exception.Start), duplicate, Unread, exception);
        }
        catch (ArgumentException exception)
        {
            // Earlier versions of the model refused a repeated key with ArgumentException, without a position.
            throw new YamlReadException(1, duplicateKey: true, "A key appears twice.", exception);
        }

        return stream.Documents.Count switch
        {
            0 => new YamlMap([], 1),
            1 => new Walk(yaml).Convert(stream.Documents[0].RootNode, 0),
            _ => throw new YamlReadException(Line(stream.Documents[1].RootNode.Start), duplicateKey: false, MoreThanOne, null),
        };
    }

    /// <summary>Text the library's parser stops at with an exception that is not its own kind (a bad escape, a bad tag) is not YAML either.</summary>
    private static void Check(string yaml)
    {
        try
        {
            Scan.Check(yaml);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            throw new YamlReadException(1, duplicateKey: false, Unread, exception);
        }
    }

    private const string Unread = "The YAML cannot be read.";
    private const string TooDeep = "The YAML is nested too deeply.";
    private const string AnchorOrAlias = "YAML anchors and aliases are not allowed.";
    private const string Directive = "YAML directives are not allowed.";
    private const string Tag = "YAML tags are not allowed.";
    private const string TooMany = "The YAML has too many values.";
    private const string NotAPlainKey = "A key is not a plain value.";
    private const string MoreThanOne = "More than one YAML document.";

    private static int Line(Mark mark) => (int)Math.Max(1, mark.Line);

    /// <summary>
    /// The text's events, one at a time and with nothing kept but how deep they are, so its cost is the text's length. Too deep and
    /// too many end it at once, and a directive before the parser has read it. An anchor, an alias, a tag or a key that is no plain value is thrown once the text is read to its end, as a
    /// text that is not YAML at all says that instead (the importer then reads it line by line).
    /// </summary>
    private static class Scan
    {
        public static void Check(string yaml)
        {
            RefuseLeadingDirective(yaml);
            Parser parser = new(new NoDirectives(yaml));

            // For each open list or map: null in a list, else whether what comes next is a key.
            Stack<bool?> open = new();
            YamlReadException? problem = null;
            int documents = 0;
            int values = 0;
            while (parser.MoveNext())
            {
                ParsingEvent next = parser.Current!;
                if (next is SequenceEnd or MappingEnd)
                {
                    open.Pop();
                    continue;
                }

                documents += next is DocumentStart ? 1 : 0;
                if (next is not NodeEvent and not AnchorAlias)
                {
                    continue;
                }

                int line = Line(next.Start);
                if (documents > 1)
                {
                    throw new YamlReadException(line, duplicateKey: false, MoreThanOne, null);
                }

                if (open.Count > MaxDepth)
                {
                    throw new YamlReadException(line, duplicateKey: false, TooDeep, null);
                }

                bool isKey = false;
                if (open.TryPop(out bool? place))
                {
                    isKey = place == true;
                    open.Push(place is null ? null : !place);
                }

                if (next is AnchorAlias alias)
                {
                    // One of an anchor in the text comes after that anchor, which is then the problem; one of nothing is not YAML.
                    problem ??= new YamlReadException(line, duplicateKey: false, Unread, new AnchorNotFoundException(alias.Start, alias.End, "No such anchor."));
                }
                else if (next is NodeEvent { Anchor.IsEmpty: false })
                {
                    problem ??= new YamlReadException(line, duplicateKey: false, AnchorOrAlias, null);
                }
                else if (next is NodeEvent { Tag.IsEmpty: false })
                {
                    problem ??= new YamlReadException(line, duplicateKey: false, Tag, null);
                }
                else if (isKey && next is not Scalar)
                {
                    problem ??= new YamlReadException(line, duplicateKey: false, NotAPlainKey, null);
                }

                values += isKey ? 0 : 1;
                if (values > MaxNodes)
                {
                    throw new YamlReadException(line, duplicateKey: false, TooMany, null);
                }

                if (next is SequenceStart)
                {
                    open.Push(null);
                }
                else if (next is MappingStart)
                {
                    open.Push(true);
                }
            }

            if (problem is not null)
            {
                throw problem;
            }
        }
    }

    /// <summary>
    /// Refuses a line that starts with <c>%</c> before the document's first line, of any name: the library passes over a directive it
    /// does not know. One inside the document, in a text of several lines, is that text's.
    /// </summary>
    private static void RefuseLeadingDirective(string yaml)
    {
        int number = 0;
        foreach (ReadOnlySpan<char> line in yaml.AsSpan().TrimStart('\uFEFF').EnumerateLines())
        {
            number++;
            if (line.StartsWith('%'))
            {
                throw new YamlReadException(number, duplicateKey: false, Directive, null);
            }

            ReadOnlySpan<char> text = line.Trim();
            if (!text.IsEmpty && text[0] != '#')
            {
                return;
            }
        }
    }

    /// <summary>The library's scanner, ended at the first <c>%TAG</c> or <c>%YAML</c> it finds anywhere: the parser never has one to apply.</summary>
    private sealed class NoDirectives(string yaml) : IScanner
    {
        private readonly Scanner _scanner = new(new StringReader(yaml));

        public Mark CurrentPosition => _scanner.CurrentPosition;

        public Token? Current => _scanner.Current;

        public bool MoveNext() => Checked(_scanner.MoveNext());

        public bool MoveNextWithoutConsuming() => Checked(_scanner.MoveNextWithoutConsuming());

        public void ConsumeCurrent() => _scanner.ConsumeCurrent();

        private bool Checked(bool moved) =>
            moved && _scanner.Current is Token found and (TagDirective or VersionDirective)
                ? throw new YamlReadException(Line(found.Start), duplicateKey: false, Directive, null)
                : moved;
    }

    /// <summary>One conversion: every node it has met, so a node met twice (an alias) is refused.</summary>
    private sealed class Walk(string yaml)
    {
        private readonly HashSet<DotNetYamlNode> _seen = new(ReferenceEqualityComparer.Instance);

        public CoreYamlNode Convert(DotNetYamlNode node, int depth)
        {
            int line = Line(node.Start);
            if (depth > MaxDepth)
            {
                throw new YamlReadException(line, duplicateKey: false, TooDeep, null);
            }

            if (!node.Anchor.IsEmpty || !_seen.Add(node))
            {
                throw new YamlReadException(line, duplicateKey: false, AnchorOrAlias, null);
            }

            if (_seen.Count > MaxNodes)
            {
                throw new YamlReadException(line, duplicateKey: false, TooMany, null);
            }

            switch (node)
            {
                case YamlScalarNode scalar:
                    return At(new YamlScalar(scalar.Value ?? string.Empty, line), scalar);
                case YamlSequenceNode sequence:
                    List<CoreYamlNode> items = [.. sequence.Children.Select(child => Convert(child, depth + 1))];
                    bool isList = sequence.Style != SequenceStyle.Flow;
                    return new YamlList(items, line) { IsFlow = !isList, Start = Start(node), End = isList ? items[^1].End : Closed(items.Count == 0 ? null : items[^1], node, ']') };
                case YamlMappingNode mapping:
                    List<KeyValuePair<YamlScalar, CoreYamlNode>> entries = [];
                    foreach ((DotNetYamlNode key, DotNetYamlNode value) in mapping.Children)
                    {
                        if (key is not YamlScalarNode scalarKey)
                        {
                            throw new YamlReadException(Line(key.Start), duplicateKey: false, NotAPlainKey, null);
                        }

                        entries.Add(new(At(new YamlScalar(scalarKey.Value ?? string.Empty, Line(key.Start)), scalarKey), Convert(value, depth + 1)));
                    }

                    bool isBlock = mapping.Style != MappingStyle.Flow;
                    return new YamlMap(entries, line) { IsFlow = !isBlock, Start = Start(node), End = isBlock ? entries[^1].Value.End : Closed(entries.Count == 0 ? null : entries[^1].Value, node, '}') };
                default:
                    throw new YamlReadException(line, duplicateKey: false, "An unsupported YAML node.", null);
            }
        }

        /// <summary>Both kept inside the text: a document with nothing in it has an empty value the library places past the end.</summary>
        private YamlScalar At(YamlScalar read, YamlScalarNode node)
        {
            int start = Start(node);
            return read with { Start = start, End = (int)Math.Clamp(node.End.Index, start, yaml.Length) };
        }

        private int Start(DotNetYamlNode node) => (int)Math.Clamp(node.Start.Index, 0, yaml.Length);

        /// <summary>After the bracket that closes a list or map, which the model has no place for: past its last value there are only a comma, white space and comments.</summary>
        private int Closed(CoreYamlNode? last, DotNetYamlNode node, char bracket)
        {
            int at = last?.End ?? Start(node) + 1;
            while (at < yaml.Length && yaml[at] != bracket)
            {
                int lineEnd = yaml[at] == '#' ? yaml.IndexOf('\n', at) : at;
                at = lineEnd < 0 ? yaml.Length : lineEnd + 1;
            }

            return Math.Min(at + 1, yaml.Length);
        }
    }
}
