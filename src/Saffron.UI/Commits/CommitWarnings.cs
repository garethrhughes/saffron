using Saffron.Contracts.Hosting;

namespace Saffron.UI.Commits;

/// <summary>The warnings over the footer of the Commit panel (DQ-214, DQ-215, DQ-240, DQ-258), in the designer's words as infosec settled them (feature 0047, round B).</summary>
public static class CommitWarnings
{
    public const string HooksRun = "Your git hooks run on this commit, outside the sandbox.";

    /// <summary>Not "at a later commit" alone: a hook's file that git reads again, or a filter, can run on this very one.</summary>
    public const string HooksOrAttributes = "A git hook or .gitattributes changed: what git runs because of it, now or later, runs outside the sandbox.";

    public const string ProjectCommands = $"{AppIdentity.ProjectFolderName}/commands.yml changed: it says what agents can be allowed to run for a whole thread.";

    public const string Actions = "GitHub Actions files changed: once pushed, they run on GitHub with the repository's secrets.";
}
