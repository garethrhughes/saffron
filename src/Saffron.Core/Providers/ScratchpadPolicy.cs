namespace Saffron.Core.Providers;

/// <summary>
/// What a Scratchpad thread's agent may use (feature 0002, section 3.2; feature 0003, section 3.7): the five built-in
/// file tools, fenced to the thread's own folder, and from slice 2b the shell, which asks the user before every command
/// unless one of the thread's rules allows it. The one place Core names them.
/// </summary>
public static class ScratchpadPolicy
{
    public static IReadOnlyList<string> Tools { get; } = ["Read", "Grep", "Glob", "Edit", "Write", CommandTool];

    /// <summary>Core's name for the command tool.</summary>
    public const string CommandTool = "Bash";

    /// <summary>Whether an agent granted <paramref name="tools"/> has a file tool that writes.</summary>
    public static bool ChangesFiles(IReadOnlyList<string> tools) => tools.Any(tool => Definitions.AgentParser.WritingTools.Contains(tool, StringComparer.Ordinal));

    /// <summary>
    /// Core's name for the check of one of Saffron's own files (feature 0038, ADR 0082 point 5), as its row shows it. Not one of
    /// <see cref="Tools"/>: an agent's <c>tools:</c> cannot list it. A thread gets it with one of the two shipped skills' names.
    /// </summary>
    public const string CheckTool = "Check";
}
