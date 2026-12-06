using Saffron.Core.Definitions;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;
using CoreYamlNode = Saffron.Core.Definitions.YamlNode;
using DotNetYamlNode = YamlDotNet.RepresentationModel.YamlNode;

namespace Saffron.Yaml;

/// <summary>
/// Reads YAML through YamlDotNet's representation model (feature 0007, V3a-4): no reflection, so trim- and AOT-clean.
/// Anchors and aliases are refused (infosec review of 3a, M-3: the model points every alias at one node, so a file of
/// aliases of aliases would be walked as a tree of billions); so is nesting deeper than <see cref="MaxDepth"/>, and more
/// than <see cref="MaxNodes"/> nodes.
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
            stream.Load(new StringReader(yaml));
        }
        catch (YamlException exception)
        {
            bool duplicate = exception.Message.Contains("Duplicate key", StringComparison.OrdinalIgnoreCase);
            throw new YamlReadException(Line(exception.Start), duplicate, "The YAML cannot be read.", exception);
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
            _ => throw new YamlReadException(Line(stream.Documents[1].RootNode.Start), duplicateKey: false, "More than one YAML document.", null),
        };
    }

    private static int Line(Mark mark) => (int)Math.Max(1, mark.Line);

    /// <summary>One conversion: every node it has met, so a node met twice (an alias) is refused.</summary>
    private sealed class Walk
    {
        private readonly HashSet<DotNetYamlNode> _seen = new(ReferenceEqualityComparer.Instance);

        public CoreYamlNode Convert(DotNetYamlNode node, int depth)
        {
            int line = Line(node.Start);
            if (depth > MaxDepth)
            {
                throw new YamlReadException(line, duplicateKey: false, "The YAML is nested too deeply.", null);
            }

            if (!node.Anchor.IsEmpty || !_seen.Add(node))
            {
                throw new YamlReadException(line, duplicateKey: false, "YAML anchors and aliases are not allowed.", null);
            }

            if (_seen.Count > MaxNodes)
            {
                throw new YamlReadException(line, duplicateKey: false, "The YAML has too many values.", null);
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
                            throw new YamlReadException(Line(key.Start), duplicateKey: false, "A key is not a plain value.", null);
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
