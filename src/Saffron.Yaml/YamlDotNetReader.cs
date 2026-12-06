using Saffron.Core.Definitions;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;
using CoreYamlNode = Saffron.Core.Definitions.YamlNode;
using DotNetYamlNode = YamlDotNet.RepresentationModel.YamlNode;

namespace Saffron.Yaml;

/// <summary>
/// Reads YAML through YamlDotNet's representation model (feature 0007, V3a-4): no reflection, so trim- and AOT-clean.
/// Aliases are resolved by the model to the same node; nesting deeper than <see cref="MaxDepth"/> is refused.
/// </summary>
public sealed class YamlDotNetReader : IYamlReader
{
    public const int MaxDepth = 32;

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
            1 => Convert(stream.Documents[0].RootNode, 0),
            _ => throw new YamlReadException(Line(stream.Documents[1].RootNode.Start), duplicateKey: false, "More than one YAML document.", null),
        };
    }

    private static CoreYamlNode Convert(DotNetYamlNode node, int depth)
    {
        int line = Line(node.Start);
        if (depth > MaxDepth)
        {
            throw new YamlReadException(line, duplicateKey: false, "The YAML is nested too deeply.", null);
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

    private static int Line(Mark mark) => (int)Math.Max(1, mark.Line);
}
