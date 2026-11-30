namespace Saffron.Core.Providers;

/// <summary>
/// What a Scratchpad thread's agent may use (feature 0002, section 3.2; feature 0003, section 3.7): the five built-in
/// file tools, fenced to the thread's own folder, and from slice 2b the shell, which asks the user before every command
/// unless one of the thread's rules allows it. The one place Core names them.
/// </summary>
public static class ScratchpadPolicy
{
    public static IReadOnlyList<string> Tools { get; } = ["Read", "Grep", "Glob", "Edit", "Write", "Bash"];
}
