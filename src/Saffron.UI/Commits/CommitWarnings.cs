using System.Globalization;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Hosting;
using Saffron.UI.Controls;

namespace Saffron.UI.Commits;

/// <summary>The warnings over the footer of the Commit panel (DQ-214, DQ-215, DQ-240, DQ-258), in the designer's words as infosec settled them (feature 0047, round B).</summary>
public static class CommitWarnings
{
    public const string HooksRun = "Your git hooks run on this commit, outside the sandbox.";

    /// <summary>Not "at a later commit" alone: a hook's file that git reads again, or a filter, can run on this very one.</summary>
    public const string HooksOrAttributes = "A git hook or .gitattributes changed: what git runs because of it, now or later, runs outside the sandbox.";

    public const string ProjectCommands = $"{AppIdentity.ProjectFolderName}/commands.yml changed: it says what agents can be allowed to run for a whole thread.";

    public const string Actions = "GitHub Actions files changed: once pushed, they run on GitHub with the repository's secrets.";

    /// <summary>Feature 0057: a fact and no warning, as a pull brought them; the repository's record is a file that a command can change.</summary>
    public const string ActionsThere = "GitHub Actions files changed since the thread started. By this repository's record, the remote has them already.";

    /// <summary>The changed files that no commit of Saffron's takes, with the first few named; null when there is none (feature 0057, AC-1).</summary>
    public static IReadOnlyList<DialogRun>? NoCopy(CommitState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        int count = state.NoCopy.Count + state.MoreNoCopy;
        if (count == 0)
        {
            return null;
        }

        bool one = count == 1;
        List<DialogRun> runs =
        [
            new(string.Create(CultureInfo.InvariantCulture, $"{count:N0} changed {(one ? "file isn't" : "files aren't")} {(state.HasChanges ? "in this commit" : "committed")}, as Saffron keeps no copy of {(one ? "it" : "them")}: ")),
        ];
        for (int index = 0; index < state.NoCopy.Count; index++)
        {
            if (index > 0)
            {
                runs.Add(new DialogRun(", "));
            }

            runs.Add(new DialogRun(state.NoCopy[index], DialogRunStyle.Literal));
        }

        runs.Add(new DialogRun(state.MoreNoCopy == 0 ? "." : string.Create(CultureInfo.InvariantCulture, $" and {state.MoreNoCopy:N0} more.")));
        return runs;
    }
}
