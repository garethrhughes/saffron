namespace Saffron.Core.Definitions;

/// <summary>
/// A YAML document as Core reads it (feature 0007, section 2). Core uses no package; <c>Saffron.Yaml</c> builds this
/// tree, as <c>Saffron.Storage.Sqlite</c> holds the database package. <see cref="Line"/> is 1-based in the YAML text.
/// </summary>
public abstract record YamlNode(int Line)
{
    /// <summary>Where it begins in the text, in characters: at its quote or bracket when it has one. For an edit that keeps every other character.</summary>
    public int Start { get; init; }

    /// <summary>Where it ends: after its quote or bracket, or for a list or map in lines, where the last thing in it does.</summary>
    public int End { get; init; }
}

/// <summary>A scalar; its text as written, after YAML's quoting rules.</summary>
public sealed record YamlScalar(string Value, int Line) : YamlNode(Line);

public sealed record YamlList(IReadOnlyList<YamlNode> Items, int Line) : YamlNode(Line)
{
    /// <summary>Written in brackets, not in lines.</summary>
    public bool IsFlow { get; init; }
}

/// <summary>A mapping in document order. Every key is a scalar; a key appears once (the reader refuses a repeat).</summary>
public sealed record YamlMap(IReadOnlyList<KeyValuePair<YamlScalar, YamlNode>> Entries, int Line) : YamlNode(Line)
{
    /// <summary>As <see cref="YamlList.IsFlow"/>.</summary>
    public bool IsFlow { get; init; }

    public YamlNode? Find(string key) => Entries.FirstOrDefault(entry => entry.Key.Value == key).Value;
}

/// <summary>Reads one YAML document. Throws <see cref="YamlReadException"/>; an empty document is an empty map.</summary>
public interface IYamlReader
{
    YamlNode Read(string yaml);
}

/// <summary>The YAML text cannot be read. <see cref="Line"/> is 1-based in the YAML text.</summary>
public sealed class YamlReadException : Exception
{
    public YamlReadException()
    {
    }

    public YamlReadException(string message)
        : base(message)
    {
    }

    public YamlReadException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public YamlReadException(int line, bool duplicateKey, string message, Exception? innerException)
        : base(message, innerException)
    {
        Line = line;
        DuplicateKey = duplicateKey;
    }

    public int Line { get; }

    /// <summary>A key appears twice in one mapping.</summary>
    public bool DuplicateKey { get; }
}
