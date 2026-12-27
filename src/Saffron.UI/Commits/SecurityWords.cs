namespace Saffron.UI.Commits;

/// <summary>
/// The designer's shorter words of 2026-12-27 for sentences that carry a security fact ("Words that need a second look"). Each group stays as it was built until infosec
/// has confirmed the new form (feature 0047, AC-5); then its line here says true. Both forms are written, and tested, where the sentence is.
/// </summary>
public static class SecurityWords
{
    /// <summary>The warnings over the footer: hooks, <c>.gitattributes</c>, <c>commands.yml</c>, GitHub Actions files (DQ-215, DQ-240, DQ-258).</summary>
    public static bool Warnings { get; }

    /// <summary>The refusals of a commit, a push and an opening (DQ-277, DQ-278, DQ-285).</summary>
    public static bool Refusals { get; }

    /// <summary>Worktrees Saffron won't make, remove or check (DQ-279, DQ-285).</summary>
    public static bool Worktrees { get; }

    /// <summary>A reviewer that is the project's own agent, in the review rule (DQ-218).</summary>
    public static bool ProjectAgent { get; }
}
