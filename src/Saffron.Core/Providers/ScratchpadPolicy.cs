namespace Saffron.Core.Providers;

/// <summary>
/// What a Scratchpad thread's agent may use in slice 2a (feature 0002, section 3.2; O-1 b): the five built-in
/// file tools, fenced by the adapter to the thread's own folder. No shell. The one place Core names them.
/// </summary>
public static class ScratchpadPolicy
{
    public static IReadOnlyList<string> Tools { get; } = ["Read", "Grep", "Glob", "Edit", "Write"];
}
