using System.Text;
using Saffron.Core.Permissions;

namespace Saffron.Core.Projects;

/// <summary>A version the repository names for a tool, and the file that names it, as a user reads it.</summary>
/// <param name="Version">Digits and points only (<see cref="ToolVersionFinder"/>).</param>
/// <param name="File">One of Saffron's own names for a file, or a CI file's plain name.</param>
internal sealed record NamedVersion(string Tool, string Version, string File);

/// <summary>A tool whose versions a version manager keeps: how it is named to the user, by version managers, and the programs that come with it.</summary>
internal sealed record VersionedTool(string Name, string[] Aliases, string[] Programs)
{
    private static readonly VersionedTool[] All =
    [
        new("Node", ["node", "nodejs"], ["node", "npm", "npx", "corepack", "pnpm", "yarn"]),
        new("Python", ["python"], ["python", "python3", "pip", "pip3", "pytest", "ruff", "tox", "uv", "poetry"]),
        new("Ruby", ["ruby"], ["ruby", "bundle", "bundler", "gem", "rake", "rspec", "rubocop"]),
        new("Go", ["go", "golang"], ["go", "gofmt"]),
        new("Rust", ["rust"], ["cargo", "rustc", "rustfmt"]),
        new(".NET", ["dotnet", "dotnet-core"], ["dotnet"]),
    ];

    public static VersionedTool? Of(string program) => Array.Find(All, tool => tool.Programs.Contains(program, StringComparer.Ordinal));
}

/// <summary>What an output says of a program that seems not to have started.</summary>
internal enum NotStartedForm
{
    /// <summary>A version manager has the tool and no version of it chosen.</summary>
    NoVersionSet,

    /// <summary>The version it needs isn't installed.</summary>
    NotInstalled,

    /// <summary>A shell found no such command.</summary>
    NotFound,
}

/// <param name="Program">Its plain name, from the command's line.</param>
internal sealed record NotStartedProgram(string Program, NotStartedForm Form);

/// <summary>
/// Feature 0051, AC-26 to AC-29 (ADR 0089, point 10): what Saffron says of a command that seems not to have started for want of a tool's version. Only a note
/// beside the real code and output: it changes neither, nor any judgement. The program's name comes from the command's line, never from its output.
/// </summary>
internal static class MissingTool
{
    /// <summary>How many of an output's last lines are read for one of the forms.</summary>
    public const int MostLines = 20;

    /// <summary>A shell's codes for a program that could not be started, or was not found.</summary>
    private const int NotStarted = 126;
    private const int NotFound = 127;

    /// <summary>How many versions that differ are named.</summary>
    private const int MostNamed = 4;

    private const int LongestLine = 1000;
    private const int LongestProgram = 64;

    private static readonly char[] Between = [' ', '\t', '\r', ':', '`', '\'', '"', '@', '(', ')', ','];

    /// <summary>The program of the first of <paramref name="line"/>'s stages that one of the output's last lines says did not start, and what it says; null for any other end.</summary>
    /// <param name="output">Cleaned of codes and hidden characters.</param>
    public static NotStartedProgram? ProgramOf(string line, int? exitCode, string output)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(output);
        if (exitCode is not (NotStarted or NotFound) || ShellWords.Parts(line) is not { } stages)
        {
            return null;
        }

        List<string> programs = [.. stages.Select(Program).OfType<string>().Distinct(StringComparer.Ordinal)];
        foreach (string said in LastLines(output))
        {
            foreach (string program in programs)
            {
                if (FormIn(said, program) is NotStartedForm form)
                {
                    return new NotStartedProgram(program, form);
                }
            }
        }

        return null;
    }

    /// <param name="versions">What the repository names for the program's tool, each other than the ones before it.</param>
    /// <param name="hasToolVersions">The project has a <c>.tool-versions</c>: it isn't told to add one.</param>
    public static string Note(NotStartedProgram program, IReadOnlyList<NamedVersion> versions, bool hasToolVersions = false)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(versions);
        StringBuilder note = new($"{program.Program} may not have started: its output says {What(program.Form)}.");
        if (versions.Count > 0)
        {
            note.Append(" This project names ").AppendJoin(" and ", versions.Take(MostNamed).Select(named => $"{named.Tool} {named.Version} in {named.File}"))
                .Append(versions.Count > MostNamed ? " and others." : ".");
            if (program.Form == NotStartedForm.NoVersionSet && !hasToolVersions)
            {
                note.Append(" Add a .tool-versions file that says which one to use.");
            }
        }

        return note.ToString();
    }

    private static string What(NotStartedForm form) => form switch
    {
        NotStartedForm.NoVersionSet => "no version of it is set",
        NotStartedForm.NotInstalled => "the version it needs is not installed",
        NotStartedForm.NotFound => "the command was not found",
        _ => throw new ArgumentOutOfRangeException(nameof(form), form, null),
    };

    /// <summary>A stage's program by its own name; null for one whose name isn't plain, so nothing else is ever shown.</summary>
    private static string? Program(IReadOnlyList<ShellWord> stage)
    {
        string? word = stage.Select(word => word.Text).FirstOrDefault(text => !text.Contains('=', StringComparison.Ordinal));
        string? name = word?[(word.LastIndexOf('/') + 1)..];
        return name is { Length: > 0 and <= LongestProgram } && (char.IsAsciiLetterOrDigit(name[0]) || name[0] == '_')
            && name.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '+' or '-')
            ? name : null;
    }

    /// <summary>The closed set of forms: asdf's, mise's, pyenv's, rbenv's, nvm's and a shell's. Null when the line says none of them of <paramref name="program"/>.</summary>
    private static NotStartedForm? FormIn(string said, string program)
    {
        string[] words = said.Split(Between, StringSplitOptions.RemoveEmptyEntries);
        bool isNamed = words.Contains(program, StringComparer.Ordinal);
        if (said.Contains("No version is set for command", StringComparison.Ordinal))
        {
            return isNamed ? NotStartedForm.NoVersionSet : null;
        }

        if (said.Contains("command not found", StringComparison.Ordinal))
        {
            return isNamed ? NotStartedForm.NotFound : null;
        }

        VersionedTool? tool = VersionedTool.Of(program);
        if (said.Contains("N/A: version", StringComparison.Ordinal))
        {
            return tool?.Name == "Node" ? NotStartedForm.NotInstalled : null;
        }

        int version = said.IndexOf("version ", StringComparison.Ordinal);
        if (version < 0 || !said.AsSpan(version).Contains(" is not installed", StringComparison.Ordinal))
        {
            return null;
        }

        return isNamed
            || (tool is not null && words.Any(word => tool.Aliases.Contains(word, StringComparer.Ordinal)
                || (word == "pyenv" && tool.Name == "Python") || (word == "rbenv" && tool.Name == "Ruby")))
            ? NotStartedForm.NotInstalled : null;
    }

    private static IEnumerable<string> LastLines(string output)
    {
        string text = output.TrimEnd();
        for (int line = 0, end = text.Length; line < MostLines && end > 0; line++)
        {
            int start = text.LastIndexOf('\n', end - 1) + 1;
            yield return text[start..Math.Min(end, start + LongestLine)];
            end = start - 1;
        }
    }
}
