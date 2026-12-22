using Saffron.Core.Definitions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;
using CoreYamlNode = Saffron.Core.Definitions.YamlNode;
using DotNetYamlNode = YamlDotNet.RepresentationModel.YamlNode;

namespace Saffron.Yaml;

/// <summary>
/// Reads YAML through YamlDotNet's representation model (feature 0007, V3a-4): no reflection, so trim- and AOT-clean.
/// Anchors and aliases are refused (infosec review of 3a, M-3: the model points every alias at one node, so a file of
/// aliases of aliases would be walked as a tree of billions); so is nesting deeper than <see cref="MaxDepth"/>, and more
/// than <see cref="MaxNodes"/> nodes. All three are refused from the text's events, before the model is built: the model hashes
/// each key with all that is under it, so an alias as a key cost it time without end, which nothing could stop.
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
            1 => new Walk().Convert(stream.Documents[0].RootNode, 0),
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
    private const string TooMany = "The YAML has too many values.";
    private const string NotAPlainKey = "A key is not a plain value.";
    private const string MoreThanOne = "More than one YAML document.";

    private static int Line(Mark mark) => (int)Math.Max(1, mark.Line);

    /// <summary>
    /// The text's events, one at a time and with nothing kept but how deep they are, so its cost is the text's length. Too deep and
    /// too many end it at once. An anchor, an alias or a key that is no plain value is thrown once the text is read to its end, as a
    /// text that is not YAML at all says that instead (the importer then reads it line by line).
    /// </summary>
    private static class Scan
    {
        public static void Check(string yaml)
        {
            Parser parser = new(new StringReader(yaml));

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

    /// <summary>One conversion: every node it has met, so a node met twice (an alias) is refused.</summary>
    private sealed class Walk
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
                    return new YamlScalar(scalar.Value ?? string.Empty, line);
                case YamlSequenceNode sequence:
                    return new YamlList([.. sequence.Children.Select(child => Convert(child, depth + 1))], line);
                case YamlMappingNode mapping:
                    List<KeyValuePair<YamlScalar, CoreYamlNode>> entries = [];
                    foreach ((DotNetYamlNode key, DotNetYamlNode value) in mapping.Children)
                    {
                        if (key is not YamlScalarNode scalarKey)
                        {
                            throw new YamlReadException(Line(key.Start), duplicateKey: false, NotAPlainKey, null);
                        }

                        entries.Add(new(new YamlScalar(scalarKey.Value ?? string.Empty, Line(key.Start)), Convert(value, depth + 1)));
                    }

                    return new YamlMap(entries, line);
                default:
                    throw new YamlReadException(line, duplicateKey: false, "An unsupported YAML node.", null);
            }
        }
    }
}
