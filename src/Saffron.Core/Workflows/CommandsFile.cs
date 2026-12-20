using System.Text;
using Saffron.Contracts.Hosting;
using Saffron.Core.Definitions;
using Saffron.Core.Git;

namespace Saffron.Core.Workflows;

/// <summary>
/// A project's <c>.saffron/commands.yml</c> (feature 0016, section 6; ADR 0058, point 6): a map of names to one-line commands
/// a workflow's <c>run</c> step names as <c>project.commands.&lt;name&gt;</c>. Read over the tree <see cref="IYamlReader"/>
/// builds; comment lines are YAML's own. Pure: the store reads the bytes. Throws <see cref="DefinitionFormatException"/> with
/// the first problem. A command is the user's repository's text: never logged.
/// </summary>
public static class CommandsFile
{
    public const string FileName = "commands.yml";
    public const int MaxBytes = 64 * 1024;
    public const int MaxCommands = 64;
    public const int MaxCommandLength = 4096;

    /// <summary>
    /// The project's own commands file as a path in its work tree, the file <see cref="DefinitionStore"/> reads: <c>.saffron/commands.yml</c>
    /// in the project's folder, which is the work tree's root or the folder of it the project opened (<see cref="SnapshotPlace.Scope"/>).
    /// </summary>
    public static string ProjectCommandsPath(SnapshotPlace place)
    {
        ArgumentNullException.ThrowIfNull(place);
        return (place.Scope.Length == 0 ? string.Empty : place.Scope + "/") + AppIdentity.ProjectFolderName + "/" + FileName;
    }

    /// <summary>The commands in file order, by name.</summary>
    public static IReadOnlyDictionary<string, string> Parse(IYamlReader reader, string text)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(text);
        if (Encoding.UTF8.GetByteCount(text) > MaxBytes)
        {
            throw new DefinitionFormatException(null, $"The file is larger than {MaxBytes / 1024} KiB.");
        }

        YamlNode root;
        try
        {
            root = reader.Read(text);
        }
        catch (YamlReadException failure)
        {
            throw new DefinitionFormatException(failure.Line, failure.DuplicateKey ? "A key appears twice." : failure.Message, failure);
        }

        if (root is not YamlMap map)
        {
            throw new DefinitionFormatException(root.Line, "The file is not a set of names and commands.");
        }

        if (map.Entries.Count > MaxCommands)
        {
            throw new DefinitionFormatException(map.Line, $"The file has more than {MaxCommands} commands.");
        }

        OrderedDictionary<string, string> commands = new(StringComparer.Ordinal);
        foreach ((YamlScalar key, YamlNode value) in map.Entries)
        {
            string name = key.Value;
            if (!References.StepIdPattern().IsMatch(name))
            {
                throw new DefinitionFormatException(key.Line, $"The name {Shown(name)} is not lower-case letters, digits, hyphens and underscores.");
            }

            if (value is not YamlScalar { Value: string command } || command.Contains('\n', StringComparison.Ordinal) || command.Contains('\r', StringComparison.Ordinal))
            {
                throw new DefinitionFormatException(value.Line, $"The command {name} is not one line of text.");
            }

            if (string.IsNullOrWhiteSpace(command))
            {
                throw new DefinitionFormatException(value.Line, $"The command {name} is empty.");
            }

            if (command.Length > MaxCommandLength)
            {
                throw new DefinitionFormatException(value.Line, $"The command {name} is longer than {MaxCommandLength} characters.");
            }

            commands.Add(name, command);
        }

        return commands;
    }

    /// <summary>A name as a problem shows it: at most a name's length, so a file cannot fill the line.</summary>
    private static string Shown(string name) => name.Length <= 64 ? name : name[..64] + "…";
}
